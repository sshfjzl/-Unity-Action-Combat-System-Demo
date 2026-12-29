using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>【大招】刀阵里的一把刀：自己管自己的五个阶段，编排器只负责"发令"，不逐把推进。
/// <para>为什么让每把刀自带状态机：大招一次可能有 30~40 把刀，如果让编排器逐把写"第几把现在该干什么"，
/// 主循环会变成一堆分支；反过来，让每把刀自己知道"我在悬停/在转向/在飞"，编排器只要在时间点喊
/// <see cref="BeginTurn"/> 和 <see cref="Launch"/>，代码量不随刀数增长。</para>
/// <para>阶段：<b>Rising</b>（从地下一起升上来）→ <b>Hover</b>（原地自转+浮动）→ <b>Turning</b>（转向目标）→
/// <b>Flying</b>（直线飞行+检测）→ <b>Ground</b>（撞地后前冲→停住→停留）→ <b>Fading</b>（缩小消失）→ <b>Done</b>（交回池子）。
/// 命中敌人的刀直接从 Flying 跳 Fading。</para>
/// <para>模型朝向约定：刀尖所在的本地轴由 <see cref="UltimateDefinition.BladeTipAxis"/> 指定（默认 +Y，因为工程里的刀是竖着摆的），
/// 起飞时沿"刀尖轴指出去的世界方向"飞。</para>
/// </summary>
public class UltimateBlade : MonoBehaviour
{
    /// <summary>转向阶段的角速度（度/秒）：够快才能在大招那种节奏里"整齐地一起转过去"。</summary>
    private const float TurnDegreesPerSecond = 720f;

    /// <summary>当前所处阶段。</summary>
    private enum Phase
    {
        Rising,     // 从地下升上来（所有刀同一帧开始、同一时长）
        Hover,      // 悬停：自转 + 上下浮动
        Turning,    // 集体转向目标
        Flying,     // 直线飞行，沿途检测敌人与地面
        DiveTurn,   // 收尾：先把刀尖转成朝下（转完才允许下落）
        Diving,     // 刀尖朝下垂直下刺（没被抽中的刀在收尾时走这条）
        Ground,     // 已撞地：前冲 → 停住 → 停留
        Fading,     // 缩小消失
        Done,       // 结束，等编排器回收
    }

    /// <summary>数据来源（由编排器在生成时注入）。</summary>
    private UltimateDefinition def;

    /// <summary>伤害归属（玩家自己），传给 <see cref="DamageInfo"/>。</summary>
    private GameObject owner;

    /// <summary>当前阶段。</summary>
    private Phase phase = Phase.Done;

    // 收尾转向的起止旋转（BeginDive 记下，TickDiveTurn 插值）
    private Quaternion diveFromRotation;
    private Quaternion diveToRotation;

    // 错峰出发的延迟（秒），TickDiveTurn 里扣掉
    private float diveDelay;

    /// <summary>转向目标（敌人）。可能为 null（场上没敌人时所有刀原地悬停）。</summary>
    private Transform aimTarget;

    /// <summary>悬停基准点（世界坐标）。浮动是在这个点基础上加正弦偏移。</summary>
    private Vector3 hoverBase;

    /// <summary>升起起点（世界坐标）= 悬停点正下方 <see cref="UltimateDefinition.RiseDepth"/> 米。</summary>
    private Vector3 riseFrom;

    /// <summary>升起时长（秒），来自数据资产；0 表示不升、直接出现在悬停点。</summary>
    private float riseTime;

    /// <summary>待机特效实例（白焰）：挂在刀下面跟着走，进入飞行前收掉。</summary>
    private VfxPlayback idleFxInstance;

    /// <summary>拖尾特效实例：飞行时才有，落地或淡出时收掉。</summary>
    private VfxPlayback trailFxInstance;

    /// <summary>没被抽中的刀是否已经开始"消失倒计时"。由编排器在最后一把发射后置位。</summary>
    private bool countdownStarted;

    /// <summary>拖尾特效的本地朝向（相对刀）；起拖时算一次，之后每帧用世界旋转乘它。</summary>
    private Quaternion trailFxLocalRotation = Quaternion.identity;

    /// <summary>落地爆炸的"放行"回调：由编排器判断这个落点附近是否已经播过爆炸
    /// （多把刀砍在同一片地上时只放一次，避免一层特效叠在一起过曝）。</summary>
    private Func<Vector3, bool> canPlayImpact;

