using UnityEngine;
using UnityEngine.Serialization;

/// <summary>【大招】刀阵演出的全部数据。
/// <para>这里的每一个数字都对应演出时间轴上的一个时刻或一段表现，代码里不再写死任何阈值 ——
/// 想调快、调慢、加刀、改伤害，只改这个资产，不用碰脚本。</para>
/// <para>时间轴全部从「按下 Q 那一刻」算起（单位：秒）：
/// 前摇 → 撒刀 → 悬停 → 集体转向 → 依次发射 → 收尾。</para>
/// </summary>
[CreateAssetMenu(menuName = "Player/Ultimate Definition", fileName = "Ultimate_")]
public class UltimateDefinition : ScriptableObject
{
    #region 动画与机位

    /// <summary>起手要播的 Animator 状态名。留空则不动动画（保持当前姿势）。</summary>
    [Header("动画")]
    [Tooltip("起手要播的 Animator 状态名。留空则不动动画（保持当前姿势）。")]
    [SerializeField] private string animatorStateName = "";

    /// <summary>是否启用固定机位。关掉就完全不碰相机（方便单独调刀阵）。</summary>
    [Header("机位（相对玩家）")]
    [Tooltip("关掉就完全不碰相机，方便单独调刀阵。")]
    [SerializeField] private bool useCameraShots = true;

    /// <summary>前摇机位相对玩家的位置偏移（玩家本地空间：+Z 正前方、+Y 头顶、+X 右手）。</summary>
    [Tooltip("前摇机位相对玩家的位置偏移。玩家本地空间：+Z 正前方、+Y 头顶、+X 右手。例：(0,1.8,3.5) = 身前 3.5 米、高 1.8 米。")]
    [SerializeField] private Vector3 chargeShotOffset = new Vector3(0f, 1.8f, 3.5f);

    /// <summary>前摇机位相对玩家朝向的角度（欧拉角）。</summary>
    [Tooltip("前摇机位的旋转，相对玩家朝向。机位在身前时 Y 填 180 就是回头看玩家。")]
    [SerializeField] private Vector3 chargeShotEuler = new Vector3(10f, 180f, 0f);

    /// <summary>大招机位相对玩家的位置偏移。</summary>
    [Tooltip("前摇结束瞬间硬切过去的机位，相对玩家的位置偏移。例：(0,4.5,-6) = 玩家斜后上方。")]
    [SerializeField] private Vector3 ultimateShotOffset = new Vector3(0f, 4.5f, -6f);

    /// <summary>大招机位相对玩家朝向的角度。</summary>
    [Tooltip("大招机位的旋转，相对玩家朝向。俯视玩家时常用 X = 20~30 度。")]
    [SerializeField] private Vector3 ultimateShotEuler = new Vector3(25f, 0f, 0f);


    #endregion

    #region 时间轴

    /// <summary>前摇时长：相机锁在 Charge Shot、刀还没出现。</summary>
    [Header("时间轴（秒，从按下 Q 算起）")]
    [Tooltip("蓄力时间（秒）。结束后切换镜头并开始生成飞刀。大招从起手到结束全程无敌，不可打断或弹反。")]
    [InspectorName("前摇时间（秒） / Charge Time")]
    [SerializeField, Min(0f)] private float chargeTime = 1.2f;

    /// <summary>升起时长：所有刀从地下一起升到目标位置用多久。</summary>
    [Tooltip("升起时长：所有刀从地下一起升到悬停位置用多久（同时开始，不是依次出现）。")]
    [SerializeField, Min(0f)] private float spawnTime = 0.4f;

    /// <summary>升起起点在地面下方多深（米）：刀的出发位置 = 悬停点正下方这么远。</summary>
    [Tooltip("升起起点在地面下方多深（米）：刀从这里一起钻上来。设 0 就是原地出现。")]
    [SerializeField, Min(0f)] private float riseDepth = 2.5f;

