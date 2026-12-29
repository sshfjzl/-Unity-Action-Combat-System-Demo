using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>敌人死亡表现：停行为树 → 播 Death → 定格 → 淡出 → 还原材质 → 失活。
/// <para><b>为什么是组件而不是行为树节点：</b>行为树是“每帧问一次该干什么”的轮询模型，
/// 而死亡是“血量归零”的一次性事件；而且死亡演出演到一半还要把树自己停掉，写在树里是自相矛盾的。
/// 所以决策归行为树，死亡表现归这个组件——玩家的死亡表现归 <see cref="PlayerDeadState"/>，
/// 两者用的是同一套“复制材质切透明再淡出”的做法。</para>
/// <para><b>为什么订阅 OnDeath 而不是每帧读 IsDead：</b><see cref="Health.OnDeath"/> 是事件，
/// 谁打死它都会通知到；每帧轮询要额外一次判断，而且反应会晚一帧。</para>
/// <para>搜索标记：<c>[敌人死亡]</c>。</para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Health))]
public class EnemyDeadState : MonoBehaviour
{
    [Header("时序")]
    [Tooltip("死亡动画的状态名，必须和 Animator Controller 里的 state 名完全一致；找不到就直接淡出，不播动作")]
    [SerializeField] private string deathStateName = "Die";

    [Tooltip("从动画的哪个进度开始淡出（0~1）。1 = 等它播完再淡；0.9 = 还在倒地就开始淡")]
    [Range(0f, 1f)]
    [SerializeField] private float fadeStartAt = 1f;

    [Tooltip("淡出时长（秒）。只影响透明度，不影响动画速度")]
    [SerializeField] private float fadeDuration = 1.2f;

    [Tooltip("淡完之后是否失活（SetActive false）。关掉则只淡成透明，物体还活着，留给复活或对象池")]
    [SerializeField] private bool deactivateAfterFade = true;

    // ===== 运行时抓到的组件引用，Awake 里一次性取好 =====

    /// <summary>血量组件，它是死亡的唯一信号来源（订阅 OnDeath）。</summary>
    private Health health;

    /// <summary>Animator。注意它在子物体 9CG_Mage 上，所以用 GetComponentInChildren 取，不是 GetComponent。</summary>
    private Animator animator;

    /// <summary>敌人总控。死亡时必须关掉它，否则它每帧的 PlayLocomotion 会把死亡动画顶掉。</summary>
    private EnemyController controller;

    /// <summary>行为树代理。死亡时必须 End() 并禁用，否则树还在 Tick（继续挑招、继续走向玩家）。</summary>
    private Unity.Behavior.BehaviorGraphAgent agent;

    /// <summary>仇恨组件。死亡后关掉，避免继续累加仇恨。</summary>
    private EnemyAggro aggro;

    /// <summary>角色控制器。死亡后关掉，尸体不再挡路、也不再被索敌与命中。</summary>
    private CharacterController characterController;

    /// <summary>防重复触发：一次死亡可能被多段伤害在同一帧里反复广播 OnDeath。</summary>
    private bool dying;

    // ===== 淡出用的三份快照（见 PrepareMaterials 注释） =====

    /// <summary>本次要参与淡出的渲染器（已排除粒子/Trail/Line）。</summary>
    private Renderer[] fadeRenderers;

    /// <summary>与 fadeRenderers 一一对应的“原始共享材质”，还原时原样赋回去。</summary>
    private Material[][] originals;

    /// <summary>与 fadeRenderers 一一对应的“材质实例”，我们改的是它，销毁的也是它。</summary>
    private Material[][] clones;

    /// <summary>每份材质实例的原始颜色，算 alpha 时乘上去，别覆盖掉材质本身的半透明设定。</summary>
    private Color[][] originalCols;

    /// <summary>淡出进度 0→1（不是秒数，除过 fadeDuration）。</summary>
    private float timer;

