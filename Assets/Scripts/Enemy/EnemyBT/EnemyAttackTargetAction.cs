using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;

/// <summary>交战节点负责接近、出招、等待持续施法和攻击后的间歇。</summary>
[System.Serializable]
[NodeDescription(name: "Enemy Attack Target", category: "Enemy", story: "[Agent] 交战目标", id: "a3c1f7d84e2b49c6b5d0e8f1a2c3d4e5")]
public class EnemyAttackTargetAction : Action
{

    /// <summary>Agent 上的敌人控制器缓存，OnStart 时取一次。</summary>
    private EnemyController controller;

    /// <summary>攻击表 + CD/真空期计时，挂在 Enemy 身上的 EnemyAttackLoadout 组件。</summary>
    private EnemyAttackLoadout loadout;

    /// <summary>攻击状态，负责播连招。由 EnemyController 在 Awake 里建好。</summary>
    private EnemyAttackState attackState;

    /// <summary>本次选中/正在演的那一招的下标；-1 = 还没选。</summary>
    private int selectedIndex = -1;

    /// <summary>选中这一招的时刻。超时判定从这一刻开始算，包含中间所有伪瞬移。</summary>
    private float pickTime;

    /// <summary>本轮开始时已经出手过几次，用来算「这一轮演完没」。</summary>
    private int startCasts;

    /// <summary>本轮要演几段（= 这次攻击的动作表长度）。</summary>
    private int roundLength;

    /// <summary>是否正在演攻击动作。</summary>
    private bool attacking;

    /// <summary>是否已经正常收尾。只有它为 true 时，OnEnd 才不会去清理 CD。</summary>
    private bool finished;

    /// <summary>是否正在真空期待机（含开战那一段）。</summary>
    private bool waitingVacuum;

    /// <summary>当前这一次伪瞬移的落点。跳跃过程中一直朝它走。</summary>
    private Vector3 blinkTarget;

    /// <summary>是否正在跳（还没到落点）。</summary>
    private bool blinking;

    /// <summary>下次最早什么时候可以开始下一跳。</summary>
    private float nextBlinkAt;

    /// <summary>这一步短于 Blink Min 时改用「走过去」。为 true 期间每帧继续走，不会被两跳之间的间隔打断。</summary>
    private bool walking;

    /// <summary>「正常移动」窗口的结束时刻。瞬移落地后 / 决定走路时设为 now + WalkWindow。</summary>
    private float walkUntil;

    /// <summary>这一轮「贴近」已经跳了几次。每次 OnStart 归零，用来兜住异常情况。</summary>
    private int blinkCount;

    /// <summary>这一轮贴近的进场轴线（从敌人指向目标，已含 ±BlinkAngle 的偏角）。选中这一招时定一次，整轮都用它：每次跳都朝「目标位置 − 轴线 × 落点半径」走，所以每次都是同一条线上的大跳，不会出现"换个角度再挪一小步"。</summary>
    private Vector3 engageDir = Vector3.forward;

    /// <summary>开始出招：取 Agent 上的 EnemyController 与攻击状态并缓存招式表。</summary>
    protected override Status OnStart()
    {
        if (Agent.Value == null) { LogFailure("没有 Agent。"); return Status.Failure; }
        controller ??= Agent.Value.GetComponent<EnemyController>();
        if (controller == null) { LogFailure("Agent 上没有 EnemyController。"); return Status.Failure; }

        attackState = controller.EnemyAttackState;
        if (attackState == null) { LogFailure("没有 EnemyAttackState。"); return Status.Failure; }

        loadout = controller.AttackLoadout;
        if (loadout == null) { LogFailure("没有 EnemyAttackLoadout。"); return Status.Failure; }

        Transform t = controller.Target;
        if (t == null) return Status.Failure;

        if (!controller.IsWithinAttackRange(t)) return Status.Failure;

        ResetAttemptState();

        if (controller.IsChannelingPulse || loadout.IsRecovering) return Status.Running;
        if (loadout.IsInVacuum)
        {
            BeginVacuumWait();
            return Status.Running;
        }

        if (!loadout.EngagedOnce)
        {
            loadout.MarkEngaged();
            loadout.EnterEngageVacuum();
            BeginVacuumWait();
            return Status.Running;
        }

        return Status.Running;
    }