    /// <summary>悬停时长：刀全部就位后原地自转/浮动的时长。</summary>
    [Tooltip("悬停时长：刀全部就位后，原地自转与浮动的时长。")]
    [SerializeField, Min(0f)] private float hoverTime = 1.5f;

    /// <summary>集体转向时长：所有刀转向敌人的时间。</summary>
    [Tooltip("集体转向时长：所有刀（含最终没被选中的）转向敌人的时间。")]
    [SerializeField, Min(0f)] private float turnTime = 0.3f;

    /// <summary>发射间隔：被选中的刀每隔这么久发一把。</summary>
    [Tooltip("发射间隔：被选中的刀每隔这么久发一把。")]
    [SerializeField, Min(0.01f)] private float launchInterval = 0.12f;

    /// <summary>【已废弃，保留只为兼容旧资产】现在的规则是"最后一把被选中的刀消失的那一刻，
    /// 天上剩下的刀立刻跟它一起淡出"，不再额外等待，所以这个值不参与流程。</summary>
    [Tooltip("【已废弃】不再参与流程：规则已改为「最后一把被选中的刀消失时，剩下的刀立刻一起淡出」。")]
    [SerializeField, Min(0f)] private float fadeDelay = 2f;

    /// <summary>收尾时长：剩下的刀在这段时间里缩小消失，场景亮度同时恢复。</summary>
    [Tooltip("收尾时长：剩下的刀在这段时间里缩小消失，场景亮度同时恢复。")]
    [SerializeField, Min(0.01f)] private float fadeTime = 1f;

    #endregion

    #region 玩家升降

    /// <summary>前摇期间玩家上升的高度（米）。0 = 不升空。</summary>
    [Header("玩家升降")]
    [Tooltip("前摇期间玩家上升的高度（米）。0 = 不升空。上升到最高点后，天上的刀才开始集体转向。")]
    [SerializeField, Min(0f)] private float riseHeight = 1.5f;

    /// <summary>玩家升到最高点要多久（秒），从前摇开始算。应当小于等于 <see cref="ChargeTime"/>。</summary>
    [Tooltip("升到最高点要多久（秒），从按下 Q 算起。建议 ≤ 前摇时长；前摇一结束相机就切到大招机位。")]
    [SerializeField, Min(0f)] private float riseTime = 0.6f;

    /// <summary>收尾时玩家落回地面要多久（秒）。剩下的刀会按这个时长消失，保证"人落地、刀刚好散完"。</summary>
    [Tooltip("收尾时玩家落回地面要多久（秒）。没被发射的刀也按这个时长消失 —— 人落地的那一刻它们刚好散完。")]
    [SerializeField, Min(0.05f)] private float fallTime = 0.8f;

    #endregion


    #region 刀阵

    /// <summary>收尾"没被抽中的刀"下刺时，相邻两把的出发间隔（秒）。</summary>
    /// <para>为什么需要错峰：所有刀同一帧落地会在同一帧触发 N 个爆炸特效 + N 条伤害数字，
    /// 那一帧的 CPU 尖峰就是掉帧的来源。按间隔排开之后，落点分散到相邻若干帧，峰值被摊平。</para>
    [Tooltip("收尾下刺的错峰间隔（秒）：0 = 全部同一帧出发；0.03 左右基本看不出延迟")]
    [SerializeField] private float diveStagger = 0.03f;

    /// <summary>刀的外观预制体（挂 <see cref="UltimateBlade"/> 组件）。</summary>
    [Header("刀阵")]
    [Tooltip("刀的预制体：挂 UltimateBlade 组件的那个 prefab。")]
    [SerializeField] private GameObject bladePrefab;

    /// <summary>刀尖在模型本地空间朝哪个轴。工程里的刀是竖着摆的，刀尖 = +Y。</summary>
    [Tooltip("刀尖在模型本地空间朝哪个轴：竖着摆的刀填 (0,1,0)；刀尖 = +Z 的横放模型填 (0,0,1)。飞行方向与转向都按这个轴去对准目标。")]
    [SerializeField] private Vector3 bladeTipAxis = new Vector3(0f, 1f, 0f);