    /// <summary>飞行方向。起飞那一刻按自身 forward 定死，之后不再改 —— 否则被别的脚本转一下朝向，刀就会拐弯。</summary>
    private Vector3 flyDir = Vector3.forward;

    /// <summary>当前阶段已经过去多久（秒）。</summary>
    private float phaseTimer;

    /// <summary>本次淡出的时长（秒）；&lt;= 0 表示用资产里的 FadeTime。由编排器在收尾时指定。</summary>
    private float fadeDuration = -1f;

    /// <summary>飞行最长寿命（秒）：打空的刀到点自动淡出，保证"最后一把刀结束"一定会发生。</summary>
    private const float MaxFlightTime = 2f;

    /// <summary>没被抽中的刀：从悬停开始算多少秒后自己消失。</summary>
    private const float UnselectedLifeTime = 1f;

    /// <summary>没被抽中的刀已经悬停了多久。</summary>
    private float idleTimer;

    /// <summary>落地阶段已经过去多久（秒）。</summary>
    private float groundTimer;

    /// <summary>撞地后还要再前冲多少米（每帧扣一点，扣到 0 就停住）。</summary>
    private float groundForwardLeft;

    /// <summary>自转初相位：让 40 把刀不要像军训一样同步转。</summary>
    private float spinPhase;

    /// <summary>浮动初相位。</summary>
    private float bobPhase;

    /// <summary>浮动频率（每把略有差别）。</summary>
    private float bobSpeed = 1f;

    /// <summary>这把刀是否被选中要飞出去。没被选中的转向之后继续悬停，最后跟着一起淡出。</summary>
    private bool selected;

    /// <summary>是否已经结算过伤害（一把刀只结算一次）。</summary>
    /// <summary>这一把刀已经打到过的敌人（每把刀各一份，去重用）。
    /// <para>刀命中不停，沿路每帧都会重新扫到同一个身体，靠这个集合保证"同一个敌人只吃一刀一下"。</para></summary>
    private readonly HashSet<Health> hitTargets = new HashSet<Health>();

    /// <summary>是否已经结束（编排器据此回收进池）。</summary>
    public bool IsDone => phase == Phase.Done;

    /// <summary>是否已经落地（含落地后停留/淡出/结束）。
    /// <para>编排器用"落地"而不是"结束"来推进下一段：刀落地之后还要贴地停一下再缩小消失，
    /// 那段时间天上没有任何事发生，拿 IsDone 当门槛就会干等一两秒。</para></summary>
    public bool HasLanded => phase == Phase.Ground || phase == Phase.Fading || phase == Phase.Done;

    /// <summary>这把刀是否被选中飞出去。</summary>
    public bool Selected => selected;

    /// <summary>由编排器调用：把这把刀放到指定位置并进入悬停。
    /// <para>参数 definition：大招数据；参数 ownerObject：伤害归属；参数 hoverPosition：悬停点（世界坐标）；
    /// 参数 willLaunch：是否被选中飞出去。</para></summary>
    /// <param name="definition">大招数据资产。</param>
    /// <param name="ownerObject">伤害归属（玩家 GameObject）。</param>
    /// <param name="hoverPosition">悬停的世界坐标。</param>
    /// <param name="willLaunch">是否被选中飞出去。</param>
    public void Initialize(UltimateDefinition definition, GameObject ownerObject, Vector3 hoverPosition, bool willLaunch, Func<Vector3, bool> canPlayImpact = null)
    {
        def = definition;
        owner = ownerObject;
        hoverBase = hoverPosition;
        selected = willLaunch;
        this.canPlayImpact = canPlayImpact;
        hitTargets.Clear();
        fadeDuration = -1f;
        phaseTimer = 0f;
        idleTimer = 0f;
        countdownStarted = false;
        groundTimer = 0f;
        aimTarget = null;

        // 每把刀的相位/频率都不一样，40 把刀才不会像同步舞蹈。
        spinPhase = Random.Range(0f, Mathf.PI * 2f);
        bobPhase = Random.Range(0f, Mathf.PI * 2f);
        bobSpeed = Random.Range(0.8f, 1.4f);

        // 出发点在悬停点正下方：所有刀同一帧从地下钻出来，而不是依次凭空出现。
        riseFrom = hoverPosition + Vector3.down * def.RiseDepth;
        riseTime = def.SpawnTime;

        transform.position = riseFrom;
        // 升起与悬停时的姿态：默认刀尖朝下（倒插式），由数据资产的 Hover Tip Down 决定。
        transform.rotation = LookAlong(def.HoverTipDown ? Vector3.down : Vector3.up);
        transform.localScale = Vector3.one;
        phase = riseTime > 0f && def.RiseDepth > 0f ? Phase.Rising : Phase.Hover;

        // 一起手就挂上白焰：升起与悬停期间刀身上一直有火，飞行那一刻才收。
        StartIdleFx();
    }

