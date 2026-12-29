using TMPro;
using UnityEngine;

/// <summary>伤害飘字系统：订阅 <see cref="Health.OnAnyDamaged"/>，在被打的人头顶弹一串数字。
/// <para>【为什么是全局单例，而不是每个敌人挂一个】飘字是"所有单位共用一套表现"，
/// 敌人几十个的话每个都挂一份配置就等于把同一份参数抄几十遍，改一次字号要改几十处。</para>
/// <para>【为什么要池化】一次连招十来下命中、AOE 一圈五六个目标，峰值同时存在几十条数字；
/// 每条都 Instantiate + Destroy 会把 GC 打出一段一段的卡顿。这里预热固定数量、用完停用不销毁。</para>
/// <para>【和其它系统的边界】它只读事件，不改血量、不改 AI、不改 Animator。
/// <see cref="Health"/> 那边也只是广播"谁掉了多少血、暴没暴击"，不知道有飘字这回事。</para>
/// </summary>
public class DamageNumberSystem : MonoBehaviour
{
    /// <summary>"Enemy" 层的层号缓存。-2 = 还没查过，-1 = 工程里没有这一层。</summary>
    private static int enemyLayer = -2;

    /// <summary>当前场景里的那一个实例。场景里没挂这个组件时 Instance 为 null，所有订阅点都会退化成"不显示"。</summary>
    public static DamageNumberSystem Instance { get; private set; }

    #region 引用

    /// <summary>朝向用的相机（玩家视角）。留空自动取 <see cref="Camera.main"/>。</summary>
    [Header("引用")]
    [Tooltip("朝向用的相机（玩家视角）。留空自动取 Camera.main。")]
    [SerializeField] private Camera viewCamera;

    #endregion

    #region 字号

    /// <summary>普通伤害的字号。这是 3D TMP 的世界单位字高，不是 UI 的像素值，通常填个位数。</summary>
    [Header("字号（3D 世界单位）")]
    [Tooltip("普通伤害的字号。3D TMP 的世界单位字高，不是 UI 像素值。")]
    [SerializeField] private float normalFontSize = 3f;

    /// <summary>暴击的字号。比普通大一截才有"这一下很疼"的观感。</summary>
    [Tooltip("暴击的字号，建议比普通大 40% 以上。")]
    [SerializeField] private float critFontSize = 4.5f;

    #endregion

    #region 颜色

    /// <summary>普通伤害的上端颜色。TMP 竖向渐变的上半部分，两角同色。</summary>
    [Header("颜色（自上而下渐变）")]
    [Tooltip("普通伤害上端颜色。")]
    [SerializeField] private Color normalTopColor = new Color(1f, 0.95f, 0.75f, 1f);

    /// <summary>普通伤害的下端颜色。</summary>
    [Tooltip("普通伤害下端颜色。")]
    [SerializeField] private Color normalBottomColor = new Color(1f, 0.55f, 0.15f, 1f);

    /// <summary>暴击伤害的上端颜色。</summary>
    [Tooltip("暴击伤害上端颜色。")]
    [SerializeField] private Color critTopColor = new Color(1f, 0.95f, 0.6f, 1f);

    /// <summary>暴击伤害的下端颜色。</summary>
    [Tooltip("暴击伤害下端颜色。")]
    [SerializeField] private Color critBottomColor = new Color(1f, 0.25f, 0.1f, 1f);

    #endregion

    #region 动画

    /// <summary>一条数字从出现到消失的总时长（秒）。</summary>
    [Header("动画")]
    [Tooltip("一条数字从出现到消失的总时长（秒）。")]
    [SerializeField] private float lifeTime = 0.8f;

    /// <summary>放大阶段占多久。剩下的时间都在缩小。</summary>
    [Tooltip("放大阶段占多久（秒），必须小于总时长。")]
    [SerializeField] private float popTime = 0.15f;

    /// <summary>出现瞬间的缩放比例。0.2 表示从两成大小冒出来。</summary>
    [Tooltip("出现瞬间的缩放比例（相对最终字号）。")]
    [SerializeField] private float startScale = 0.2f;

    /// <summary>放大到顶点的缩放比例。</summary>
    [Tooltip("放大到顶点时的缩放比例（相对最终字号）。")]
    [SerializeField] private float peakScale = 1f;

    #endregion

    #region 位置散布

    /// <summary>从"被打的人头顶"往上抬多少米。通常取角色身高再加一点。</summary>
    [Header("位置")]
    [Tooltip("从被打的人头顶往上抬多少米。")]
    [SerializeField] private float headHeight = 2f;

    /// <summary>在"以相机朝向为法线的平面"上随机散布的半径（世界单位）。
    /// 用相机平面而不是水平面：数字铺在屏幕上才不会互相压成一坨。</summary>
    [Tooltip("在面向镜头的那张平面上随机散布的半径（世界单位）。")]
    [SerializeField] private float spreadRadius = 0.25f;