    /// <summary>每帧按距离和冷却挑一招推进攻击；目标丢失或条件不满足时中止当前招式。</summary>
    protected override Status OnUpdate()
    {
        if (EnemyController.AreEnemiesFrozen || CombatFreeze.IsFrozen) return Status.Running;
        Transform t = controller.Target;

        if (controller.IsChannelingPulse || loadout.IsRecovering) return Status.Running;
        if (finished) return Status.Success;

        if (controller.IsStunned || controller.IsDefending)
        {
            AbortCurrent();
            // 受击打断必须丢弃当前招式，否则僵直结束后会沿用旧的 selectedIndex，
            // 重新从同一招开始，表现成敌人只会重复释放扇形技能。
            loadout.GiveUp();
            selectedIndex = -1;
            controller.StopMove();
            return Status.Running;
        }

        if (t == null)
        {
            AbortCurrent();
            loadout.ClearActive();
            loadout.ResetEngage();
            return Status.Failure;
        }

        if (waitingVacuum)
        {
            controller.StopMove();
            if (loadout.IsInVacuum) return Status.Running;

            waitingVacuum = false;
            controller.ReleaseAnim();
            return Status.Running;
        }

        if (attacking)
        {
            bool hasFired = attackState.CastCount > startCasts;
            if (hasFired && !loadout.IsInDamageRange(selectedIndex, controller.transform.position, t))
            {
                int seg = attackState.CurrentSegment;
                bool lockedOn = controller.GetOrbMode(seg) == OrbMode.Drop;
                if (!lockedOn)
                {
                    FinishAsSuccess();
                    return Status.Running;
                }
            }

            attackState.Tick();

            if (attackState.CastCount - startCasts >= roundLength)
            {
                FinishAsSuccess();
                return Status.Running;
            }

            return Status.Running;
        }

        if (selectedIndex < 0)
        {
            selectedIndex = loadout.PickUltimateReadyIndex();
            if (selectedIndex < 0)
                selectedIndex = loadout.PickRandomIndex(controller.transform.position, t);
            if (selectedIndex < 0) selectedIndex = loadout.PickRandomReadyIndex();

            if (selectedIndex < 0)
            {
                controller.StopMove();
                controller.PlayAnimHold("Idle", 0.2f);
                return Status.Running;
            }

            loadout.Begin(selectedIndex);
            pickTime = Time.time;
            blinking = false;
            walking = false;
            nextBlinkAt = 0f;

            Vector3 pickOffset = t.position - controller.transform.position;
            pickOffset.y = 0f;
            engageDir = pickOffset.sqrMagnitude > 0.0001f ? pickOffset.normalized : controller.transform.forward;
            float approachYaw = Random.Range(-loadout.BlinkAngle, loadout.BlinkAngle);
            engageDir = Quaternion.Euler(0f, approachYaw, 0f) * engageDir;
        }

        controller.ReleaseAnim();

        float startRange = Mathf.Min(CastRangeOf(selectedIndex), DamageRangeOf(selectedIndex));
        if (FlatDistance(controller.transform.position, t.position) <= startRange)
        {
            StartAttack();
            return Status.Running;
        }

        if (Time.time - pickTime > loadout.EngageTimeout)
        {
            loadout.GiveUp();
            AbortCurrent();
            return Status.Failure;
        }

        if (walking)
        {
            if (Time.time < walkUntil)
            {
                controller.ReleaseAnim();
                controller.TickMoveTowards(t.position);

                return Status.Running;
            }

            if (loadout.BlinkMaxCount == 0 || blinkCount < loadout.BlinkMaxCount)
            {
                walking = false;        // 窗口结束、还能跳：立刻再跳一次
                nextBlinkAt = 0f;
            }
            else
            {
                controller.ReleaseAnim();
                controller.TickMoveTowards(t.position);
                return Status.Running;
            }
        }

        BlinkStep(t);
        return Status.Running;
    }

    /// <summary>被上层打断（目标没了、树被 End）时收尾。注意这里不给 CD、也不进真空期：这一轮没演完，算没发生过。</summary>
    protected override void OnEnd()
    {
        if (finished) return;
        AbortCurrent();
        loadout?.ClearActive();
    }

    /// <summary>清掉上一次尝试留下的临时状态（每次 OnStart 都要重置）。</summary>
    private void ResetAttemptState()
    {
        selectedIndex = -1;
        attacking = false;
        finished = false;
        waitingVacuum = false;
        blinking = false;
        nextBlinkAt = 0f;
        pickTime = 0f;
        startCasts = 0;
        roundLength = 1;
        blinkCount = 0;
        walking = false;
        engageDir = Vector3.forward;
    }

    /// <summary>进入真空期待机：站定 + 按住 Idle，让走停判断别插手。</summary>
    private void BeginVacuumWait()
    {
        waitingVacuum = true;

        controller.StopMove();
        controller.PlayAnimHold("Idle", 0.15f);
    }

    /// <summary>开始释放：进攻击状态、记下起始出手次数、记下这一轮要演几段。</summary>
    private void StartAttack()
    {
        controller.StopMove();
        controller.ReleaseAnim();     // 攻击动作由 runner 自己切，别让 Idle 锁挡着

        attackState.Enter();
        startCasts = attackState.CastCount;

        string[] clips = controller.ComboClips;   // 此刻拿到的是「这一招」自己的动作表
        roundLength = (clips != null && clips.Length > 0) ? clips.Length : 1;

        attacking = true;
        blinking = false;
    }