    /// <summary>由编排器调用：开始转向目标（所有刀都转，包括没被选中的）。
    /// <para>参数 target：敌人的 Transform，可以为 null（没敌人时就地继续悬停）。</para>
    /// <param name="target">转向目标。</param>
    public void BeginTurn(Transform target)
    {
        aimTarget = target;
        phaseTimer = 0f;
        phase = Phase.Turning;
    }

    /// <summary>由编排器调用：让这把刀起飞。只对被选中的刀调用。</summary>
    public void Launch()
    {
        if (phase == Phase.Flying || phase == Phase.Done) return;
        selected = true;
        BeginFly();
    }

    /// <summary>由编排器调用：没被抽中的刀收尾 —— 刀尖转成朝下，同时垂直刺向地面。
    /// <para>效果与选中刀完全一致（沿途扫敌人、落地爆炸、落地后停留再淡出），区别只在冲刺方向：
    /// 选中刀是沿"朝向目标"飞，这批是沿世界 <see cref="Vector3.down"/> 垂直插下去。</para>
    /// <para>已经进入落地/淡出/飞行阶段的刀不再理会，避免重复改向把正在落地的刀又拽回空中。</para></summary>
    public void BeginDive()
    {
        BeginDive(0f);
    }

    /// <summary>带延迟的下刺：等 delay 秒再开始转向与下落。
    /// <para>用来把多把刀的落地摊到相邻若干帧，避免"同一帧 N 个爆炸"的 CPU 尖峰。</para></summary>
    /// <param name="delay">延迟时长（秒），0 表示立刻开始。</param>
    public void BeginDive(float delay)
    {
        if (def == null || phase == Phase.Done) return;
        if (phase == Phase.Flying || phase == Phase.Diving || phase == Phase.Ground || phase == Phase.Fading) return;

        // 不能"瞬间把旋转掰到朝下就开始掉"：观感上就是"没转，直接掉"。先走一段转向，
        // 转完（TickDiveTurn）才真正开始下落——所有刀同一帧开始转，所以落下的时机也是齐的。
        diveFromRotation = transform.rotation;
        diveToRotation = LookAlong(Vector3.down);
        flyDir = Vector3.down;
        diveDelay = Mathf.Max(0f, delay);
        StopIdleFx();
        phaseTimer = 0f;
        phase = Phase.DiveTurn;
    }

    /// <summary>收尾转向：从"朝着敌人"的朝向平滑转到"刀尖朝下"，转完切到下落。</summary>
    private void TickDiveTurn()
    {
        phaseTimer += Time.deltaTime;

        // 错峰：还没轮到自己就先停在原地（朝向也先不动），到点再开始转。
        if (phaseTimer < diveDelay) return;

        float turnTime = phaseTimer - diveDelay;
        float k = def.TurnTime > 0f ? Mathf.Clamp01(turnTime / def.TurnTime) : 1f;

        transform.rotation = Quaternion.Slerp(diveFromRotation, diveToRotation, Mathf.SmoothStep(0f, 1f, k));

        if (k >= 1f)
        {
            transform.rotation = diveToRotation;
            StartTrailFx();
            phaseTimer = 0f;
            phase = Phase.Diving;
        }
    }

    /// <summary>由编排器调用：开始淡出（收尾阶段所有还活着的刀一起缩掉）。</summary>
    public void BeginFade()
    {
        BeginFade(-1f);
    }