    /// <summary>悬停/升起时刀尖朝下还是朝上。需求是倒插式：刀尖朝下。</summary>
    [Tooltip("悬停与升起时刀尖朝哪个方向：勾上 = 刀尖朝下（倒插在空中），取消 = 刀尖朝上。转向敌人时总会把刀尖对准敌人，不受这里影响。")]
    [SerializeField] private bool hoverTipDown = true;

    /// <summary>一次大招生成多少把刀。</summary>
    [Tooltip("一次大招生成多少把刀（30~40 把在桌面端毫无压力）。")]
    [SerializeField, Min(1)] private int bladeCount = 36;

    /// <summary>刀阵的最大半径（以玩家为圆心、世界 Y 轴为法线的圆）。</summary>
    [Tooltip("刀阵的最大半径：以玩家为圆心、世界 Y 轴为法线的圆。")]
    [SerializeField, Min(0.1f)] private float ringRadius = 3.5f;

    /// <summary>刀出现的最小高度（相对玩家）。</summary>
    [Tooltip("刀出现的最小高度（相对玩家脚下）。")]
    [SerializeField] private float heightMin = 1.5f;

    /// <summary>刀出现的最大高度（相对玩家）。</summary>
    [Tooltip("刀出现的最大高度（相对玩家脚下）。")]
    [SerializeField] private float heightMax = 3.5f;

    /// <summary>从这 N 把刀里随机抽取多少把真正飞出去。</summary>
    [Tooltip("从全部刀里随机抽取多少把真正飞向敌人，其余的原地悬停到最后一起消失。")]
    [SerializeField, Min(1)] private int launchCount = 15;

    /// <summary>悬停时每秒自转多少度。</summary>
    [Tooltip("悬停时每秒自转多少度（每把刀初相位随机，所以看起来是各转各的）。")]
    [SerializeField] private float spinSpeed = 45f;

    /// <summary>悬停时上下浮动的幅度（米）。</summary>
    [Tooltip("悬停时上下浮动的幅度（米）。0 = 不浮动。")]
    [SerializeField, Min(0f)] private float bobAmplitude = 0.15f;

    #endregion

    #region 飞行与伤害

    /// <summary>飞行速度（米/秒）。</summary>
    [Header("飞行与伤害")]
    [Tooltip("刀的飞行速度（米/秒）。")]
    [SerializeField, Min(0.1f)] private float flySpeed = 30f;

    /// <summary>刀飞行时用于检测的球半径。</summary>
    [Tooltip("刀飞行时用于检测的球半径（SphereCast 的粗细）。太小会从敌人边缘擦过去。")]
    [SerializeField, Min(0.01f)] private float hitRadius = 0.8f;

    /// <summary>地面层：命中这一层的物体就进入“落地”流程。</summary>
    [Tooltip("地面层：刀撞到这一层视为落地（继续前冲→停住→停留→淡出），并在这把刀的落点放爆炸特效。")]
    [SerializeField] private LayerMask groundLayer;

    /// <summary>敌人层：刀撞到这一层视为命中敌人。</summary>
    [Tooltip("敌人层：刀撞到这一层视为命中敌人（还会再要求对方身上有 Health）。")]
    [SerializeField] private LayerMask targetMask;

    /// <summary>找目标用的搜索半径。</summary>
    [Tooltip("找目标用的搜索半径：在这个范围内找最近的活着的敌人作为“集体转向”的目标。")]
    [SerializeField, Min(0.1f)] private float targetSearchRadius = 20f;

    /// <summary>单把刀的伤害。</summary>
    [Tooltip("单把刀的伤害（每把刀独立结算一次）。")]
    [SerializeField, Min(0f)] private float damage = 40f;
    [Tooltip("大招每次命中造成的韧性伤害。0 时按伤害的 25% 计算。")][SerializeField, Min(0f)] private float poiseDamage;