    // 属性 ID 缓存：Shader.PropertyToID 是字符串查表，放循环里每帧查一次很浪费。
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int SurfaceId = Shader.PropertyToID("_Surface");
    private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

    /// <summary>取组件引用。只取不创建，取不到的在后面各处都有判空。</summary>
    private void Awake()
    {
        health = GetComponent<Health>();

        // 动画挂在子物体上（9CG_Mage），所以是 InChildren；
        // 传 true 是因为有的模型默认把动画子物体关着，关着的也要能找到。
        animator = GetComponentInChildren<Animator>(true);

        controller = GetComponent<EnemyController>();
        agent = GetComponent<Unity.Behavior.BehaviorGraphAgent>();
        aggro = GetComponent<EnemyAggro>();
        characterController = GetComponent<CharacterController>();
    }

    /// <summary>订阅死亡事件。die 状态每启用一次都复位，保证对象池复用时能再死一次。</summary>
    private void OnEnable()
    {
        dying = false;
        health.OnDeath += HandleDeath;
    }

    /// <summary>退订。必须与 OnEnable 的 += 成对，否则组件被禁用后仍会被事件回调到。</summary>
    private void OnDisable()
    {
        health.OnDeath -= HandleDeath;
    }

    /// <summary>血量归零的回调：先把“会继续动的东西”全停掉，再开始演出。
    /// <para>顺序很关键：行为树和 EnemyController 都会每帧改动画/改位移，
    /// 必须先停它们，再播 Death，否则会看到“站着淡出”或者“边倒边被推着走”。</para>
    /// <para>本方法不带参数，因为 <see cref="Health.OnDeath"/> 是 <c>System.Action</c>（无参）。</para>
    /// </summary>
    private void HandleDeath()
    {
        if (dying) return;
        dying = true;

        // 自己先退订：死亡只演一次，后面的伤害广播不再进来。
        health.OnDeath -= HandleDeath;

        // ① 停行为树。End() 是 Unity.Behavior 的“结束整张图”接口，之后不再 Tick；
        // enabled = false 挡掉它自己的 Update，双保险。
        if (agent != null)
        {
            agent.End();
            agent.enabled = false;
        }

        // ② 关 EnemyController。它每帧会调 PlayLocomotion → CrossFadeInFixedTime("Idle"/"Move")，
        // 不先关就会把 Death 动画在下一帧顶掉，表现为“站着不动地淡出”。
        if (controller != null) controller.enabled = false;

        // ③ 关仇恨：不再记录新的受害者。
        if (aggro != null) aggro.enabled = false;

        // ④ 关 CharacterController：尸体不再挡玩家、不再被 OverlapSphere 索敌、
        // 也不会再把玩家顶开。
        if (characterController != null) characterController.enabled = false;

        StartCoroutine(Run());
    }