    /// <summary>由编排器调用：指定淡出时长地开始淡出。
    /// <para>为什么需要指定：收尾时玩家要同步下降，剩下的刀必须**正好在玩家落地那一刻**消失，
    /// 所以时长由编排器按"下降时长"传进来，而不是用资产里的固定值。</para></summary>
    /// <param name="duration">淡出时长（秒）；&lt;= 0 表示用资产里的 <see cref="UltimateDefinition.FadeTime"/>。</param>
    public void BeginFade(float duration)
    {
        if (phase == Phase.Fading || phase == Phase.Done) return;
        fadeDuration = duration;
        StopIdleFx();
        StopTrailFx();
        phaseTimer = 0f;
        phase = Phase.Fading;
    }

    /// <summary>由编排器每帧调用：还没射出去的刀持续朝目标身上一点看。
    /// <para>为什么不是只在 <see cref="BeginTurn"/> 时转一次：目标会移动，
    /// 刀停在半空不动就会朝"它当初站的位置"飞出去。需求是"只要还没射出去就可以随时改方向"。</para>
    /// <para>飞行/落地/淡出阶段的刀不再理会，避免已经出膛的刀在空中拐弯。</para></summary>
    /// <param name="worldPoint">要瞄准的世界坐标（目标身上一点）。</param>
    public void AimAt(Vector3 worldPoint)
    {
        if (phase == Phase.Flying || phase == Phase.Ground || phase == Phase.Fading || phase == Phase.Done) return;

        Vector3 dir = worldPoint - transform.position;
        if (dir.sqrMagnitude <= 0.0001f) return;

        // 转向动画阶段（Phase.Turning）只更新方向，不抢旋转：
        // 那一段的"扫过去"节奏由 TickTurning 的角速度控制，被这里每帧硬掰就变成瞬间转头了。
        if (phase != Phase.Turning) transform.rotation = LookAlong(dir);
        flyDir = dir.normalized;
    }

    /// <summary>挂上待机特效（白焰）。
    /// <para>为什么**不做**成子物体：刀被回收时会 SetActive(false)，而 Unity 不允许在父物体
    /// 激活状态切换的过程中给子物体改父级（会报 "Cannot set the parent ... while activating or
    /// deactivating the parent GameObject"）。改成世界空间里独立存在、每帧由 <see cref="SyncFx"/>
    /// 手动跟住刀的位置与朝向，回收时就能安全地回池。</para></summary>
    private void StartIdleFx()
    {
        StopIdleFx();
        if (def.BladeIdleFx == null) return;

        idleFxInstance = new VfxPlayback(VfxPool.Play(def.BladeIdleFx, transform.TransformPoint(def.IdleFxOffset),
            transform.rotation * Quaternion.Euler(def.IdleFxEuler), def.IdleFxScale));

        SyncFx();
    }

    /// <summary>收掉待机特效（回池）。可重复调用。</summary>
    private void StopIdleFx()
    {
        idleFxInstance.Stop();
        idleFxInstance = default;
    }

    /// <summary>挂上拖尾特效。
    /// <para>朝向：把特效的本地 +Z 转到刀尖轴上，这样"沿 -Z 往外拖"的拖尾 prefab 会顺着
    /// 刀飞的方向拉尾，而不是横着甩。</para></summary>
    private void StartTrailFx()
    {
        StopTrailFx();
        if (def.BladeTrailFx == null) return;

        trailFxLocalRotation = Quaternion.FromToRotation(Vector3.forward, TipAxis) * Quaternion.Euler(def.TrailFxEuler);
        trailFxInstance = new VfxPlayback(VfxPool.Play(def.BladeTrailFx, transform.TransformPoint(def.TrailFxOffset),
            transform.rotation * trailFxLocalRotation, def.TrailFxScale));
        SyncFx();
    }

    /// <summary>收掉拖尾特效（回池）。可重复调用。</summary>
    private void StopTrailFx()
    {
        trailFxInstance.Stop();
        trailFxInstance = default;
    }

    /// <summary>把两个特效钉到刀身上（世界坐标）。
    /// <para>每帧调一次，代替"挂成子物体"的自动跟随；这样特效可以随时安全回池。</para></summary>
    private void SyncFx()
    {
        if (idleFxInstance.Active)
        {
            idleFxInstance.Follow(
                transform.TransformPoint(def.IdleFxOffset),
                transform.rotation * Quaternion.Euler(def.IdleFxEuler));
        }

        if (trailFxInstance.Active)
        {
            trailFxInstance.Follow(
                transform.TransformPoint(def.TrailFxOffset),
                transform.rotation * trailFxLocalRotation);
        }
    }