    /// <summary>暴击率。</summary>
    [Tooltip("暴击率（0~1）。")]
    [SerializeField, Range(0f, 1f)] private float critRate = 0.2f;

    /// <summary>暴击倍率。</summary>
    [Tooltip("暴击倍率：出暴击时伤害乘以这个数。")]
    [SerializeField, Min(1f)] private float critMultiplier = 2f;

    /// <summary>伤害类型。</summary>
    [Tooltip("伤害类型：决定敌人抗性怎么算。")]
    [SerializeField] private DamageType damageType = DamageType.Physical;
    [Header("大招音效")]
    [Tooltip("大招开始释放时播放的音效。")][SerializeField] private AudioClip castSfx;
    [Tooltip("大招释放音效延迟，从进入大招状态时计时。")][SerializeField, Min(0f)] private float castSfxDelay;
    [Tooltip("大招单把刀实际命中目标时播放的音效。")][SerializeField] private AudioClip impactHitSfx;
    [Tooltip("大招命中音效延迟，从实际伤害结算时计时。")][SerializeField, Min(0f)] private float impactHitSfxDelay;

    /// <summary>落地时的爆炸特效。</summary>
    [Tooltip("刀落地时在落点播放的特效。留空则不播。")]
    [SerializeField] private GameObject impactFx;
    [Tooltip("从大招撞击点偏移（米）。本地 Z 沿碰撞表面法线，默认离表面 0.05 米。")]
    public Vector3 impactFxOffset = new Vector3(0f, 0f, 0.05f);
    [Tooltip("大招爆炸特效相对碰撞表面朝向的旋转（度）。")]
    public Vector3 impactFxEuler;

    /// <summary>落地爆炸特效的缩放倍数。</summary>
    [Tooltip("落地爆炸特效的XYZ 各轴缩放倍数。想让爆炸更大就把这个调大，不去改预制体。")]
    [SerializeField] private Vector3 impactFxScale = Vector3.one;

    /// <summary>落点聚拢半径：落点在这个距离内的爆炸算作"同一簇"。</summary>
    [Tooltip("落点聚拢半径：两把刀的落点距离小于这个值就算同一簇，共用一份爆炸次数额度（0 = 每个落点各算一簇）。")]
    [FormerlySerializedAs("impactFxMinDistance")]
    [SerializeField, Min(0f)] private float impactFxClusterRadius = 2f;

    /// <summary>同一簇最多能炸几次。</summary>
    [Tooltip("同一簇在时间窗口内最多炸几次（0 = 不限）。所有刀砸向同一个敌人时，这一片最多就炸这么多次。")]
    [FormerlySerializedAs("impactMaxPerCluster")]
    [SerializeField, Min(0)] private int impactMaxInWindow = 3;

    /// <summary>次数额度的时间窗口：从这一簇第一次爆炸开始算。</summary>
    [Tooltip("次数窗口（秒）：从这一簇第一次爆炸开始计时，这段时间内最多炸 Impact Max In Window 次；窗口过了额度重置。0 = 不重置（整场共用一份额度）。")]
    [SerializeField, Min(0f)] private float impactWindow = 1f;

    /// <summary>撞地后继续前冲的距离。</summary>
    [Header("撞地之后")]
    [Tooltip("刀撞到地面后还会沿着飞行方向再前冲多远（米）。填 0 = 落地就停。")]
    [SerializeField, Min(0f)] private float groundForwardDistance = 0.2f;

    /// <summary>撞地后前冲的速度。</summary>
    [Tooltip("撞地后那 0.2 米用多快的速度蹭过去（米/秒）。越小越像插进地里挣扎一下。")]
    [SerializeField, Min(0.01f)] private float groundForwardSpeed = 2f;

    /// <summary>前冲结束后在场上停留多久再淡出。</summary>
    [Tooltip("前冲结束、刀停住之后，在场上停留多久才开始消失（秒）。")]
    [SerializeField, Min(0f)] private float groundLingerTime = 0.5f;