    /// <summary>死亡演出主流程：播动画 → 等进度 → 淡出 → 还原 → 失活。
    /// 用协程而不是 Update，是因为这是一条“一次性的时间线”，写成协程能按顺序读。
    /// </summary>
    private IEnumerator Run()
    {
        // HasState 检查：状态名写错或压根没做死亡状态时，直接跳过等待，避免死等一个永远不会来的动画。
        bool hasState = animator != null
                     && !string.IsNullOrEmpty(deathStateName)
                     && animator.HasState(0, Animator.StringToHash(deathStateName));

        // 名字对不上是个静默失败（敌人会直接淡出、不播动作），所以这里必须吼一声。
        // 最常见的错法是控制器里叫 Die、字段里填 Death —— Animator 的状态名是区分大小写的。
        if (!hasState)
        {
            Debug.LogWarning($"[{name}] 死亡动画没播：Animator 里没有名为 \"{deathStateName}\" 的状态。" +
                             $"实际状态名必须与 Controller 里完全一致（区分大小写）。", this);
        }

        if (hasState)
        {
            // animator.speed 可能被上一次死亡定格成 0（对象池复用），这里先恢复。
            animator.speed = 1f;

            // CrossFadeInFixedTime(状态名, 淡入秒数)：按“固定时长”淡入到目标状态，
            // 不受当前片段长短影响，适合做稳定的衔接。第二个参数 0.15 是淡入时长。
            animator.CrossFadeInFixedTime(deathStateName, 0.15f);

            // 等动画播到 fadeStartAt。三个条件缺一不可：
            //   IsName     —— 确实已经切到这个状态（过渡期间 GetCurrentAnimatorStateInfo 返回的是来源状态）
            //   !IsInTransition —— 过渡已经结束，此时读到的时间才是目标状态的
            //   normalizedTime >= fadeStartAt —— 到了要开始淡的进度
            while (true)
            {
                AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
                if (st.IsName(deathStateName) && !animator.IsInTransition(0) && st.normalizedTime >= fadeStartAt)
                    break;
                yield return null;
            }

            // 只在“播完再淡”时才定格。用 speed = 0 而不是 enabled = false：
            // 禁用 Animator 可能让姿势回落，speed = 0 只是停住时间轴，姿势留在最后一帧。
            if (fadeStartAt >= 1f) animator.speed = 0f;

            // 等一帧再动材质：这一帧动画已经定格，复制出来的材质才对得上当前姿势。
            yield return null;
        }

        // 把材质复制成实例、切成透明混合，并记下原始颜色。
        PrepareMaterials();

        // 逐帧降 alpha：timer 从 0 走到 1，alpha 从 1 走到 0。
        // Time.deltaTime / fadeDuration 是“这一帧占整段淡出的比例”；
        // Mathf.Max(0.01f, …) 防止 fadeDuration 配成 0 时除零。
        timer = 0f;
        while (timer < 1f)
        {
            timer += Time.deltaTime / Mathf.Max(0.01f, fadeDuration);
            ApplyAlpha(1f - Mathf.Clamp01(timer));
            yield return null;
        }

        ApplyAlpha(0f);

        // 还原必须紧跟着失活：还原后材质又是不透明的，这一帧内失活才不会闪一下。
        RestoreMaterials();
        if (deactivateAfterFade) gameObject.SetActive(false);
    }

    /// <summary>收集要淡出的渲染器，复制材质实例并切成透明，同时记录还原所需的两份数据。
    /// <para>为什么是 <c>renderer.materials</c> 而不是 <c>sharedMaterials</c>：
    /// sharedMaterials 是资产里那份，直接改会污染所有使用它的角色；materials 会为这个渲染器
    /// 复制一份实例，改它只影响自己。</para>
    /// </summary>
    private void PrepareMaterials()
    {
        List<Renderer> list = new List<Renderer>();

        // 只收网格类渲染器：粒子的颜色走自己的模块，Trail/Line 是特效，
        // 对它们改 _BaseColor 既无效也没意义。
        // GetComponentsInChildren<Renderer>(true)：true 表示包含未激活的子物体。
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            if (r is TrailRenderer) continue;
            if (r is LineRenderer) continue;
            list.Add(r);
        }

        fadeRenderers = list.ToArray();
        originals = new Material[fadeRenderers.Length][];
        clones = new Material[fadeRenderers.Length][];
        originalCols = new Color[fadeRenderers.Length][];

