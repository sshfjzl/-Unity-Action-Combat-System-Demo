using System.Collections.Generic;
using UnityEngine;

/// <summary>【大招】刀阵演出的编排器：只按时间轴发令，不逐把推进刀的细节。
/// <para>时间轴（全部从按下 Q 那一刻算起，单位秒）：
/// <b>前摇</b> → <b>撒刀</b> → <b>悬停</b> → <b>集体转向</b> → <b>依次发射</b> → <b>收尾</b>。
/// 每个时刻都从 <see cref="UltimateDefinition"/> 读，代码里不写死。</para>
/// <para>职责边界：本类负责"什么时候生成、什么时候转向、什么时候发射、什么时候收尾"，
/// 以及相机切换、场景压暗、玩家无敌这几个演出开关；单把刀怎么飞、怎么撞、怎么消失，
/// 由 <see cref="UltimateBlade"/> 自己管。</para>
/// <para>演出期间玩家完全不能移动：本状态是 DecideState 的最高优先级（除死亡），
/// 所以 Move/Dodge/Attack 分支都不会被选中，PlayerMove 的位移路径自然不会被调用。</para>
/// </summary>
public class PlayerUltimateState : PlayerStateBase
{
    /// <summary>切大招动画的淡入时长。</summary>
    private const float AnimFadeTime = 0.08f;

    private readonly PlayerController controller;
    private readonly System.Func<Vector3, bool> claimImpact;

