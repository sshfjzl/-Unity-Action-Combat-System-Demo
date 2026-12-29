using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>玩家死亡：播 Die → 淡出 → 材质还原。
/// <para>时序：<c>Enter</c> 播 Die → 每帧 <c>Tick</c> 等动画走到 <c>FadeStartAt</c> → 复制材质并切成透明
/// → 逐帧降 alpha → 淡完立刻把原始材质赋回去。</para>
/// <para><b>为什么不用协程：</b>状态对象是普通类、不是 MonoBehaviour，开不了协程；
/// 而且状态切走后协程不会自己停，用 <c>Tick</c> 推进更好控。</para>
/// <para><b>为什么不是 Disable 物体：</b>禁用物体会让动画停在任意一帧，姿势可能回落；
/// 也让淡出没法继续跑。</para>
/// <para>搜索标记：<c>[死亡]</c>。</para>
/// </summary>
public class PlayerDeadState : PlayerStateBase
{
    // [死亡] 死亡动画的状态名。必须和 Animator Controller 里的真名一致，否则会直接跳到淡出。
    private const string DeathStateName = "Die";

    // [死亡] 从动画的哪个进度开始淡出。1 = 播完再淡；0.88 = 边倒边淡。
    // 常量写死在这里，是因为状态对象是普通类、挂不到 Inspector；要调手感就改这个数。
    private static readonly float FadeStartAt = 0.88f;

    // [死亡] 淡出时长（秒）。只影响透明度，不影响动画播放。
    private const float FadeDuration = 1.2f;

    private PlayerController controller;
    private Animator anim;

    // [死亡] 两个 bool 代替枚举：fading = 已经进入淡出阶段，finished = 整段演出结束。
    // finished 之后 Tick 直接返回，避免淡完还在每帧写材质。
    private bool fading;
    private bool finished;

    // [死亡] 淡出计时，0 → 1。用累加而不是记起始时间，是因为可能被暂停/重进。
    private float timer;

    // [死亡] 淡出要操作的那批渲染器，以及它们的三份快照：
    //   originals    —— 原始共享材质（资产里的那份），结束时原样赋回去
    //   clones       —— 我们复制出来的实例（改了不脏资产），结束时销毁
    //   originalCols —— 每个实例的原始颜色，算 alpha 时乘上去，不能直接用 0.5 覆盖
    private Renderer[] fadeRenderers;
    private Material[][] originals;
    private Material[][] clones;
    private Color[][] originalCols;

    // [死亡] 属性 ID 缓存。Shader.PropertyToID 内部是字符串查表，放循环里每帧都查一遍很浪费。
    // _Surface / _SrcBlend / _DstBlend / _ZWrite 是 URP Lit 系的混合状态；缺哪个就跳过（HasProperty 判断）。
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int SurfaceId = Shader.PropertyToID("_Surface");
    private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

    public PlayerDeadState(PlayerController controller)
    {
        this.controller = controller;
    }

    /// <summary>进入死亡：把 Animator 恢复常速，淡入到 Die。时序参数（FadeStartAt / FadeDuration）全由本类常量控制。</summary>
    public override void Enter()
    {
        if (controller == null) return;

        anim = controller.GetAnimator;
        if (anim == null)
        {
            // 没有 Animator 就不存在"等动画"，直接进淡出，别让玩家卡在原地。
            PrepareMaterials();
            fading = true;
            timer = 0f;
            return;
        }

        // [死亡] 复活/重进时动画可能还是 speed=0（上一轮定格留下的），先恢复。
        anim.speed = 1f;

        // CrossFadeInFixedTime(状态名, 淡入秒数)：按固定时长淡入，不受当前片段长短影响。
        anim.CrossFadeInFixedTime(DeathStateName, 0.08f);

        // [死亡] 三个状态量都在这里复位，Exit 被打断过也不会带脏值进来。
        fading = false;
        finished = false;
        timer = 0f;
    }

    public override void Tick()
    {
        if (controller == null || finished) return;

        // [死亡] 两段式：还没开始淡就等动画，开始淡了就逐帧降 alpha。
        if (!fading)
        {
            TickPlaying();
            return;
        }

        TickFading();
    }

    public override void Exit()
    {
        // 中途被打断（比如复活）：把材质还回去，别把资产留在半透明状态。
        RestoreMaterials();

        if (anim != null) anim.speed = 1f;

        // [死亡] 置 true 是为了防止"复活后又死一次"时旧实例继续往前跑；
        // 下次 Enter 会重新置 false。
        finished = true;
    }

    /// <summary>等死亡动画播到 <c>FadeStartAt</c>，到位后开始淡出。</summary>
    private void TickPlaying()
    {
        bool hasState = anim != null && anim.HasState(0, Animator.StringToHash(DeathStateName));

        // [死亡] 没有死亡状态就直接进入淡出，别让玩家卡在活着的姿势上。
        if (!hasState)
        {
            PrepareMaterials();
            fading = true;
            timer = 0f;
            return;
        }

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);

        // [死亡] 必须"真的已经在播 Die"且"过渡结束"才算——过渡期间 GetCurrentAnimatorStateInfo
        // 返回的是来源状态，此时读到的 normalizedTime 是上一个动作的。
        if (!st.IsName(DeathStateName) || anim.IsInTransition(0)) return;
        if (st.normalizedTime < FadeStartAt) return;

        // [死亡] 只有"播完再淡"（FadeStartAt >= 1）时才定格。
        // FadeStartAt < 1 时让动画继续走完，做成"边倒边淡"——所以这里的比较对象是 1f，不是 FadeStartAt 本身。
        if (FadeStartAt >= 1f) anim.speed = 0f;