    /// <summary>同一次结算里，后出现的数字朝镜头方向再靠近多少（每条累加）。
    /// 这是"后出场的盖住先出场的"的实现方式：靠得更近就一定画在前面的上面，不用改渲染队列。</summary>
    [Tooltip("后出现的数字每次朝镜头靠近多少米。靠得更近就一定会盖住先出现的。")]
    [SerializeField] private float depthStep = 0.02f;

    #endregion

    #region 屏幕尺寸恒定

    /// <summary>数字的屏幕大小是否与距离无关。
    /// <para>透视相机的世界尺寸投影到屏幕上会按 1/距离 缩小，所以站远了数字就变小。
    /// 勾上后每帧按"距离 × tan(fov/2)"反向放大，屏幕尺寸就保持恒定。</para></summary>
    [Header("屏幕尺寸恒定")]
    [Tooltip("勾上：不管离得多远，数字在屏幕上的大小都一样。取消：按世界尺寸正常近大远小。")]
    [SerializeField] private bool keepScreenSize = true;

    /// <summary>"标准大小"对应的观察距离（米）。
    /// <para>数字会显示成它在这么远时的样子：调大 = 所有数字整体变小，调小 = 整体变大。</para>
    /// <para>为什么需要它：透视投影本身没有"绝对大小"，必须挑一个距离当基准，否则每条的尺寸都取决于它出生的位置。</para></summary>
    [Tooltip("标准观察距离（米）：数字显示成它在这么远时的大小。调大=整体变小，调小=整体变大。")]
    [SerializeField] private float referenceDistance = 12f;

    #endregion

    #region 池

    /// <summary>预热数量。一次连招最多同时出现多少条，填小了会在战斗中途才临时造对象。</summary>
    [Header("对象池")]
    [Tooltip("预热数量。一次连招最多同时出现多少条，填小了会中途临时造对象。")]
    [SerializeField] private int prewarm = 16;

    /// <summary>闲置的实例。用 Stack 而不是 List：取用只关心"还有没有"，不需要顺序。</summary>
    private readonly System.Collections.Generic.Stack<DamageNumberItem> idle =
        new System.Collections.Generic.Stack<DamageNumberItem>();

    /// <summary>池容器（创建出来的实例都挂在这下面，方便在 Hierarchy 里一眼看到）。</summary>
    private Transform poolRoot;

    /// <summary>这一帧结算的第几条。用来算"后出场"的层次偏移，每次结算开始时清零。</summary>
    private int spawnCounter;

    /// <summary>用来把同一帧内连续多次结算区分成"同一批"：帧号变了就重置计数器。</summary>
    private int lastSpawnFrame = -1;

    #endregion

    #region 生命周期

    private void Awake()
    {
        // 单例：场景里误挂两个时，后来的那个直接销毁自己，避免同一个事件弹两遍数字。
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (viewCamera == null) viewCamera = Camera.main;

        poolRoot = new GameObject("DamageNumbers").transform;
        poolRoot.SetParent(transform, false);

        for (int i = 0; i < prewarm; i++)
        {
            DamageNumberItem item = Create();
            if (item != null) idle.Push(item);
        }
    }

    private void OnEnable()
    {
        Health.OnAnyDamaged += HandleDamaged;
    }

    private void OnDisable()
    {
        // 静态事件必须成对退订：物体销毁后还挂在静态委托上，下次有人掉血就会往空引用上打。
        Health.OnAnyDamaged -= HandleDamaged;
    }

    #endregion

    #region 收到伤害

    /// <summary>收到一次掉血广播。
    /// <para>参数 victim：被打的单位，用它定位头顶。</para>
    /// <para>参数 amount：最终伤害值（已含暴击与抗性）。</para>
    /// <para>参数 attacker：伤害来源，只用来决定数字铺开时的朝向（为 null 时退化成相机朝向）。</para>
    /// <para>参数 isCrit：这一下是否暴击，决定字号与配色。</para>
    /// </summary>
    private void HandleDamaged(Health victim, float amount, DamageType type, GameObject attacker, bool isCrit)
    {
        if (victim == null) return;

        // 只看"被打的是不是敌人"：谁打的都弹（玩家近战/技能/大招、敌人互殴、场景伤害都算）。
        // 反过来玩家自己被打不弹 —— 飘字是给"我这一下打出了多少"的反馈，不是血条。
        if (!IsEnemy(victim)) return;

        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera == null) return;

        // 同一批（同一帧内）结算的数字用累加器区分前后，跨帧则重新计数。
        if (Time.frameCount != lastSpawnFrame)
        {
            lastSpawnFrame = Time.frameCount;
            spawnCounter = 0;
        }

        Vector3 origin = victim.transform.position + Vector3.up * headHeight;