    /// <summary>被禁用（回收到池里 / 场景卸载）时兜底收掉两个特效。
    /// <para>特效已经不在刀名下，所以这里的回池不会再触发 SetParent 报错。</para></summary>
    private void OnDisable()
    {
        StopIdleFx();
        StopTrailFx();
    }

    /// <summary>每帧按当前阶段推进。</summary>
    private void Update()
    {
        if (def == null || phase == Phase.Done) return;

        switch (phase)
        {
            case Phase.Rising: TickRising(); break;
            case Phase.Hover: TickHover(); break;
            case Phase.Turning: TickTurning(); break;
            case Phase.DiveTurn: TickDiveTurn(); break;
            case Phase.Flying:
            case Phase.Diving: TickFlying(); break;
            case Phase.Ground: TickGround(); break;
            case Phase.Fading: TickFading(); break;
        }

        // 特效不在刀名下，每帧手动跟一次：位置随刀走、朝向随刀转。
        SyncFx();
    }

    /// <summary>从地下升上来：沿世界向上匀速走到悬停点，到位后转入悬停。
    /// <para>用"走了升起时长的几分之几"而不是速度，是为了所有刀<b>同时到位</b>——
    /// 每把刀起点深浅一样、时长也一样，所以它们齐刷刷冒出来，不会有的先到有的后到。</para></summary>
    private void TickRising()
    {
        phaseTimer += Time.deltaTime;

        float k = riseTime > 0f ? Mathf.Clamp01(phaseTimer / riseTime) : 1f;
        transform.position = Vector3.Lerp(riseFrom, hoverBase, k);

        if (k < 1f) return;

        transform.position = hoverBase;
        phaseTimer = 0f;
        phase = Phase.Hover;
    }

    /// <summary>刀尖在模型本地空间朝哪个轴（来自数据资产，默认 +Y）。</summary>
    private Vector3 TipAxis => def != null ? def.BladeTipAxis : Vector3.up;

    /// <summary>把"本地 +Z"映射到刀尖轴上的修正旋转。让"用 LookRotation 对准 +Z"的常规写法能用到任意刀尖轴上。</summary>
    private Quaternion AxisFix => Quaternion.FromToRotation(Vector3.forward, TipAxis);

    /// <summary>求一个"让刀尖指向 dir"的旋转。
    /// <para>参数 dir：希望刀尖指向的世界方向；方向为零时返回当前旋转。</para>
    /// <para>原理：<c>LookRotation(dir)</c> 让本地 +Z 对准 dir，再左乘 <see cref="AxisFix"/> 的逆，
    /// 就把"本地 +Z"换成了"本地刀尖轴"。</para></summary>
    /// <param name="dir">希望刀尖指向的世界方向。</param>
    private Quaternion LookAlong(Vector3 dir)
    {
        if (dir.sqrMagnitude < 0.0001f) return transform.rotation;

        Vector3 forward = dir.normalized;
        // 方向与世界 Y 平行时 LookRotation 没有参考上方向会算歪，换一个参考轴。
        Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.999f ? Vector3.forward : Vector3.up;
        return Quaternion.LookRotation(forward, up) * Quaternion.Inverse(AxisFix);
    }

    /// <summary>悬停：绕刀尖轴慢转 + 上下正弦浮动。
    /// <para>没被抽中的刀在这里自己计时：从开始悬停算起 <see cref="UnselectedLifeTime"/> 秒后
    /// 自己淡出消失，不等别人、不等收尾。这样"天上还剩几把刀飘着"最多只存在 1 秒。</para></summary>
    private void TickHover()
    {
        transform.Rotate(TipAxis, def.SpinSpeed * Time.deltaTime, Space.Self);

        float bob = Mathf.Sin(Time.time * bobSpeed + bobPhase + spinPhase) * def.BobAmplitude;
        transform.position = hoverBase + Vector3.up * bob;

        if (selected || !countdownStarted) return;

        idleTimer += Time.deltaTime;
        if (idleTimer >= UnselectedLifeTime) BeginFade();
    }