    /// <summary>悬停/升起时挂在刀身上的待机特效（白焰）。</summary>
    [Header("刀身特效")]
    [Tooltip("悬停与升起时挂在每把刀身上的待机特效（白焰）。留空则不播。")]
    [SerializeField] private GameObject bladeIdleFx;

    /// <summary>待机特效相对刀的位置偏移（刀本地坐标）。</summary>
    [Tooltip("待机特效相对刀的位置偏移（刀本地坐标）。刀尖朝下时可以往 +Y 挪，让火焰包住刀身。")]
    [SerializeField] private Vector3 idleFxOffset;

    /// <summary>待机特效的附加旋转。</summary>
    [Tooltip("待机特效额外再转多少度。留 (0,0,0) 就跟着刀的姿态走。")]
    [SerializeField] private Vector3 idleFxEuler;

    /// <summary>待机特效的缩放倍数。</summary>
    [Tooltip("待机特效的XYZ 各轴缩放倍数。")]
    [SerializeField] private Vector3 idleFxScale = Vector3.one;

    /// <summary>飞行时挂在刀身上的拖尾特效。</summary>
    [Tooltip("刀飞向敌人时挂在刀身上的拖尾特效。留空则不播。")]
    [SerializeField] private GameObject bladeTrailFx;

    /// <summary>拖尾特效相对刀的位置偏移（刀本地坐标）。</summary>
    [Tooltip("拖尾特效相对刀的位置偏移（刀本地坐标）。")]
    [SerializeField] private Vector3 trailFxOffset;

    /// <summary>拖尾特效的附加旋转。</summary>
    [Tooltip("拖尾特效额外再转多少度。默认已经把特效的 +Z 自动对齐到刀尖方向，一般不用改。")]
    [SerializeField] private Vector3 trailFxEuler;

    /// <summary>拖尾特效的缩放倍数。</summary>
    [Tooltip("拖尾特效的XYZ 各轴缩放倍数。")]
    [SerializeField] private Vector3 trailFxScale = Vector3.one;

    #endregion

    #region 场景演出

    /// <summary>大招期间场景压暗到多少（0 = 不暗，1 = 全黑）。</summary>
    [Header("场景演出")]
    [Tooltip("大招期间场景压暗的强度：0 = 不暗，1 = 全黑。")]
    [SerializeField, Range(0f, 1f)] private float dimWeight = 0.6f;

    /// <summary>压暗/恢复的过渡时长。</summary>
    [Tooltip("压暗与恢复的过渡时长（秒）。")]
    [SerializeField, Min(0.01f)] private float dimFadeTime = 0.6f;

    #endregion

    #region 能量消耗

    /// <summary>放一次大招要消耗多少能量。这个数同时就是玩家的能量上限。</summary>
    [Header("能量消耗")]
    [Tooltip("放一次大招要消耗多少能量。玩家的能量上限 = 这个数，所以“能量满”就等于“大招可用”。")]
    [SerializeField, Min(0f)] private float energyCost = 100f;
    [Tooltip("大招每命中一个目标恢复的能量。")][SerializeField, Min(0f)] private float energyGainOnHit;

    #endregion

    #region 只读属性

    /// <summary>起手动画状态名（空字符串 = 不切动画）。</summary>
    public string AnimatorStateName => animatorStateName;

    /// <summary>是否启用固定机位。</summary>
    public bool UseCameraShots => useCameraShots;

    /// <summary>前摇机位相对玩家的位置偏移。</summary>
    public Vector3 ChargeShotOffset => chargeShotOffset;

    /// <summary>前摇机位相对玩家朝向的欧拉角。</summary>
    public Vector3 ChargeShotEuler => chargeShotEuler;

    /// <summary>大招机位相对玩家的位置偏移。</summary>
    public Vector3 UltimateShotOffset => ultimateShotOffset;

    /// <summary>大招机位相对玩家朝向的欧拉角。</summary>
    public Vector3 UltimateShotEuler => ultimateShotEuler;