        // 散布平面：法线取【攻击者的朝向】，在它张成的平面里随机挪一点。
        // 两条轴是这样来的：先用法线叉世界 up 得到水平轴，再用这两个叉出竖直轴 —— 也就得到一张
        // "垂直于攻击者视线方向"的平面，数字铺开来不会有远近变化，读起来才是一排而不是斜着缩进去。
        // 没有攻击者（环境伤害、掉坑）时退化成相机朝向。
        Vector3 normal = attacker != null ? attacker.transform.forward : viewCamera.transform.forward;
        if (normal.sqrMagnitude < 0.0001f) normal = viewCamera.transform.forward;

        Vector3 right = Vector3.Cross(Vector3.up, normal);
        if (right.sqrMagnitude < 0.0001f) right = Vector3.right;      // 玩家正俯视/仰视时的退化情况
        right.Normalize();

        Vector3 upAxis = Vector3.Cross(normal, right).normalized;

        Vector2 scatter = Random.insideUnitCircle * spreadRadius;
        Vector3 pos = origin + right * scatter.x + upAxis * scatter.y;

        // 越晚出场越靠近镜头，保证重叠时后出现的画在前面。
        pos -= viewCamera.transform.forward * (spawnCounter * depthStep);
        spawnCounter++;

        float fontSize = isCrit ? critFontSize : normalFontSize;
        Color top = isCrit ? critTopColor : normalTopColor;
        Color bottom = isCrit ? critBottomColor : normalBottomColor;

        DamageNumberItem item = idle.Count > 0 ? idle.Pop() : Create();
        if (item == null) return;      // 字体制都没导进来，别硬播
        item.transform.SetPositionAndRotation(pos, viewCamera.transform.rotation);
        item.Play(amount, fontSize, top, bottom, viewCamera, lifeTime, popTime, startScale, peakScale,
                  ScreenReferenceMetric(), keepScreenSize, Recycle);
    }

    /// <summary>被打的是不是敌人：先看 Enemy 标签，标签没对再退到"Enemy 层"。
    /// <para>用两级判断是因为工程里敌人的 <c>Tag</c> 与 <c>Layer</c> 都被单独设置过，
    /// 只认其中一个容易因为某一处被重置（换模型、重拖预制体）就整段失效。</para></summary>
    private static bool IsEnemy(Health victim)
    {
        if (victim.CompareTag("Enemy")) return true;

        if (enemyLayer == -2) enemyLayer = LayerMask.NameToLayer("Enemy");   // -1 = 这个工程没有这层
        return enemyLayer >= 0 && victim.gameObject.layer == enemyLayer;
    }

    #endregion

    #region 池的创建与回收

    /// <summary>造一条新数字：空物体 + 3D TMP + 本脚本挂在系统下面，先停用。</summary>
    private DamageNumberItem Create()
    {
        GameObject go = new GameObject("DamageNumber");
        go.transform.SetParent(poolRoot, false);

        TextMeshPro text = go.AddComponent<TextMeshPro>();

        // 字体：用 TMP 的默认字体资产。工程没导入 TMP Essentials 时为 null，这时字是画不出来的，
        // 只报一次错，不要每帧刷屏。
        if (text.font == null)
        {
            text.font = TMP_Settings.defaultFontAsset;
            if (text.font == null)
            {
                Debug.LogError("[伤害飘字] 找不到默认字体资产：菜单 Window > TextMeshPro > Import TMP Essential Resources 导一次。");
                Destroy(go);
                return null;
            }
        }

        text.alignment = TextAlignmentOptions.Center;
        // 首次命中前生成数字字形和文本缓冲，避免在受击帧初始化 TMP。
        if (idle.Count == 0 && poolRoot.childCount == 1)
        {
            text.text = "0123456789-";
            text.ForceMeshUpdate();
            text.text = string.Empty;
        }

        DamageNumberItem item = go.AddComponent<DamageNumberItem>();
        item.Bind(text);

        go.SetActive(false);
        return item;
    }

    /// <summary>算出"标准大小"在相机空间里的度量：透视用 距离×tan(fov/2)，正交用 orthographicSize。
    /// <para><see cref="DamageNumberItem"/> 每帧拿当前的实际度量除以它，得到放大倍数。
    /// 两个数同量纲、同相机，所以缩放系数没有单位，换相机/换 fov 也不用重调。</para></summary>
    private float ScreenReferenceMetric()
    {
        if (viewCamera == null) return 1f;

        if (viewCamera.orthographic)
        {
            // 正交相机：屏幕尺寸只由 orthographicSize 决定，与距离无关。
            return Mathf.Max(0.01f, viewCamera.orthographicSize);
        }

        float fov = Mathf.Max(1f, viewCamera.fieldOfView);
        return Mathf.Max(0.01f, referenceDistance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad));
    }

    /// <summary>播放完回调：停用并塞回池子。</summary>
    private void Recycle(DamageNumberItem item)
    {
        if (item == null) return;

        item.Stop();
        item.gameObject.SetActive(false);
        idle.Push(item);
    }

    #endregion
}