        PrepareMaterials();
        fading = true;
        timer = 0f;
    }

    /// <summary>逐帧降 alpha，到 1 时还原材质。</summary>
    private void TickFading()
    {
        // [死亡] 除 FadeDuration 得到 0→1 的进度；Mathf.Max 防止 FadeDuration 为 0 时除零。
        timer += Time.deltaTime / Mathf.Max(0.01f, FadeDuration);
        ApplyAlpha(1f - Mathf.Clamp01(timer));

        if (timer < 1f) return;

        ApplyAlpha(0f);

        // [死亡] 同一帧内还原，渲染前材质已经换回不透明，不会闪一下亮。
        RestoreMaterials();
        finished = true;

        // [死亡] 还原材质意味着"又能看见了"，所以必须紧接着失活，否则会看到尸体原地站起来。
        if (controller != null)
            controller.gameObject.SetActive(false);
    }

    /// <summary>复制材质成实例并切成透明，同时记下原始共享材质与原始颜色。</summary>
    private void PrepareMaterials()
    {
        List<Renderer> list = new List<Renderer>();

        // [死亡] 只收网格类渲染器：粒子的颜色走自己的模块，Trail/Line 是特效，
        // 对它们改 _BaseColor 既无效也没意义。
        foreach (Renderer r in controller.GetComponentsInChildren<Renderer>(true))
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

            // [死亡] 顺序不能反：先读 sharedMaterials 拿到资产材质，
            // 再读 .materials 触发复制（读过 .materials 之后 sharedMaterials 也还是原始的，但先记更稳）。
            originals[i] = r.sharedMaterials;   // 原始共享材质（只读，用来还原）
            Material[] inst = r.materials;      // 实例副本（改了不脏资产）
            clones[i] = inst;

            Color[] cols = new Color[inst.Length];

            for (int j = 0; j < inst.Length; j++)
            {
                Material m = inst[j];
                if (m == null) continue;

                MakeTransparent(m);

                // [死亡] 只记有 _BaseColor 的材质；没有的（比如自定义 Shader）
                // 后面 ApplyAlpha 会跳过，不会报错。
                if (m.HasProperty(BaseColorId))
                    cols[j] = m.GetColor(BaseColorId);
            }

            originalCols[i] = cols;
        }
    }

    /// <summary>把实例材质从不透明切成透明混合。属性不全的 Shader 会自动跳过。</summary>
    private static void MakeTransparent(Material m)
    {
        // [死亡] _Surface = 1 是 URP 的"透明"档；有些版本/材质没有这个属性，所以都做 HasProperty 判断。
        if (m.HasProperty(SurfaceId)) m.SetFloat(SurfaceId, 1f);

        // [死亡] 传统 alpha 混合：源用自身 alpha，目标用 1-alpha。
        if (m.HasProperty(SrcBlendId)) m.SetInt(SrcBlendId, (int)BlendMode.SrcAlpha);
        if (m.HasProperty(DstBlendId)) m.SetInt(DstBlendId, (int)BlendMode.OneMinusSrcAlpha);

        // [死亡] 透明物体不写深度，否则会挡住后面的半透明。
        if (m.HasProperty(ZWriteId)) m.SetFloat(ZWriteId, 0f);

        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        // [死亡] 头发这类用 alpha clip 的材质，不关掉这个关键字会整块消失（alpha=0 被裁掉）。
        m.DisableKeyword("_ALPHATEST_ON");

        // [死亡] 排到透明队列，保证在不透明物体之后绘制。
        m.renderQueue = (int)RenderQueue.Transparent;
    }

    /// <summary>整体透明度：alpha=1 原样，0 全透明。
    /// <param name="alpha">透明度系数，会被 Clamp01 夹到 0~1；实际写入的是"材质原 alpha × 系数"。</param>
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

                // [死亡] 用"原 alpha × 系数"而不是直接写系数：
                // 材质本来就半透明的话（比如 0.7），直接覆盖会把它的原设定抹掉。
                Color c = cols[j];
                c.a = cols[j].a * Mathf.Clamp01(alpha);
                inst[j].SetColor(BaseColorId, c);
            }
        }
    }

    /// <summary>把原始材质赋回渲染器并销毁克隆实例，混合模式/关键字/队列会自动回去。</summary>
    private void RestoreMaterials()
    {
        if (fadeRenderers == null) return;

        for (int i = 0; i < fadeRenderers.Length; i++)
        {
            Renderer r = fadeRenderers[i];

            // [死亡] 赋回 sharedMaterials 就等于把所有改动一次性撤销：
            // 混合模式、_Surface、关键字、颜色、renderQueue 全都跟着变回去，不用逐项记。
            if (r != null && originals != null && originals[i] != null)
                r.sharedMaterials = originals[i];

            // [死亡] 克隆实例必须自己销毁。renderer.materials 生成的 Material 不归资产管，
            // 只赋回 sharedMaterials 的话它们会一直留在内存里（对象池反复复活时越积越多）。
            if (clones != null && clones[i] != null)
            {
                for (int j = 0; j < clones[i].Length; j++)
                {
                    if (clones[i][j] != null) Object.Destroy(clones[i][j]);
                }
            }
        }

        // [死亡] 清空引用，避免下一轮死亡叠到旧数组上。
        fadeRenderers = null;
        originals = null;
        clones = null;
        originalCols = null;
    }
}