    /// <summary>前摇时长（秒）。</summary>
    public float ChargeTime => Mathf.Max(0f, chargeTime);

    /// <summary>撒刀时长（秒）。</summary>
    public float SpawnTime => Mathf.Max(0f, spawnTime);

    /// <summary>刀从地下升起的起始深度（米），0 = 原地出现。</summary>
    public float RiseDepth => Mathf.Max(0f, riseDepth);

    /// <summary>悬停时长（秒）。</summary>
    public float HoverTime => Mathf.Max(0f, hoverTime);

    /// <summary>集体转向时长（秒）。</summary>
    public float TurnTime => Mathf.Max(0f, turnTime);

    /// <summary>发射间隔（秒）。</summary>
    public float LaunchInterval => Mathf.Max(0.01f, launchInterval);

    /// <summary>最后一把发射后到开始收尾的等待（秒）。</summary>
    public float FadeDelay => Mathf.Max(0f, fadeDelay);

    /// <summary>收尾时长（秒）。</summary>
    public float FadeTime => Mathf.Max(0.01f, fadeTime);

    /// <summary>前摇期间玩家上升的高度（米）。</summary>
    public float RiseHeight => Mathf.Max(0f, riseHeight);

    /// <summary>玩家升到最高点所需时间（秒）。0 = 一帧到位。</summary>
    public float RiseTime => Mathf.Max(0f, riseTime);

    /// <summary>收尾时玩家落回地面所需时间（秒），同时也是剩余刀的淡出时长。</summary>
    public float FallTime => Mathf.Max(0.05f, fallTime);

    /// <summary>刀 prefab。</summary>
    public GameObject BladePrefab => bladePrefab;

    /// <summary>刀尖所在的模型本地轴（归一化；填零向量时退回 +Y）。</summary>
    public Vector3 BladeTipAxis
    {
        get
        {
            if (bladeTipAxis.sqrMagnitude < 0.0001f) return Vector3.up;
            return bladeTipAxis.normalized;
        }
    }

    /// <summary>悬停与升起时刀尖是否朝下。转向敌人时不受影响（那时刀尖一定要对准敌人）。</summary>
    public bool HoverTipDown => hoverTipDown;

    /// <summary>刀的数量。</summary>
    public int BladeCount => Mathf.Max(1, bladeCount);

    /// <summary>刀阵最大半径。</summary>
    public float RingRadius => Mathf.Max(0.1f, ringRadius);

    /// <summary>最小高度。</summary>
    public float HeightMin => Mathf.Min(heightMin, heightMax);

    /// <summary>最大高度。</summary>
    public float HeightMax => Mathf.Max(heightMin, heightMax);

    /// <summary>随机抽取的发射数量。</summary>
    public int LaunchCount => Mathf.Clamp(launchCount, 1, BladeCount);

    /// <summary>悬停自转速度（度/秒）。</summary>
    public float SpinSpeed => spinSpeed;

    /// <summary>悬停浮动幅度（米）。</summary>
    public float BobAmplitude => Mathf.Max(0f, bobAmplitude);

    /// <summary>飞行速度（米/秒）。</summary>
    public float FlySpeed => Mathf.Max(0.1f, flySpeed);

    /// <summary>飞行检测球半径。</summary>
    public float HitRadius => Mathf.Max(0.01f, hitRadius);

    /// <summary>地面层。</summary>
    public LayerMask GroundLayer => groundLayer;

    /// <summary>敌人层。</summary>
    public LayerMask TargetMask => targetMask;

    /// <summary>找目标半径。</summary>
    public float TargetSearchRadius => Mathf.Max(0.1f, targetSearchRadius);

    /// <summary>单把刀伤害。</summary>
    public float Damage => Mathf.Max(0f, damage);
    public float PoiseDamage => Mathf.Max(0f, poiseDamage);

    /// <summary>暴击率。</summary>
    public float CritRate => Mathf.Clamp01(critRate);