    /// <summary>由编排器调用：最后一把刀发射出去之后，开始给"没被抽中的刀"倒计时。
    /// <para>这样没被抽中的刀在整个发射阶段都留在天上，等最后一把飞出去再过
    /// <see cref="UnselectedLifeTime"/> 秒一起消失，而不是升上来 1 秒就散。</para></summary>
    public void BeginUnselectedCountdown()
    {
        if (selected) return;
        countdownStarted = true;
        idleTimer = 0f;
    }

    /// <summary>转向：朝目标身上一点（目标脚底 +1 米，打身体而不是打鞋）转过去。
    /// <para>转够 <see cref="UltimateDefinition.TurnTime"/> 之后：被选中的起飞，没被选中的回到悬停 ——
    /// 但悬停基准点要更新成当前位置，否则会"啪"地弹回原位。</para></summary>
    private void TickTurning()
    {
        phaseTimer += Time.deltaTime;

        if (aimTarget != null)
        {
            Vector3 aimPoint = aimTarget.position + Vector3.up * 1f;
            Vector3 dir = aimPoint - transform.position;
            if (dir.sqrMagnitude > 0.0001f)
            {
                Quaternion want = LookAlong(dir);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, want, TurnDegreesPerSecond * Time.deltaTime);
            }
        }

        if (phaseTimer < def.TurnTime) return;