    // 在开局和蓄力阶段分批准备。所有刀仍在原来的时间点一起升起。
    internal System.Collections.IEnumerator Prepare(UltimateDefinition definition)
    {
        yield return null;
        if (definition == null || !definition.IsValid) yield break;
        VfxPool.QueueWarmup(definition.BladeIdleFx, definition.BladeCount);
        VfxPool.QueueWarmup(definition.BladeTrailFx, definition.LaunchCount);
        VfxPool.QueueWarmup(definition.ImpactFx, Mathf.Min(definition.LaunchCount, 8));
        while (definition != null && pool.Count + blades.Count < definition.BladeCount)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 0.0006;
            for (int i = 0; i < 4 && pool.Count + blades.Count < definition.BladeCount; i++)
            {
                var blade = CreateBlade(definition);
                if (blade == null) yield break;
                blade.gameObject.SetActive(false);
                pool.Push(blade);
                if (Time.realtimeSinceStartupAsDouble >= deadline) break;
            }
            yield return null;
        }
    }

    private UltimateBlade CreateBlade(UltimateDefinition definition)
    {
        var instance = Object.Instantiate(definition.BladePrefab, Container, false);
        if (instance.TryGetComponent(out UltimateBlade blade)) return blade;
        Debug.LogError($"[{definition.name}] 刀 Prefab 缺少 UltimateBlade 组件。", definition);
        Object.Destroy(instance);
        return null;
    }

    internal void Dispose()
    {
        if (container != null) Object.Destroy(container.gameObject);
    }

    /// <summary>场上活着的刀（含悬停中的、飞出去的、已经落地的）。</summary>
    private readonly List<UltimateBlade> blades = new List<UltimateBlade>();

    /// <summary>已结束的刀，下次直接复用（对象池）。</summary>
    private readonly Stack<UltimateBlade> pool = new Stack<UltimateBlade>();

    /// <summary>被选中要飞出去的刀，按发射顺序排队。</summary>
    private readonly List<UltimateBlade> launchQueue = new List<UltimateBlade>();

    /// <summary>每一把刀是否被选中（下标同生成序号）。</summary>
    private readonly List<bool> launchFlags = new List<bool>();

    /// <summary>已经播过爆炸的落点（每一簇一个代表点），下标与 <see cref="impactCounts"/> / <see cref="impactWindowStarts"/> 对应。</summary>
    private readonly List<Vector3> impactPoints = new List<Vector3>();

    /// <summary>每一簇在当前时间窗口里已经炸了几次，对照 <see cref="UltimateDefinition.ImpactMaxInWindow"/> 发额度。</summary>
    private readonly List<int> impactCounts = new List<int>();

    /// <summary>每一簇这个时间窗口是从什么时候开始的（<see cref="Time.time"/>）。
    /// <para>窗口一过，这一簇的次数额度就会重置 —— 否则整场大招这一片只能炸固定次数。</para></summary>
    private readonly List<float> impactWindowStarts = new List<float>();

    /// <summary>找目标用的复用容器。</summary>
    private readonly Collider[] buffer = new Collider[16];

    /// <summary>刀的父物体（懒创建），避免几十个 (Clone) 散落在场景根节点。</summary>
    private Transform container;

    /// <summary>本次正在演的大招。</summary>
    private UltimateDefinition skill;

    /// <summary>已受理、还没轮到 Enter 的大招（状态机下一帧才切进来）。</summary>
    private UltimateDefinition pending;

    /// <summary>是否正在演。</summary>
    private bool playing;

    /// <summary>开始时刻，所有时间点都以它为基准。</summary>
    private float startTime;

    /// <summary>已经生成到第几把。</summary>
    private int spawnedCount;

    /// <summary>已经发射到第几把。</summary>
    private int launchedCount;

    /// <summary>下一把刀的发射时刻。</summary>
    private float nextLaunchAt;

    /// <summary>是否已经通知"没被抽中的刀"开始消失倒计时。</summary>

    /// <summary>是否已经开始集体转向。</summary>
    private bool turnStarted;

    /// <summary>玩家是否已经升到最高点。到点之后天上的刀才开始集体转向（需求：升到顶再转）。</summary>
    private bool riseDone;

    /// <summary>起手那一刻玩家的高度：升空/下降都以它为基准，结束时精确落回这个高度。</summary>
    private float groundedY;

    /// <summary>开始下降的时刻（<see cref="Time.time"/>）；0 = 还没开始。</summary>
    private float fallStartAt;

    /// <summary>是否已经进入收尾。</summary>
    private bool fadeStarted;

    /// <summary>相机是否已经从前摇机位切到大招机位。</summary>
    /// <summary>用来提示"最后一次发射之后"的时间点（日志/兜底用）。</summary>
    private float fadeStartAt;

    // ── 玩家灯光：只记"原来物体是不是激活"，关大时还原 ──
    private bool lightApplied;
    private bool lightObjectWasActive;

    /// <summary>把玩家灯光关掉，并把物体还原成开大前的激活状态。</summary>
    /// <para>亮度/范围从头到尾没被改过，所以这里只需要关组件 + 还原物体激活状态。</para>
    private void RestorePlayerLight()
    {
        if (!lightApplied) return;

        Light ultimateLight = controller.UltimateLight;
        if (ultimateLight != null)
        {
            ultimateLight.enabled = false;
            ultimateLight.gameObject.SetActive(lightObjectWasActive);
        }

        lightApplied = false;
    }

    /// <summary>所有刀是否都已落地（不包含已被回收的）。</summary>
    /// <returns>true = 全部落地/淡出/结束。</returns>
    private bool AllBladesLanded()
    {
        for (int i = 0; i < blades.Count; i++)
        {
            if (!blades[i].HasLanded) return false;
        }
        return true;
    }

    /// <summary>兜底硬收场的时间点：万一某把飞刀永远不落地，到点也强制收场，绝不让玩家被锁住。</summary>
    private float hardStopAt;

    /// <summary>兜底余量：最后一次发射之后最多再等这么久，无条件收场。</summary>
    private const float HardStopGrace = 6f;

    private bool cameraSwitched;

    /// <summary>起手瞬间玩家的位置：两个机位都是相对玩家的，以这一刻为基准换算。
    /// <para>用"起手那一刻"而不是每帧读玩家位置：机位一旦锁定就不该再跟着人走，
    /// 否则玩家被击退、被推挤时机位会一起飘。</para></summary>
    private Vector3 cameraBasePosition;

    /// <summary>起手瞬间玩家的朝向。</summary>
    private Quaternion cameraBaseRotation = Quaternion.identity;

    /// <summary>是否正在演大招。</summary>
    public bool IsPlaying => playing;

    /// <summary>是否已受理请求、等下一帧进入。</summary>
    public bool HasPending => pending != null;

    /// <summary>构造函数：只存控制器引用，组件都通过它借。</summary>
    /// <param name="controller">玩家总控。</param>
    public PlayerUltimateState(PlayerController controller)
    {
        this.controller = controller;
        claimImpact = ClaimImpact;
    }

    /// <summary>登记一次大招请求。这里只排队，真正的进入由状态机调 <see cref="Enter"/>。
    /// <para>参数 definition：大招数据；数据不完整（没有刀 prefab）时只警告并拒绝，不进入。</para></summary>
    /// <param name="definition">大招数据资产。</param>
    public void RequestCast(UltimateDefinition definition)
    {
        if (definition == null) return;
        if (playing || pending != null)
        {
            return;
        }

        if (!definition.IsValid)
        {
            Debug.LogWarning($"[{definition.name}] 大招数据不完整：需要指定刀 Prefab，且刀数量大于 0。", definition);
            return;
        }

        // 能量不足直接拒绝：这条日志是给玩家看的"为什么按了没反应"，不能静默。
        PlayerEnergy energy = controller.Energy;
        if (energy != null && !energy.HasEnough(definition.EnergyCost))
        {
            Debug.Log($"[大招] 能量不足：{energy.Current:F0} / {energy.Max:F0}（需要 {definition.EnergyCost:F0}）", controller);
            return;
        }

        pending = definition;
    }

    /// <summary>进入大招：锁死输入与位移、登记前摇、切前摇机位、开始压暗、提前抽签决定哪几把飞出去。</summary>
    public override void Enter()
    {
        skill = pending;
        pending = null;

        if (skill == null) { Cleanup(); return; }

        playing = true;
        startTime = Time.time;
        // 大招起手即无敌，蓄力只控制镜头和飞刀的时间轴。
        controller.Health.Defense.BeginPlayerCast(0f, parryable: false, invulnerable: true);
        CombatAudio.PlayDelayed(skill.CastSfx, controller.transform.position, skill.CastSfxDelay);

        // 扣能量：放在 Enter 而不是 RequestCast —— 请求只是"排队"，真正开演才该扣；
        // 放在请求那一刻的话，排队期间被打断就白扣一次。
        if (controller.Energy != null) controller.Energy.TrySpend(skill.EnergyCost);
        spawnedCount = 0;
        launchedCount = 0;
        nextLaunchAt = 0f;
        turnStarted = false;
        riseDone = false;
        fallStartAt = 0f;
        fadeStarted = false;
        fadeStartAt = 0f;
        hardStopAt = 0f;
        cameraSwitched = false;

        blades.Clear();
        launchQueue.Clear();
        launchFlags.Clear();
        impactPoints.Clear();
        impactCounts.Clear();
        impactWindowStarts.Clear();

        // 【开大瞬间转向】先把玩家朝向拧到目标方向，再抓机位基准 ——
        // 顺序反了的话机位还按旧朝向换算，前摇机位会偏到背后去；
        // 飞刀也沿用这次转向，不会一边飞一边被玩家自己的朝向带歪。
        Transform aimAtStart = FindTarget();
        if (aimAtStart != null) FaceTowards(aimAtStart.position);

        // 【抽签】先决定"哪几把会飞"，再按时间陆续生成。
        // 用"反复随机取下标 + 去重"而不是洗牌再取前 M 个：M 远小于 N 时这一步就够了，
        // 而且能保证 M 一定取满（guard 是防呆，不是逻辑）。
        int total = skill.BladeCount;
        for (int i = 0; i < total; i++) launchFlags.Add(false);

        int wanted = skill.LaunchCount;
        int chosen = 0;
        int guard = 0;
        while (chosen < wanted && guard < total * 8)
        {
            int index = Random.Range(0, total);
            if (!launchFlags[index])
            {
                launchFlags[index] = true;
                chosen++;
            }
            guard++;
        }

        if (controller.PlayerMove != null)
        {
            controller.PlayerMove.SetWalkOnly(true);
            controller.PlayerMove.SetFrozen(true);   // 物理冻结：升空/下降由本状态直接接管高度
            controller.PlayerMove.StopMove();
        }

        // 【升空】记下起手时的高度：整段演出都以它为基准，收尾时精确落回这个高度。
        groundedY = controller.transform.position.y;

        // 【扮演开关】玩家身上的那盏灯只在大招期间亮。
        // 点亮玩家灯：只开 enabled 不够 —— 这盏灯平时的强度/范围是"贴脸补光"级别的，
        // 要按数据把强度与范围顶上去，关大时再原样还原（见 RestorePlayerLight）。
        // 灯本体挂在 Player 下的 "Point Light" 子物体上，那个物体在场景里是**未激活**的：
        // 只把 Light 组件 enabled 置 true，物体不激活照样什么都不亮，必须连物体一起点亮。
        // 亮度/范围/颜色一概不动 —— 那是场景里调好的东西，代码只负责"开"与"关"。
        Light ultimateLight = controller.UltimateLight;
        if (ultimateLight != null)
        {
            lightObjectWasActive = ultimateLight.gameObject.activeSelf;
            ultimateLight.gameObject.SetActive(true);
            ultimateLight.enabled = true;
            lightApplied = true;
        }

        Animator anim = controller.GetAnimator;
        if (anim != null && !string.IsNullOrEmpty(skill.AnimatorStateName))
        {
            anim.CrossFadeInFixedTime(skill.AnimatorStateName, AnimFadeTime);
        }

        // 【机位基准】机位是相对玩家的，先记下起手这一帧的玩家位置与朝向，
        // 之后两个机位都用它换算 —— 演出中途玩家被推动也不会把机位带跑。
        cameraBasePosition = controller.transform.position;
        cameraBaseRotation = controller.transform.rotation;

        // 前摇机位：**跟着玩家走**（人物升空时机位跟着上升），角度仍由数据决定。
        if (skill.UseCameraShots) LockChargeCamera();

        SceneDim dim = controller.SceneDim;
        if (dim != null && skill.DimWeight > 0f) dim.SetTarget(skill.DimWeight, skill.DimFadeTime);
    }

    /// <summary>每帧按时间轴推进：切机位 → 撒刀 → 转向 → 发射 → 收尾。</summary>
    public override void Tick()
    {
        if (!playing || skill == null) return;

        float elapsed = Time.time - startTime;

        // 悬空期间持续朝向当前目标，目标移动后玩家也会实时修正水平朝向。
        if (!fadeStarted)
        {
            Transform liveAim = FindTarget();
            if (liveAim != null) FaceTowards(liveAim.position);
        }

        // ⓠ 升空/下降：每帧摆一次玩家的高度（水平位置全程不动）。
        UpdateRiseFall(elapsed);

        // ① 前摇结束的那一帧：相机硬切到大招机位。
        if (!cameraSwitched && elapsed >= skill.ChargeTime)
        {
            cameraSwitched = true;
            if (skill.UseCameraShots)
            {
                LockUltimateCamera();
            }
        }

        // ② 撒刀：前摇一结束，所有刀在同一帧出现，然后一起从地下升上来（升的动作由每把刀自己播）。
        float spawnEnd = skill.ChargeTime + skill.SpawnTime;
        if (spawnedCount < skill.BladeCount && elapsed >= skill.ChargeTime)
        {
            while (spawnedCount < skill.BladeCount)
            {
                SpawnBlade(spawnedCount);
                spawnedCount++;
            }
        }

        // ③ 悬停结束：所有刀一起转向目标（目标在场上没有时为 null，那就原地悬停）。
        //    额外条件 riseDone：需求是"玩家升到最高点之后，剑才开始转向" ——
        //    哪怕悬停时间早就到了，人没到顶就继续等。
        float turnStart = spawnEnd + skill.HoverTime;
        if (!turnStarted && riseDone && elapsed >= turnStart)
        {
            turnStarted = true;
            Transform aim = FindTarget();
            ShuffleLaunchQueue();
            for (int i = 0; i < blades.Count; i++) blades[i].BeginTurn(aim);
        }

        // ③.5 持续瞄准：转向之后、还没射出去的刀每帧跟着目标重新对准
        //     （需求："剑只要还没有射出去就可以随时改变方向"）。
        //     已经出膛的刀在 AimAt 里会被忽略，不会在空中拐弯。
        if (turnStarted && !fadeStarted)
        {
            Transform aimNow = FindTarget();
            if (aimNow != null)
            {
                Vector3 aimPoint = aimNow.position + Vector3.up * 1f;
                for (int i = 0; i < blades.Count; i++) blades[i].AimAt(aimPoint);
            }
        }

        // ④ 依次发射：按间隔一把一把放出去。
        if (turnStarted)
        {
            float launchStart = turnStart + skill.TurnTime;
            if (nextLaunchAt <= 0f) nextLaunchAt = launchStart;

            while (launchedCount < launchQueue.Count && elapsed >= nextLaunchAt)
            {
                launchQueue[launchedCount].Launch();
                launchedCount++;
                nextLaunchAt += skill.LaunchInterval;
            }

        }

        // ⑤ 收尾：等最后一把被选中的刀落地/命中消失的那一刻，天上剩下的刀跟它一起消失。
        //    不再额外悬停等待 —— FadeDelay 这个字段已经不参与流程（保留只为兼容旧资产）。
        float launchEnd = turnStart + skill.TurnTime + Mathf.Max(0, launchQueue.Count - 1) * skill.LaunchInterval;
        if (hardStopAt <= 0f) hardStopAt = launchEnd + HardStopGrace;

        if (!fadeStarted && (AllSelectedFinished() || elapsed >= hardStopAt))
        {
            fadeStarted = true;
            fadeStartAt = elapsed;
            fallStartAt = 0f;               // 0 = 还没开始下降：等所有刀都结束了才落

            // 收场一开始就放开操作：这些刀已经不再造成伤害，没理由继续锁着人。
            UnlockControl();

            SceneDim dim = controller.SceneDim;
            if (dim != null) dim.SetTarget(0f, skill.DimFadeTime);

            // 没被抽中的刀：转成刀尖朝下、垂直刺向地面，落地后和选中刀一样走完落地流程。
            // 按下标错峰出发：全部同帧落地会在一帧里砸出 N 个爆炸 + N 条伤害数字，那是掉帧的主因。
            for (int i = 0; i < blades.Count; i++)
            {
                if (blades[i].IsDone) continue;
                blades[i].BeginDive(i * skill.DiveStagger);
            }
        }

        // ⑥ 所有刀都结束（选中刀落地、没选中的刀垂直下刺也都落完）之后，角色才开始下降；
        //    下降结束后收状态。
        if (fadeStarted)
        {
            if (fallStartAt <= 0f && AllBladesLanded()) fallStartAt = elapsed;

            if (fallStartAt > 0f && elapsed >= fallStartAt + skill.FallTime + 0.05f)
            {
                Cleanup();
            }
        }

        RecycleFinished();
    }

    /// <summary>每帧摆玩家的高度：前摇内匀速平滑升到最高点，收尾时按同一套缓动落回地面。
    /// <para>为什么直接改 transform.position 而不是 CharacterController.Move：物理已经被
    /// <see cref="PlayerMove.SetFrozen"/> 冻结，这一帧没人跟它抢位移；Move 会再做一次碰撞解算，
    /// 半空里反而可能被地面/斜坡的接触面顶得抖动。</para>
    /// <para>只改 Y：玩家在大招期间不该被推着平移，水平位置保持起手那一刻的坐标。</para></summary>
    /// <param name="elapsed">从按下 Q 算起的时间（秒）。</param>
    private void UpdateRiseFall(float elapsed)
    {
        float offset;

        if (!fadeStarted)
        {
            // 上升：0 → RiseHeight，SmoothStep 让起步和到顶都不突兀。
            float k = skill.RiseTime > 0f ? Mathf.Clamp01(elapsed / skill.RiseTime) : 1f;
            if (k >= 1f) riseDone = true;
            offset = Mathf.SmoothStep(0f, 1f, k) * skill.RiseHeight;
        }
        else if (fallStartAt <= 0f)
        {
            // 已经收尾、但还有刀没落完：停在最高点等着。
            // 这一支是必须的 —— 否则 fallStartAt 还是 0，下面那支会当成"已经下降 FallTime 了"，
            // 人会先掉下去，等所有刀落完 fallStartAt 被赋值时又瞬间弹回天上，看着像瞬移。
            offset = skill.RiseHeight;
        }
        else
        {
            // 下降：RiseHeight → 0，与剩余刀的淡出共用 FallTime。
            float k = skill.FallTime > 0f ? Mathf.Clamp01((elapsed - fallStartAt) / skill.FallTime) : 1f;
            offset = (1f - Mathf.SmoothStep(0f, 1f, k)) * skill.RiseHeight;
            if (k >= 1f) offset = 0f;   // 落地后精确归零，避免缓动余差让人悬空 1 毫米
        }

        Vector3 position = controller.transform.position;
        position.y = groundedY + offset;
        controller.transform.position = position;
    }

    /// <summary>全部被选中的刀是否都已经**落地**（不要求已经淡完）。
    /// <para>判据：① 该发的都发完了（<c>launchedCount</c> 追平队列）；② 列表里没有任何
    /// "被选中且还在空中"的刀。用"落地"而不是"淡完"当判据：淡完还要经过落地停顿 + 缩小消失，
    /// 那一段天上什么都没发生，白白干等一两秒。</para></summary>
    private bool AllSelectedFinished()
    {
        // 还没开始转向 = 发射队列还没建出来，此时 launchQueue.Count 是 0，
        // 不加这个守卫会在起手第一帧就误判"全都飞完了"，导致大招刚开就结束。
        if (!turnStarted) return false;

        if (launchedCount < launchQueue.Count) return false;
        if (launchQueue.Count == 0) return true;

        for (int i = 0; i < blades.Count; i++)
        {
            UltimateBlade blade = blades[i];
            if (blade != null && blade.Selected && !blade.HasLanded) return false;
        }

        return true;
    }

    /// <summary>放开操作：解锁移动 + 把相机还给玩家。收场开始就调用，不必等到刀全部消失。</summary>
    private void UnlockControl()
    {
        if (controller.PlayerMove != null)
        {
            controller.PlayerMove.SetWalkOnly(false);
            controller.PlayerMove.StopMove();
        }

        CameraDirector camera = CameraDirector.Instance;
        if (camera != null) camera.Release();
    }

    /// <summary>离开大招状态：兜底清理（正常演完时 <see cref="Cleanup"/> 已经跑过一次，这里是幂等的）。</summary>
    public override void Exit()
    {
        Cleanup();
    }

    /// <summary>大招机位：**固定**机位，基准取"切过去的这一帧"玩家的位置与朝向。
    /// <para>为什么基准不是起手那一刻：前摇期间人物已经升空了，用地面位置当基准的话
    /// 机位会偏低、把人物顶出画面。切机位发生在升空结束之后，用它当下站的位置算才框得住人。</para>
    /// <para>切过去之后它就是死机位：人物再动、被推，相机都不跟着 —— 需求是"前摇一结束马上跳到大招机位"。</para></summary>
    private void LockUltimateCamera()
    {
        CameraDirector camera = CameraDirector.Instance;
        if (camera == null || skill == null) return;

        Vector3 worldPosition = controller.transform.position + controller.transform.rotation * skill.UltimateShotOffset;
        Quaternion worldRotation = controller.transform.rotation * Quaternion.Euler(skill.UltimateShotEuler);
        camera.LockTo(worldPosition, worldRotation);
    }


    /// <summary>前摇机位：**跟着玩家走**的相对机位。
    /// <para>为什么不等同于 <see cref="LockCamera"/>：前摇期间人物会原地升空，
    /// 机位如果钉死在起手那一帧，人物会从画面里升出去。这里交给
    /// <see cref="CameraDirector.LockToFollow"/> 每帧按玩家当前位置重算，
    /// 但偏移与角度仍然完全由数据（前摇机位的 offset/euler）决定。</para></summary>
    private void LockChargeCamera()
    {
        CameraDirector camera = CameraDirector.Instance;
        if (camera == null || skill == null) return;

        camera.LockToFollow(controller.transform, skill.ChargeShotOffset, Quaternion.Euler(skill.ChargeShotEuler));
    }

    /// <summary>生成第 index 把刀：在"以玩家为圆心、世界 Y 轴为法线的圆"内随机取点。
    /// <para>半径用 <c>sqrt(Random.value)</c> 而不是 <c>Random.value</c>：直接均匀取半径会让刀扎堆在圆心，
    /// 平方根才让落点在圆面上均匀分布。</para></summary>
    /// <param name="index">刀序号。</param>
    private void SpawnBlade(int index)
    {
        if (skill.BladePrefab == null) return;

        float angle = index / (float)skill.BladeCount * Mathf.PI * 2f;
        angle += Random.Range(-0.12f, 0.12f);          // 加一点角度抖动，避免像刻度盘
        float radius = Mathf.Sqrt(Random.value) * skill.RingRadius;

        Vector3 center = controller.transform.position;
        Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
        float height = Random.Range(skill.HeightMin, skill.HeightMax);
        Vector3 position = center + offset + Vector3.up * height;

        UltimateBlade blade = pool.Count > 0 ? pool.Pop() : CreateBlade(skill);
        if (blade == null) return;
        blade.gameObject.SetActive(true);
        blade.Initialize(skill, controller.gameObject, position, launchFlags[index], claimImpact);

        blades.Add(blade);
        if (launchFlags[index]) launchQueue.Add(blade);
    }

    /// <summary>爆炸的"放行"判定：一片范围在**一个时间窗口内**最多允许
    /// <see cref="UltimateDefinition.ImpactMaxInWindow"/> 次爆炸（0 = 不限次数）。
    /// <para>规则（三个数都在资产里配）：</para>
    /// <para>① <see cref="UltimateDefinition.ImpactFxClusterRadius"/> 半径内的落点算"同一簇"，共用一份额度；</para>
    /// <para>② 每一簇从**第一次爆炸**开始计时，<see cref="UltimateDefinition.ImpactWindow"/> 秒为一个窗口；</para>
    /// <para>③ 窗口内最多炸 <see cref="UltimateDefinition.ImpactMaxInWindow"/> 次，超了就跳过；
    /// 窗口一过额度重置（窗口填 0 = 永不重置，整场只有一份额度）。</para>
    /// <para>为什么由编排器裁决、而不是让每把刀自己记：爆炸是整场演出的视觉预算，
    /// 只有同时看得见所有刀的编排器才知道"这片地在最近这段时间里已经炸过几次"。</para></summary>
    /// <param name="point">刀的落点（世界坐标）。</param>
    /// <returns>true = 可以播爆炸；false = 附近额度用完，这次跳过。</returns>
    private bool ClaimImpact(Vector3 point)
    {
        if (skill == null) return false;

        float radius = skill.ImpactFxClusterRadius;
        int max = skill.ImpactMaxInWindow;
        float window = skill.ImpactWindow;
        float now = Time.time;

        // 半径 0 视为"不聚簇"：每个落点都算新的一簇。
        if (radius > 0f)
        {
            float sqrRadius = radius * radius;
            for (int i = 0; i < impactPoints.Count; i++)
            {
                if ((impactPoints[i] - point).sqrMagnitude > sqrRadius) continue;

                // 窗口过期：这一簇的次数与计时起点一起重置，重新给额度。
                if (window > 0f && now - impactWindowStarts[i] > window)
                {
                    impactPoints[i] = point;
                    impactCounts[i] = 1;
                    impactWindowStarts[i] = now;
                    return true;
                }

                if (max > 0 && impactCounts[i] >= max) return false;   // 这一簇当前窗口的额度用完了

                impactCounts[i]++;
                return true;
            }
        }

        impactPoints.Add(point);
        impactCounts.Add(1);
        impactWindowStarts.Add(now);
        return true;
    }

    /// <summary>把玩家的水平朝向瞬间拧到某个点（开大瞬间用）。</summary>
    /// <param name="worldPoint">要朝向的世界坐标。</param>
    private void FaceTowards(Vector3 worldPoint)
    {
        Vector3 dir = worldPoint - controller.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;      // 目标就在脚下，保持原朝向

        controller.transform.rotation = Quaternion.LookRotation(dir.normalized);
    }

    /// <summary>把"要飞的那几把"顺序打乱，避免总是按生成顺序飞出去（那样看起来像从一侧扫到另一侧）。</summary>
    private void ShuffleLaunchQueue()
    {
        for (int i = launchQueue.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            UltimateBlade temp = launchQueue[i];
            launchQueue[i] = launchQueue[j];
            launchQueue[j] = temp;
        }
    }

    /// <summary>在玩家周围找最近的活着的敌人，作为"集体转向"的目标。找不到就返回 null。</summary>
    private Transform FindTarget()
    {
        if (skill.TargetMask.value == 0) return null;

        int count = Physics.OverlapSphereNonAlloc(controller.transform.position, skill.TargetSearchRadius, buffer, skill.TargetMask, QueryTriggerInteraction.Ignore);

        Health best = null;
        float bestSqr = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Health hp = buffer[i].GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            float sqr = (hp.transform.position - controller.transform.position).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = hp;
            }
        }

        return best != null ? best.transform : null;
    }

    /// <summary>把已经演完的刀收回池子（每帧扫一遍，数量级只有几十，开销可以忽略）。</summary>
    private void RecycleFinished()
    {
        for (int i = blades.Count - 1; i >= 0; i--)
        {
            UltimateBlade blade = blades[i];
            if (blade == null || !blade.IsDone) continue;

            blade.gameObject.SetActive(false);
            pool.Push(blade);
            blades.RemoveAt(i);
        }
    }

    /// <summary>统一的收尾：还刀、解无敌、放开移动、还相机、恢复亮度。可以重复调用。</summary>
    private void Cleanup()
    {
        if (!playing && skill == null) return;
        playing = false;
        skill = null;
        turnStarted = false;
        fadeStarted = false;
        fadeStartAt = 0f;
        hardStopAt = 0f;

        for (int i = 0; i < blades.Count; i++)
        {
            if (blades[i] == null) continue;
            blades[i].gameObject.SetActive(false);
            pool.Push(blades[i]);
        }

        blades.Clear();
        launchQueue.Clear();
        launchFlags.Clear();

        if (controller.Health != null) controller.Health.Defense.EndPlayerCast();

        if (controller.PlayerMove != null)
        {
            controller.PlayerMove.SetWalkOnly(false);
            controller.PlayerMove.SetFrozen(false);
            controller.PlayerMove.StopMove();
        }

        // 落回起手高度 + 关灯：正常演完时 UpdateRiseFall 已经归零，这里是兜底（中途被硬收场时也一样落地）。
        Vector3 landed = controller.transform.position;
        landed.y = groundedY;
        controller.transform.position = landed;

        RestorePlayerLight();

        CameraDirector camera = CameraDirector.Instance;
        if (camera != null) camera.Release();

        SceneDim dim = controller.SceneDim;
        if (dim != null) dim.SetTarget(0f, 0.3f);
    }

    /// <summary>刀的父物体（懒创建）。挂在场景根节点而不是玩家下面 ——
    /// 大招期间玩家会升空/下降，挂在玩家下面的话所有刀会被一起带着平移，
    /// 已经落地或正在飞的刀（用相对位移推进的那些）就会跟着抖动。</summary>
    private Transform Container
    {
        get
        {
            if (container == null)
            {
                GameObject go = new GameObject("UltimateBlades");
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                container = go.transform;
            }
            return container;
        }
    }
}