    /// <summary>暴击倍率。</summary>
    public float CritMultiplier => Mathf.Max(1f, critMultiplier);

    /// <summary>伤害类型。</summary>
    public DamageType DamageType => damageType;
    public AudioClip CastSfx => castSfx;
    public float CastSfxDelay => Mathf.Max(0f, castSfxDelay);
    public AudioClip ImpactHitSfx => impactHitSfx;
    public float ImpactHitSfxDelay => Mathf.Max(0f, impactHitSfxDelay);

    /// <summary>落地爆炸特效。</summary>
    public GameObject ImpactFx => impactFx;

    /// <summary>落地爆炸特效XYZ 各轴缩放倍数。</summary>
    public Vector3 ImpactFxScale => impactFxScale;

    /// <summary>落点聚拢半径（0 = 每个落点各算一簇）。</summary>
    public float ImpactFxClusterRadius => Mathf.Max(0f, impactFxClusterRadius);

    /// <summary>同一簇在时间窗口内最多炸几次（0 = 不限）。</summary>
    public int ImpactMaxInWindow => Mathf.Max(0, impactMaxInWindow);

    /// <summary>次数窗口（秒）：从这一簇第一次爆炸开始计时，0 = 不重置。</summary>
    public float ImpactWindow => Mathf.Max(0f, impactWindow);

    /// <summary>撞地后继续前冲的距离（米）。</summary>
    public float GroundForwardDistance => Mathf.Max(0f, groundForwardDistance);

    /// <summary>撞地后前冲的速度（米/秒）。</summary>
    public float GroundForwardSpeed => Mathf.Max(0.01f, groundForwardSpeed);

    /// <summary>前冲结束后停留多久再淡出（秒）。</summary>
    public float GroundLingerTime => Mathf.Max(0f, groundLingerTime);

    /// <summary>待机特效（白焰）。</summary>
    public GameObject BladeIdleFx => bladeIdleFx;

    /// <summary>待机特效的位置偏移（刀本地坐标）。</summary>
    public Vector3 IdleFxOffset => idleFxOffset;

    /// <summary>待机特效的附加旋转。</summary>
    public Vector3 IdleFxEuler => idleFxEuler;

    /// <summary>待机特效XYZ 各轴缩放倍数。</summary>
    public Vector3 IdleFxScale => idleFxScale;

    /// <summary>拖尾特效。</summary>
    public GameObject BladeTrailFx => bladeTrailFx;

    /// <summary>拖尾特效的位置偏移（刀本地坐标）。</summary>
    public Vector3 TrailFxOffset => trailFxOffset;

    /// <summary>拖尾特效的附加旋转。</summary>
    public Vector3 TrailFxEuler => trailFxEuler;

    /// <summary>拖尾特效XYZ 各轴缩放倍数。</summary>
    public Vector3 TrailFxScale => trailFxScale;

    /// <summary>收尾下刺的错峰间隔（秒，0 表示不错峰）。</summary>
    public float DiveStagger => Mathf.Max(0f, diveStagger);

    /// <summary>压暗强度。</summary>
    public float DimWeight => Mathf.Clamp01(dimWeight);

    /// <summary>压暗过渡时长。</summary>
    public float DimFadeTime => Mathf.Max(0.01f, dimFadeTime);


    /// <summary>放一次大招要消耗的能量（同时是玩家的能量上限）。</summary>
    public float EnergyCost => Mathf.Max(0f, energyCost);
    public float EnergyGainOnHit => Mathf.Max(0f, energyGainOnHit);
    [Tooltip("每次对目标实际结算一次伤害时，目标增加的怒气。目标没有 EnemyRage 组件时自动忽略。")][SerializeField, Min(0f)] private float enemyRageGain;
    public float EnemyRageGain => Mathf.Max(0f, enemyRageGain);

    /// <summary>数据是否够开一次大招：至少要有刀 prefab。</summary>
    public bool IsValid => bladePrefab != null && bladeCount > 0;

    #endregion
}