        // 转完都先回悬停：被抽中的刀要等编排器按 Launch Interval 一把一把发令（Launch()），
        // 这里如果直接起飞，20 把会在同一帧全飞出去，间隔就形同虚设。
        hoverBase = transform.position;
        phaseTimer = 0f;
        idleTimer = 0f;
        phase = Phase.Hover;
    }

    /// <summary>进入飞行阶段：方向按"此刻刀尖指向的世界方向"定死。
    /// <para>同时做特效换班：收掉白焰、挂上拖尾 —— 拖尾只在真的在动的时候才有意义，
    /// 悬停时挂着会看起来像"火一直在原地烧"。</para></summary>
    private void BeginFly()
    {
        flyDir = (transform.rotation * TipAxis).normalized;
        StopIdleFx();
        StartTrailFx();
        phaseTimer = 0f;
        phase = Phase.Flying;
    }

    /// <summary>飞行：先查敌人、再查地面，都没撞到就前进一帧的距离。
    /// <para>用 <see cref="Physics.SphereCast"/> 而不是 <see cref="Physics.Raycast"/>：刀有粗细，
    /// 射线会从敌人肩膀边缘穿过去。用"这一帧要走多远"当检测距离，高速刀也不会穿模。</para></summary>
    private void TickFlying()
    {
        // 飞行寿命：打空（没命中敌人、也没撞到地面层）的刀不能一直飞下去。
        // 不设这条的话它会永远处于"被选中且还活着"，编排器就永远等不到"最后一把刀结束"，
        // 表现为伤害早就打完了、天上还剩几把刀悬在那里不消失。
        phaseTimer += Time.deltaTime;
        if (phaseTimer >= MaxFlightTime)
        {
            BeginFade();
            return;
        }

        float step = def.FlySpeed * Time.deltaTime;
        Vector3 origin = transform.position;

        // ① 命中敌人：扣血，但**不停**——刀会沿着当前飞行方向继续前进，直到撞到地面层。
        //    同一把刀对同一个敌人只结算一次（沿路每帧都会扫到它），换目标才会再扣。
        if (def.TargetMask.value != 0 &&
            Physics.SphereCast(origin, def.HitRadius, flyDir, out RaycastHit enemyHit, step, def.TargetMask, QueryTriggerInteraction.Ignore))
        {
            TryHitEnemy(enemyHit);
        }

        // ② 撞到地面层：进入落地流程（不是立刻消失）。
        if (def.GroundLayer.value != 0 &&
            Physics.SphereCast(origin, def.HitRadius, flyDir, out RaycastHit groundHit, step, def.GroundLayer, QueryTriggerInteraction.Ignore))
        {
            Land(groundHit);
            return;
        }

        transform.position = origin + flyDir * step;
    }

    /// <summary>对碰到的敌人结算一次伤害。**刀不会因此停下** —— 命中后继续沿飞行方向前进，
    /// 直到撞到 <see cref="UltimateDefinition.GroundLayer"/> 才进入落地流程。
    /// <para>同一把刀对同一个敌人只扣一次：飞行的每一帧都可能重新扫到同一个身体，
    /// 用 <see cref="hitTargets"/> 去重；扫到同一个敌人就直接当"没新目标"，继续飞。</para></summary>
    /// <param name="hit">命中信息。</param>
    private void TryHitEnemy(RaycastHit hit)
    {
        Health hp = hit.collider.GetComponentInParent<Health>();
        if (hp == null || hp.IsDead) return;
        if (!hitTargets.Add(hp)) return;     // 这把刀已经打过它了

        if (hp.TryTakeDamage(new DamageInfo(def.Damage, def.CritRate, def.CritMultiplier, def.DamageType,
            owner, def.PoiseDamage > 0f ? def.PoiseDamage : def.Damage * 0.25f, false, def.EnemyRageGain)))
            CombatAudio.PlayDelayed(def.ImpactHitSfx, hp.transform.position, def.ImpactHitSfxDelay);
    }

    /// <summary>在指定点放一次爆炸特效；放不放由编排器的额度裁决（同一簇最多 N 次）。</summary>
    /// <param name="point">爆炸位置（世界坐标）。</param>
    /// <param name="normal">爆炸朝向的参考法线，零向量时用世界 up。</param>
    private void PlayImpact(Vector3 point, Vector3 normal)
    {
        if (def.ImpactFx == null) return;
        if (canPlayImpact != null && !canPlayImpact(point)) return;

        Vector3 up = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector3.up;
        Quaternion basis = Quaternion.LookRotation(up);
        VfxPool.Play(def.ImpactFx, point + basis * def.impactFxOffset,
            basis * Quaternion.Euler(def.impactFxEuler), def.ImpactFxScale);
    }

    /// <summary>落地的第一个瞬间：把刀贴到命中点、在落点放爆炸特效、进入 Landing 流程。
    /// <para>参数 hit：地面命中信息，<c>hit.point</c> 是落点，<c>hit.normal</c> 用来给特效定朝向。</para></summary>
    /// <param name="hit">地面命中信息。</param>
    private void Land(RaycastHit hit)
    {
        // 垂直下刺落地时不再"贴地前冲"：前进方向就是竖直向下，再冲就钻进地里去了。
        bool diving = phase == Phase.Diving;

        transform.position = hit.point;
        groundTimer = 0f;
        groundForwardLeft = diving ? 0f : def.GroundForwardDistance;
        phase = Phase.Ground;

        // 落地就不飞了，拖尾再挂着会拖出"静止的尾巴"。
        StopTrailFx();

        // 落地爆炸：同一簇的额度由编排器的 canPlayImpact 裁决（默认一簇最多 3 次）。
        PlayImpact(hit.point, hit.normal);
    }

    /// <summary>落地之后：贴着地面再往前蹭一小段（默认 0.2 米）→ 停住 → 停留一小会儿（默认 0.5 秒）→ 淡出。
    /// <para>用"还剩多少米"而不是"还能走几秒"：前冲距离是需求给死的（0.2 米），
    /// 按时间算的话换飞行速度就会跟着变，观感不固定。</para></summary>
    private void TickGround()
    {
        // ① 前冲：按距离结算，剩多少走多少，最后一帧不会冲过头。
        if (groundForwardLeft > 0f)
        {
            float step = def.GroundForwardSpeed * Time.deltaTime;
            if (step > groundForwardLeft) step = groundForwardLeft;

            transform.position += flyDir * step;
            groundForwardLeft -= step;

            // 还在前冲，停留计时不累加（前冲不该算进"停住 0.5 秒"里）。
            groundTimer = 0f;
            return;
        }

        // ② 停住 → 停留。
        groundTimer += Time.deltaTime;
        if (groundTimer < def.GroundLingerTime) return;

        // ③ 淡出。
        BeginFade();
    }

    /// <summary>淡出：整体缩小到 0。用缩放而不是透明度，是因为 30~40 把刀共享一个材质，
    /// 逐个改材质透明度会打断合批；而且缩小消失对线框模型来说本来就更自然。</summary>
    private void TickFading()
    {
        phaseTimer += Time.deltaTime;

        float duration = fadeDuration > 0f ? fadeDuration : def.FadeTime;
        if (duration <= 0f) duration = 0.0001f;

        float k = 1f - Mathf.Clamp01(phaseTimer / duration);
        transform.localScale = Vector3.one * k;

        if (k <= 0f)
        {
            transform.localScale = Vector3.one;
            phase = Phase.Done;
        }
    }
}