        for (int i = 0; i < fadeRenderers.Length; i++)
        {
            Renderer r = fadeRenderers[i];

            // 顺序：先读 sharedMaterials（原始），再读 materials（触发复制）。
            originals[i] = r.sharedMaterials;
            Material[] inst = r.materials;
            clones[i] = inst;

            Color[] cols = new Color[inst.Length];

            for (int j = 0; j < inst.Length; j++)
            {
                Material m = inst[j];
                if (m == null) continue;

                MakeTransparent(m);

                // 只记有 _BaseColor 的材质，没有的后面 ApplyAlpha 会跳过，不报错。
                if (m.HasProperty(BaseColorId)) cols[j] = m.GetColor(BaseColorId);
            }

            originalCols[i] = cols;
        }
    }

    /// <summary>把一份材质从不透明切成透明混合。
    /// <para>URP Lit 系材质的混合状态由几个属性控制，缺哪个就跳过（用 HasProperty 判断），
    /// 这样碰到自定义 Shader 也不会抛异常，只是可能淡不动。</para>
    /// </summary>
    private static void MakeTransparent(Material m)
    {
        // _Surface：0 = Opaque，1 = Transparent。URP 的 Inspector 上就是 Surface Type 那一栏。
        if (m.HasProperty(SurfaceId)) m.SetFloat(SurfaceId, 1f);

        // 传统 alpha 混合：源色乘自身 alpha，目标色乘 (1 - alpha)。
        // BlendMode 枚举来自 UnityEngine.Rendering。
        if (m.HasProperty(SrcBlendId)) m.SetInt(SrcBlendId, (int)BlendMode.SrcAlpha);
        if (m.HasProperty(DstBlendId)) m.SetInt(DstBlendId, (int)BlendMode.OneMinusSrcAlpha);

        // 透明物体不写深度，否则会挡住后面绘制的东西。
        if (m.HasProperty(ZWriteId)) m.SetFloat(ZWriteId, 0f);

        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        // 头发这类用 alpha clip 的材质，不关掉这个关键字会整块消失（alpha 为 0 的像素被裁掉）。
        m.DisableKeyword("_ALPHATEST_ON");

        // 排到透明队列（3000），保证在不透明物体之后绘制。
        m.renderQueue = (int)RenderQueue.Transparent;
    }

    /// <summary>把所有材质实例的整体透明度设成 alpha。
    /// <param name="alpha">透明度系数：1 = 原样，0 = 完全透明。</param>
    /// <para>用“原 alpha × 系数”而不是直接写系数：材质本来可能就带半透明设定（比如 0.7），
    /// 直接覆盖会把那个设定抹掉，淡完还原时也回不到原样。</para>
    /// </summary>
    private void ApplyAlpha(float alpha)
    {
        if (clones == null) return;

        for (int i = 0; i < clones.Length; i++)
        {
            Material[] inst = clones[i];
            Color[] cols = originalCols[i];

            for (int j = 0; j < inst.Length; j++)
            {
                if (inst[j] == null || !inst[j].HasProperty(BaseColorId)) continue;

                Color c = cols[j];
                c.a = cols[j].a * Mathf.Clamp01(alpha);
                inst[j].SetColor(BaseColorId, c);
            }
        }
    }

    /// <summary>把原始材质赋回渲染器，并销毁我们复制出来的实例。
    /// <para>赋回 sharedMaterials 等于一次性撤销所有改动：混合模式、_Surface、关键字、队列、颜色
    /// 全都跟着回去，不用逐项记。</para>
    /// <para>克隆实例必须自己 Destroy：<c>renderer.materials</c> 生成的 Material 不归资产管，
    /// 只赋回 sharedMaterials 的话它们会一直留在内存里（对象池反复复用会越积越多）。</para>
    /// </summary>
    private void RestoreMaterials()
    {
        if (fadeRenderers == null) return;

        for (int i = 0; i < fadeRenderers.Length; i++)
        {
            Renderer r = fadeRenderers[i];

            if (r != null && originals != null && originals[i] != null)
                r.sharedMaterials = originals[i];

            if (clones != null && clones[i] != null)
            {
                for (int j = 0; j < clones[i].Length; j++)
                {
                    if (clones[i][j] != null) Destroy(clones[i][j]);
                }
            }
        }

        // 清空引用，避免下一次死亡叠在旧数组上。
        fadeRenderers = null;
        originals = null;
        clones = null;
        originalCols = null;
    }
}