    /// <summary>本轮出手完成，保持节点运行直到持续施法和间歇均结束。</summary>
    private void FinishAsSuccess()
    {
        finished = true;
        AbortCurrent();
        loadout.FinishSuccess();
    }

    /// <summary>退出攻击状态（Exit 会关武器、结束连招计时）。</summary>
    private void AbortCurrent()
    {
        if (attacking && attackState != null && attackState.IsAttacking) attackState.Exit();
        attacking = false;
        blinking = false;
        controller.StopMove();
    }

    /// <summary>一次伪瞬移的推进：先算落点，再高速移过去，到了就停下来等下次间隔。</summary>
    private void BlinkStep(Transform t)
    {
        Vector3 pos = controller.transform.position;

        if (blinking)
        {
            Vector3 toTarget = blinkTarget - pos;
            toTarget.y = 0f;

            float remaining = toTarget.magnitude;

            if (remaining <= 0.05f)
            {
                blinking = false;
                controller.StopMove();

                walking = true;
                walkUntil = Time.time + loadout.WalkWindow;
                nextBlinkAt = Time.time + loadout.BlinkInterval;

                if (loadout.LogBlink)
                    Debug.Log($"[t={Time.time:F2}] [blink] 落点到达 {pos} —— 距目标 {FlatDistance(pos, t.position):F2}m", controller);
                return;
            }

            float cappedSpeed = Mathf.Min(loadout.BlinkSpeed, remaining / Mathf.Max(Time.deltaTime, 0.0001f));
            controller.ReleaseAnim();       // [BT] 位移中要播 Move，别被 Idle 锁按住
            controller.TickMoveTowards(blinkTarget, cappedSpeed);
            return;
        }

        controller.StopMove();
        if (Time.time < nextBlinkAt) return;

        Vector3 flat = t.position - pos;
        flat.y = 0f;
        float currentDistance = flat.magnitude;
        if (currentDistance <= 0.01f) return;

        EnemyAttackDefinition def = loadout.ActiveAttack;
        float castRange = def != null ? def.castRange : 1f;
        float landingRadius = Mathf.Clamp(castRange * 0.6f, 0.5f, Mathf.Max(0.5f, currentDistance - 0.5f));

        Vector3 want = t.position - engageDir * landingRadius;

        Vector3 hop = want - pos;
        hop.y = 0f;
        if (hop.magnitude > loadout.BlinkMaxDistance)
        {
            float leftover = hop.magnitude - loadout.BlinkMaxDistance;
            bool mergeable = leftover < loadout.BlinkMinDistance && loadout.BlinkMinDistance > 0f;
            if (!mergeable)
                want = pos + hop.normalized * loadout.BlinkMaxDistance;
        }

        float finalHopLength = (want - pos).magnitude;
        if (finalHopLength < Mathf.Max(0.1f, loadout.BlinkMinDistance))
        {
            walking = true;
            walkUntil = Time.time + loadout.WalkWindow;
            nextBlinkAt = Time.time + loadout.BlinkInterval;
            controller.ReleaseAnim();       // 放开动画锁，走路才有 Move
            controller.TickMoveTowards(want);
            return;
        }

        if (NavMesh.SamplePosition(want, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
            blinkTarget = hit.position;
        else
            blinkTarget = want;

        blinking = true;
        blinkCount++;

        controller.ReleaseAnim();           // [BT] 起跳前放开 Idle 锁，让它能播 Move
        controller.TickMoveTowards(blinkTarget, loadout.BlinkSpeed);
    }

    /// <summary>第招的可释放范围（米）。取不到定义时给个保守值，免得除零/判空散落各处。第招的「可造成伤害范围」（米）。</summary>
    private float DamageRangeOf(int index)
    {
        EnemyAttackDefinition def = loadout.Get(index);
        return def != null ? def.damageRange : 0f;
    }

    /// <summary>取第 index 招的施法距离，越界或没配时回退为 1 米。index 招式下标。</summary>
    private float CastRangeOf(int index)
    {
        EnemyAttackDefinition def = loadout.Get(index);
        return def != null ? def.castRange : 1f;
    }

    /// <summary>两个点的水平距离（忽略 y）。</summary>
    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }


    /// <summary>行为树的 Agent，图里拖 Self 进来。</summary>
    [Tooltip("执行当前行为树节点的敌人物体。绑定黑板中的 Self，物体上需要 EnemyController。")]
    [SerializeReference] public BlackboardVariable<GameObject> Agent;
}
