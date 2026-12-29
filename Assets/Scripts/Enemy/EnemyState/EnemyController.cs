using System.Collections.Generic;
using UnityEngine;

/// <summary>敌人控制器：执行层。感知索敌、移动与朝向、动画、施法都在这儿；"该不该干什么"由行为树（Assets/Behavior/EnemyBT）决定。行为树节点只调本类的公开方法，自己不碰 transform 和 Animator。</summary>
public partial class EnemyController : MonoBehaviour, IMagicComboHost
{
    private static float freezeEnemiesUntilUnscaled;
    public static void FreezeAllForSeconds(float seconds) => freezeEnemiesUntilUnscaled = Mathf.Max(freezeEnemiesUntilUnscaled, Time.unscaledTime + Mathf.Max(0f, seconds));
    public static bool AreEnemiesFrozen => Time.unscaledTime < freezeEnemiesUntilUnscaled;
    [Header("敌人防御（百分比与相对权重）")]
    [Tooltip("总防御概率（0～100%）。对可弹反的玩家技能，起手时抽一次，闪避或不防御的结果留到首次命中。后续伤害段只抽两种闪避。")]
    [Range(0f, 100f)] [SerializeField] private float defenseChance = 80f;
    [Tooltip("普通闪避在可用防御中的相对权重。设为 0 禁用普通闪避，权重总和无需等于 100。")]
    [Min(0f)] [SerializeField] private float dodgeWeight = 50f;
    [Tooltip("完美闪避在可用防御中的相对权重。设为 0 禁用完美闪避，权重总和无需等于 100。")]
    [Min(0f)] [SerializeField] private float perfectDodgeWeight = 25f;
    [Tooltip("弹反相对权重。面对可弹反的 E、R，抽中后立即以普攻射程和伤害发动瞬发反击。设为 0 禁用。")]
    [Min(0f)] [SerializeField] private float parryWeight = 25f;
    [Tooltip("普通闪避向左或向右横移的目标距离（米）。遇到障碍物时实际位移可能更短。")]
    [Min(0f)] [SerializeField] private float dodgeDistance = 2f;
    [Tooltip("完美闪避向左或向右翻滚的目标距离（米）。碰撞可能缩短实际位移。")]
    [Min(0f)] [SerializeField] private float perfectDodgeDistance = 3f;
    [Tooltip("勾选后，每次成功触发敌人防御时在 Console 输出防御类型和攻击来源。")]
    [SerializeField] private bool logDefense;
    [Tooltip("敌人未选择闪避、完美闪避或弹反时，额外进入 Hit 的概率。")]
    [Range(0f,1f)] [SerializeField] private float hitChance = 0.2f;
    [InspectorName("防御概率衰减倍率 / Defense Decay Multiplier")]
    [Tooltip("成功触发闪避、完美闪避或弹反后，下一次防御总概率乘此倍率。0.8 表示降低 20%。2 秒内再次成功防御会继续相乘。")]
    [Range(0f,1f)] [SerializeField] private float defenseDecayMultiplier = 0.8f;
    [InspectorName("防御概率衰减持续时间 / Defense Decay Duration")]
    [Tooltip("防御概率衰减持续时间，单位为秒。普通命中不会重置，只有再次成功防御才会刷新计时。")][Min(0f)] [SerializeField] private float defenseDecayDuration = 2f;
    private float defenseBudgetMultiplier = 1f;
    private float defenseDecayUntil;
    internal float HitChance => hitChance;

    private Health selfHealth;
    private EnemyAttackTelegraph telegraph;
    #region 配置项：引用

        /// <summary>每一段用的弹道类型，与 comboClips 一一对应。 Inspector 里每项是个下拉框： Straight = 从法杖口直线飞出去，撞到东西就炸； Drop = 在目标头顶跟随一段时间，然后垂直砸下。数组比动作表短时按 segment % Length 循环取 —— 所以只填一项就等于"每一段都用同一种"，不用跟着动作数量改长度。</summary>
        /// <summary>每一段用的弹道类型，与 comboClips 一一对应。 Inspector 里每项是个下拉框： Straight = 从法杖口直线飞出去，撞到东西就炸； Drop = 在目标头顶跟随一段时间，然后垂直砸下。数组比动作表短时按 segment % Length 循环取 —— 所以只填一项就等于"每一段都用同一种"，不用跟着动作数量改长度。</summary>
    [Header("普通攻击每段弹道")]
    [Tooltip("每一段用的弹道类型，与 comboClips 一一对应。 Inspector 里每项是个下拉框： Straight = 从法杖口直线飞出去，撞到东西就炸； Drop = 在目标头顶跟随一段时间，然后垂直砸下。数组比动作表短时按 segment % Length 循环取 —— 所以只填一项就等于＂每一段都用同一种＂，不用跟着动作数量改长度。")]
    [SerializeField] private OrbMode[] attackModes =
        { OrbMode.Straight, OrbMode.Straight, OrbMode.Drop, OrbMode.Drop };

    [Tooltip("技能前摇提示圈的半径（米），最小 0.1 米。只改变提示圈大小，伤害范围在招式资产中设置。")]
    [Min(0.1f)] [SerializeField] private float telegraphRadius = 1.35f;
    [Tooltip("提示圈中心从敌人原点沿水平方向朝目标偏移的距离（米）。正值向前，负值向后。")]
    [SerializeField] private float telegraphForwardOffset = 1.2f;

    #endregion

    #region 行为树接入

    /// <summary>[BT] 总真空时间，攻击装载按它算实际时长。</summary>
    public float TotalVacuum => totalVacuum;

    /// <summary>[BT] 动画组件。行为树节点要直接查「某个待机状态存不存在」（Animator.HasState），所以这里再暴露一个公开属性；接口上的 IMagicComboHost.Animator 仍按原样保留。</summary>
    public Animator Animator => animator;

    /// <summary>[BT] 上一次「彻底丢失目标」的时刻。初始值是很久以前，表示"从来没打过"。巡逻节点用它判断「是不是刚打完」：刚打完要先原地驻留一会儿再回巡逻点，否则敌人会一边转身边走，看起来像被打了就逃。</summary>
    public float LostTargetTime { get; private set; } = -9999f;

    /// <summary>[BT] 是不是在 window 秒内刚脱战。（参数 window：时间窗（秒）。）</summary>
    public bool LostTargetRecently(float window) => Time.time - LostTargetTime <= window;

    /// <summary>[BT] 开战倍率，交战节点进入战斗时问它。</summary>
    public float EngageVacuumMultiplier => engageVacuumMultiplier;

    /// <summary>[BT] 第 segment 段动作会用哪种弹道，行为树靠它判断 「这一段是不是锁定型」。 Drop = 先追着目标锁定再砸下，锁定后即使目标跑出可释放范围也必须演完这一段； Straight = 直线打出去，出手即失去追踪，目标跑掉也不影响本次攻击的收尾。（参数 segment：动作下标，越界会按数组长度循环取。）</summary>
    public OrbMode GetOrbMode(int segment)
    {
        var active = AttackLoadout != null ? AttackLoadout.ActiveAttack : null;
        if (active == null || active.style == EnemyAttackStyle.Basic) return ResolveMode(segment);
        return active.style == EnemyAttackStyle.Rain ? OrbMode.Drop : OrbMode.Straight;
    }

    /// <summary>水平距离是否已进入攻击范围（忽略 y，防止身高差导致永远够不着）。</summary>
    public bool IsWithinAttackRange(Transform t)
    {
        if (t == null) return false;
        Vector3 a = transform.position; a.y = 0f;
        Vector3 b = t.position; b.y = 0f;
        return (a - b).sqrMagnitude <= attackRange * attackRange;
    }

    #endregion

    #region 运行时状态

    /// <summary>索敌用的碰撞体缓存。由 OverlapSphereNonAlloc 写入，避免每次扫描都分配新数组。长度就是单次扫描能接收的最大碰撞体数量。注意这是"碰撞体数"不是"人数"：玩家身上挂 CharacterController + 受击盒就有 2 个，会占掉 2 个格子。</summary>
    private readonly Collider[] buffers = new Collider[16];

    /// <summary>去重用的集合：同一个人身上的多个碰撞体只算一次。每轮扫描前清空复用。</summary>
    private readonly HashSet<Transform> seenRoots = new HashSet<Transform>();

    /// <summary>CharacterController 缓存：所有位移都经它落地，节点从不直接改 transform。</summary>
    private CharacterController characterController;
    /// <summary>法球对象池，避免每次施法都实例化。</summary>
    private SpellOrbPool orbPool;

    /// <summary>是否已经就"没配法术弹池"报过一次警告。 CastSpell 到点后每帧都会被调，不加这个标志会刷满 Console。</summary>
    private bool warnedNoOrbPool;
    private readonly HashSet<EnemyAttackDefinition> missingEffects = new HashSet<EnemyAttackDefinition>();
    /// <summary>攻击状态实例，行为树节点也会直接调它。</summary>
    private EnemyAttackState attackState;

    /// <summary>攻击装载，没手动拖就自动从身上取。</summary>
    [Tooltip("攻击装载，没手动拖就自动从身上取。")]
    [SerializeField] private EnemyAttackLoadout attackLoadout;
    public EnemyAttackLoadout AttackLoadout =>
        attackLoadout != null ? attackLoadout : (attackLoadout = GetComponent<EnemyAttackLoadout>());

    /// <summary>当前锁定的目标。可能为 null。</summary>
    private Transform target;

    /// <summary>是否有目标。索敌每轮更新一次，行为树读它决定"追还是巡逻"。</summary>
    private bool hasTarget;

    /// <summary>距上次索敌过了多久，用来做限流。</summary>
    private float scanTimer;

    /// <summary>目标连续丢失了多久。超过 lostGrace 才真的清空目标。</summary>
    private float lostTimer;
    /// <summary>本帧的水平位移方向（已乘速度），TickMove 用它推进。</summary>
    private Vector3 moveVector;
    /// <summary>垂直速度，受重力影响，落地时被压住。</summary>
    private float moveY;

    #endregion

    #region 只读属性：供行为树节点借用
    public EnemyAttackState EnemyAttackState => attackState;

    /// <summary>当前目标。追击节点每帧读它算移动方向，可能为 null。</summary>
    public Transform Target => target;

    /// <summary>有没有目标。追击 / 巡逻 / 交战三种节点都读它做分支。</summary>
    public bool HasTarget => hasTarget;

    /// <summary>仇恨表。给需要主动加仇恨的技能（嘲讽）留的入口。</summary>
    public EnemyAggro Aggro => aggro;

    public SpellOrb OrbPrefab => orbPrefab;
    public Transform Muzzle => muzzle;
    public bool IsStunned
    {
        get
        {
            Health hp = selfHealth;
            return hp != null && hp.Defense != null && hp.Defense.IsStunned;
        }
    }

    /// <summary>法术弹池。未配置预制体时为 null。</summary>
    public SpellOrbPool OrbPool => orbPool;

    /// <summary>连招表：每段的动画状态名，顺序即出招顺序。 PlayerAttackState 靠它决定播哪一段。 [BT] 行为树模式下这里会被「攻击装载」接管：正在演某一招时返回那一招自己的动作表，没在演才退回场景上配的 comboClips。所以攻击节点读到的永远是「这一次」的动作。</summary>
    public string[] ComboClips
    {
        get
        {
            EnemyAttackLoadout loadout = AttackLoadout;
            if (loadout != null && loadout.ActiveAttack != null
                && loadout.ActiveAttack.clips != null && loadout.ActiveAttack.clips.Length > 0)
                return loadout.ActiveAttack.clips;

            return comboClips;   // 没走装载时退回原来的数组
        }
    }

    /// <summary>连招表：最早能接下一段的归一化时间。比它早按的点击会进缓冲，等到了这个点再生效。</summary>
    public float ComboNextAt => comboNextAt;

    /// <summary>一轮动作放完后额外等待的时间（秒），见 comboRoundGap。</summary>
    public float ComboRoundGap => comboRoundGap;

    /// <summary>动作开始到法球出手的前摇（秒），见 castWindup。</summary>
    public float CastWindup => castWindup;

    public float GetCastWindup(int segment)
    {
        EnemyAttackDefinition attack = AttackLoadout != null ? AttackLoadout.ActiveAttack : null;
        return attack != null ? Mathf.Max(0f, attack.castWindup) : Mathf.Max(0f, castWindup);
    }

    public void BeginCastWindup(float duration)
    {
        Health hp = selfHealth;
        EnemyAttackDefinition attack = AttackLoadout != null ? AttackLoadout.ActiveAttack : null;
        if (hp != null && hp.Defense != null)
        {
            if (attack == null || attack.canBeParried) hp.Defense.BeginCounterable(duration);
            else hp.Defense.ClearDefense();
        }
        if (telegraph == null) telegraph = gameObject.AddComponent<EnemyAttackTelegraph>();
        telegraph.SetShape(telegraphRadius, telegraphForwardOffset);
        if (attack != null && attack.canBeParried) telegraph.Show(duration, Target);
        else telegraph.Hide();
    }

    public void EndCastWindup()
    {
        Health hp = selfHealth;
        if (hp != null && hp.Defense != null) hp.Defense.ClearDefense();
        if (telegraph != null) telegraph.Hide();
    }

    #endregion

    Animator IMagicComboHost.Animator => animator;

    /// <summary>播某一段连招动画。淡入时长由 runner 传进来，目前两边都用 0.08 秒。包一层而不是让 runner 直接调 CrossFadeInFixedTime，是为了以后玩家和敌人想用不同淡入时长时只改这里，runner 一行不动。（参数 clip：Animator 里的状态名，必须一字不差；fadeTime：淡入时长（秒）。）</summary>
    public void PlayComboClip(string clip, float fadeTime)
    {
        locoState = null;
        if (animator != null) animator.CrossFadeInFixedTime(clip, fadeTime);
    }

    #region Awake：建执行层对象、兜底取组件

    /// <summary>按当前装载表准备法球和技能特效。</summary>
    private void Start()
    {
        VfxPool.QueueWarmup(muzzleFlash, 2);
        if (orbPrefab != null) orbPrefab.QueueEffects();
        var loadout = AttackLoadout;
        if (loadout == null) return;
        for (int i = 0; i < loadout.Count; i++)
        {
            var attack = loadout.Get(i);
            if (attack != null && attack.style != EnemyAttackStyle.Basic)
                VfxPool.QueueWarmup(attack.effectPrefab);
        }
    }

    private void Awake()
    {
        if (behaviorAgent == null) behaviorAgent = GetComponent<Unity.Behavior.BehaviorGraphAgent>();
        if (aggro == null) aggro = GetComponent<EnemyAggro>();

        if (aggro == null)
            Debug.LogWarning($"[{name}] 没有 EnemyAggro，敌人只能靠视野索敌，不会记仇", this);

        if (attackRange <= 0f) attackRange = 7.5f;
        if (fireAngle <= 0f) fireAngle = 45f;
        if (moveSpeed <= 0f) moveSpeed = 4f;
        if (rotateSpeed <= 0f) rotateSpeed = 10f;
        if (gravity <= 0f) gravity = 10f;

        if (comboClips == null || comboClips.Length == 0)
        {
            comboClips = new[] { "Attack1", "Attack2", "Attack3", "Attack4" };
            Debug.LogWarning(
                $"[{name}] 连招表是空的，已临时补成 Attack1~4。" +
                "如果 Animator 里的动作名不是这个，请到 Inspector 的 Combo Clips 里改", this);
        }

        if (attackModes == null || attackModes.Length == 0)
        {
            attackModes = new[] { OrbMode.Straight };
        }

        if (comboRoundGap <= 0f) comboRoundGap = 1f;

        if (castWindup <= 0f) castWindup = 0.3f;

        characterController = GetComponent<CharacterController>();
        attackState = new EnemyAttackState(this);

        selfHealth = GetComponent<Health>();
        if (selfHealth != null) selfHealth.Defense.BindEnemy(this);
        if (selfHealth != null) selfHealth.Defense.BindEnemy(this);
        if (!TryGetComponent(out telegraph)) telegraph = gameObject.AddComponent<EnemyAttackTelegraph>();

        SetWeaponVisible(false);
        if (orbPrefab != null)
        {
            GameObject poolGo = new GameObject($"{name}_OrbPool");
            poolGo.transform.SetParent(null);

            orbPool = new SpellOrbPool(orbPrefab, 3, poolGo.transform);
        }
    }

    #endregion

    #region Update：限流索敌 + 推进位移与动画

    /// <summary>每帧入口。索敌被限流到 scanInterval 一次（射线不便宜），位移和走停动画每帧都要推进。</summary>
    private void Update()
    {
        if (AreEnemiesFrozen || CombatFreeze.IsFrozen)
        {
            if (animator != null) animator.speed = 0f;
            return;
        }
        if (animator != null && animator.speed == 0f) animator.speed = 1f;
        if (IsChannelingPulse)
        {
            if (IsStunned || (selfHealth != null && selfHealth.IsDead))
                EndPulse(true);
            else return;
        }

        if (hitAnimUntil > 0f && Time.time >= hitAnimUntil)
        {
            hitAnimUntil = 0f;
            ReleaseAnim();
        }

        if (IsStunned)
        {
            if (reactionDuration > 0f) { reactionDuration = 0f; ReleaseAnim(); }
            if (attackState != null && attackState.IsAttacking) attackState.Exit();
            StopMove();
            PlayLocomotion(false);
            return;
        }

        if (TickDefense()) return;

        scanTimer += Time.deltaTime;
        if (scanTimer >= scanInterval)
        {
            scanTimer = 0f;
            RefreshTarget();
        }
        if (AttackLoadout != null && AttackLoadout.IsRecovering)
        {
            TickRecovery(AttackLoadout);
            return;
        }
        TickMove();

        // 决策已经全在行为树里，这里只推进位移和走停动画；攻击进行中不碰动画，免得打断 Attack1~4。
        bool attackingNow = attackState != null && attackState.IsAttacking;
        if (!attackingNow) PlayLocomotion(moveVector.sqrMagnitude > 0.01f);
    }

    // 每次间歇只选一次偏角。身体朝向目标，移动方向独立于朝向。
    private void TickRecovery(EnemyAttackLoadout loadout)
    {
        ReleaseAnim();
        StopMove();
        if (Target != null)
        {
            FaceTarget(Target);
            Vector3 toTarget = Target.position - transform.position;
            toTarget.y = 0f;
            float remaining = toTarget.magnitude - loadout.RecoveryStopDistance;
            if (remaining > 0.01f && loadout.RecoverySpeed > 0f)
            {
                float speed = Mathf.Min(loadout.RecoverySpeed, remaining / Mathf.Max(Time.deltaTime, 0.0001f));
                moveVector = Quaternion.AngleAxis(loadout.RecoveryYaw, Vector3.up) * toTarget.normalized * speed;
            }
        }
        TickMove();
        PlayLocomotion(moveVector.sqrMagnitude > 0.01f);
        StopMove();
    }

    #endregion
    /// <summary>[BT] 上一次切到的走/停动画名（"Move" / "Idle"）。代替已退役的状态机记忆当前动作。为什么必须记名字、不能每帧问 Animator：GetCurrentAnimatorStateInfo(0) 在过渡期间返回的是「来源」状态（目标状态在 GetNextAnimatorStateInfo(0)），所以刚发起 CrossFade 的那 0.1 秒里它一直说「我还是 Idle」，于是每帧都重新发起一次过渡 —— 过渡永远停在 0 秒，表现就是「抬着腿滑过去 / 站着定住」。记住上一次切到哪，才算真正只切一次。</summary>
    private string locoState;

    /// <summary>[BT] 用位移驱动走/停动画（状态机退役后，走停判断就靠这一处）。由 Update 每帧调用；攻击进行中不调，免得把 Attack1~4 打断。</summary>
    private void PlayLocomotion(bool moving)
    {
        if (animLock != null) return;

        if (animator == null) return;
        string want = moving ? "Move" : "Idle";
        if (locoState == want) return;
        locoState = want;
        animator.CrossFadeInFixedTime(want, 0.1f);
    }

    /// <summary>[BT] 被行为树节点"按住"的动画名。非空时 PlayLocomotion 不会插手，由按住它的节点自己决定什么时候放、什么时候换。</summary>
    private string animLock;
    private float hitAnimUntil;

    public void PlayParriedHit()
    {
        if (animator == null || !animator.isActiveAndEnabled) return;
        string state = animator.HasState(0, Animator.StringToHash("Base Layer.Hit")) ? "Hit" : "Attack1";
        animLock = state;
        hitAnimUntil = Time.time + 0.4f;
        animator.CrossFadeInFixedTime(state, 0.05f);
    }

    /// <summary>[BT] 播一个指定动作并按住它，直到调用 ReleaseAnim。用途：巡逻点待机要随机播 Idle / Idle2 / Idle3 并等它播完；真空期待机要固定在 Idle 不动。这两种都不能让每帧的走停判断插手。（参数 stateName：Animator 里的状态名；fadeTime：过渡时长（秒）。）</summary>
    public void PlayAnimHold(string stateName, float fadeTime = 0.1f)
    {
        if (IsChannelingPulse) return;
        if (IsDefending || animator == null || string.IsNullOrEmpty(stateName)) return;
        if (animLock == stateName) return;      // 已经在按这个，别反复重发交叉淡入
        animLock = stateName;
        locoState = null;
        animator.CrossFadeInFixedTime(stateName, fadeTime);
    }

    /// <summary>[BT] 放开动画锁，把控制权还给走停判断。没有锁的时候什么都不做（2026-12-05 修的坑）：节点在"走路窗口"里每帧都会调一次本方法，如果照样把 locoState 清成 null，下一帧 PlayLocomotion 就会认为"还没切过 Move"，又发一次 CrossFade，于是过渡每帧从头开始 —— 动画永远停在过渡的第 0 秒，看起来就是"在走但动画不动"。</summary>
    public void ReleaseAnim()
    {
        if (IsDefending || animLock == null) return;   // 本来就没按住，别去动走停判断的去重状态

        animLock = null;
        locoState = null;
    }

    /// <summary>[BT] 诊断用：当前被"按住"的动画名（没按住就是 null）。只在排查"明明在走却没有 Move 动画"时读它，游戏逻辑里别用。</summary>
    public string AnimLockName => animLock;

    /// <summary>[BT] 诊断用：走停判断上一次切到的动作（"Move" / "Idle" / null）。和 AnimLockName 一起看：锁定为空、步态是 Move，动画却不动 → 是 Animator 那边的问题。</summary>
    public string LocoStateName => locoState;

    /// <summary>[BT] 诊断用：这一帧写进 CharacterController 的位移速度（米/秒，未乘 dt）。</summary>
    public Vector3 MoveVector => moveVector;

    /// <summary>[BT] 被锁住的那个动作是否已经播到末尾（默认 95%）。用 normalizedTime 而不是"等固定秒数"：动作长度改了就自动跟着变，不用回来重新配一个等待时间。</summary>
    public bool IsHeldAnimFinished(float normalizedThreshold = 0.95f)
    {
        if (animator == null || animLock == null) return true;

        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        if (!info.IsName(animLock)) return false;   // 还在过渡中，来源状态不算

        float t = info.normalizedTime;
        if (info.loop) t %= 1f;
        return t >= normalizedThreshold;
    }

    #region RefreshTarget：发现 → 选择 → 记忆

    /// <summary>刷新当前目标。三步走：先让附近看得见的人进入候选池，再从池子里挑仇恨最高的，最后处理"刚丢失"的宽限期。命名用 Refresh 而不是 Get：它每次调用都是一次真实的物理查询，叫 Get 会让人以为很便宜然后随手放进 Update 里每帧调。</summary>
    private void RefreshTarget()
    {
        ScanNearby();

        Transform best = aggro != null ? aggro.PickTarget(CanPerceive, target) : null;

        if (best != null)
        {
            bool changed = best != target;
            target = best;
            lostTimer = 0f;

            if (changed && logTargetChange)
                Debug.Log($"[{name}] 锁定目标 {best.name}", this);
        }
        else
        {
            if (target == null)
            {
                lostTimer = lostGrace;
            }
            else
            {
                lostTimer += scanInterval;

                if (lostTimer >= lostGrace)
                {
                    if (logTargetChange)
                        Debug.Log($"[{name}] 丢失目标 {target.name}（{lostGrace} 秒内没再感知到）", this);

                    target = null;

                    AttackLoadout?.ResetEngage();

                    LostTargetTime = Time.time;
                }
            }
        }

        hasTarget = target != null;

    }

    #endregion

    #region ScanNearby：球形范围内的发现

    /// <summary>找出半径内"看得见"的目标，逐个往仇恨表里打一笔保底仇恨。为什么发现也要写进仇恨表、而不是直接返回一个列表：那样"选择"就会出现两套并列的逻辑（仇恨高的 vs 距离近的），谁优先、怎么合并会越来越难调。统一折算成仇恨值之后，所有候选都躺在同一张表里比大小，规则只有一条。</summary>
    private void ScanNearby()
    {
        if (aggro == null) return;

        Vector3 origin = transform.position + eyePos; 
        int count = Physics.OverlapSphereNonAlloc(origin, detectRadius, buffers, layer, QueryTriggerInteraction.Ignore);

        seenRoots.Clear();

        for (int i = 0; i < count; i++)
        {
            Collider col = buffers[i];
            if (col == null) continue;

            Health hp = col.GetComponentInParent<Health>();

            if (hp == null || hp.IsDead) continue;

            Transform who = hp.transform;

            if (!seenRoots.Add(who)) continue;

            if (!HasLineOfSight(who)) continue;

            aggro.MarkSeen(who);
        }
    }

    #endregion

    #region CanPerceive：感知判定（距离门 + 视线门）

    /// <summary>判断某个目标此刻能否被感知到。作为委托传给 PickTarget。两道门都必须过：只查视线不查距离，敌人会锁定 30 米外的人；只查距离不查视线，敌人会锁定墙后的人。（参数 t：待判定的目标，允许为 null。）</summary>
    public bool CanPerceive(Transform t)
    {
        if (t == null) return false;

        Vector3 eye = transform.position + eyePos;
        Vector3 aim = t.position + Vector3.up * aimHeight;

        if ((aim - eye).sqrMagnitude > detectRadius * detectRadius) return false;

        return HasLineOfSight(t);
    }

    #endregion

    #region HasLineOfSight：墙体遮挡检测

    /// <summary>判断从眼睛到目标胸口之间有没有被 buildLayer 挡住。（参数 t：目标，允许为 null（返回 false）。）</summary>
    public bool HasLineOfSight(Transform t)
    {
        if (t == null) return false;

        Vector3 eye = transform.position + eyePos;
        Vector3 aim = t.position + Vector3.up * aimHeight;

        Vector3 dir = aim - eye;
        float dist = dir.magnitude;

        if (dist < 0.01f) return true;

        dir /= dist;    // 归一化，之后 dist 才是"从起点到目标"的准确距离

        Vector3 start = eye - dir * 0.15f;
        float castDist = dist + 0.15f;  // 距离要补上这退的 15cm，否则打不到目标胸口
        return !Physics.Raycast(start, dir, out _, castDist, buildLayer, QueryTriggerInteraction.Ignore);
    }

    #endregion

    #region TickMoveInfo,TickMove,StopMove控制移动

    /// <summary>推进位移：叠加重力后交给 CharacterController.Move。</summary>
    public void TickMove()
    {
        if (IsChannelingPulse) return;
        moveY -= gravity * Time.deltaTime;
        if (characterController.isGrounded) moveY = -2f;
        characterController.Move(moveVector * Time.deltaTime + Vector3.up * moveY * Time.deltaTime);
    }

    /// <summary>算出"从自己指向目标"的水平方向（单位向量，已去掉 y）。抽出来是因为转向、移动、攻击距离判定三处都要这个方向。各自手写一遍最容易出现"一个算了 y、一个没算"的口径不一致 —— 表现就是明明站在范围内却判成范围外，或者反过来。（参数 t：目标，允许为 null（返回零向量）。）</summary>
    public Vector3 HorizontalDirection(Transform t)
    {
        if (t == null) return Vector3.zero;

        Vector3 d = new Vector3(
            t.position.x - transform.position.x,
            0f,
            t.position.z - transform.position.z);

        return d.sqrMagnitude < 1e-4f ? Vector3.zero : d.normalized;
    }

    /// <summary>只转向目标，不产生任何位移。给攻击状态用：远程要面向目标才能放箭，但前摇期间一步都不能走。和 TickMoveInfo 的区别只有一句：这里不写 moveVector。所以调用它的那个状态必须自己保证 moveVector 是零。（参数 t：要面向的目标，允许为 null（直接返回，保持当前朝向）。）</summary>
    public void FaceTarget(Transform t)
    {
        if (IsChannelingPulse) return;
        Vector3 dir = HorizontalDirection(t);
        if (dir == Vector3.zero) return;

        Quaternion rot = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.Slerp(transform.rotation, rot, rotateSpeed * Time.deltaTime);
    }

    /// <summary>算出这一帧该走多远。转向和位移分开算：朝向没对上时用 turnFactor 减速，避免"侧着身子横着平移"的滑步感。（参数 t：追击目标。为 null 或与自己重合时原地停住。）</summary>
    public void TickMoveInfo(Transform t)
    {
        if (IsChannelingPulse) return;
        Vector3 dir = HorizontalDirection(t);

        if (dir == Vector3.zero)
        {
            moveVector = Vector3.zero;
            return;
        }

        FaceTarget(t);

        float dot = Vector3.Dot(transform.forward, dir);
        float turnFactor = Mathf.Lerp(0.15f, 1f, Mathf.InverseLerp(-1f, 0.7f, dot));
        moveVector = dir * moveSpeed * turnFactor;
    }

    /// <summary>[BT] 朝世界坐标某点移动。行为树的寻路节点传进来的是 NavMesh 折线上的拐点，不是玩家位置。和 TickMoveInfo 的区别：那个吃 Transform、带转角减速（给巡逻的平滑转向用）；这个吃坐标、转向更硬（rotateSpeed 60 度/秒），适合沿折线一个点一个点啃。位移仍然是写 moveVector，由 TickMove 统一交给 CharacterController，所以不会穿墙。</summary>
    public void TickMoveTowards(Vector3 worldPoint)
    {
        TickMoveTowards(worldPoint, moveSpeed);
    }

    /// <summary>[BT] 朝世界坐标某点移动，可临时指定速度。给「伪瞬移」用：同一套位移逻辑（写 moveVector、由 CharacterController 统一 Move），只是把速度临时拉到几十米每秒，看起来就是"唰"一下到了。之所以不直接改 transform.position：那会绕过碰撞，直接穿墙、掉出地面。（参数 worldPoint：要去的地方（忽略 y）；speed：这一帧用的移动速度（米/秒）。）</summary>
    public void TickMoveTowards(Vector3 worldPoint, float speed)
    {
        if (IsChannelingPulse) return;
        Vector3 delta = worldPoint - transform.position;
        delta.y = 0f;

        if (delta.sqrMagnitude < 0.0001f)
        {
            StopMove();
            return;
        }

        Vector3 dir = delta.normalized;
        Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, rotateSpeed * 60f * Time.deltaTime);

        moveVector = dir * Mathf.Max(0.01f, speed);
    }

    /// <summary>清空移动向量，让角色立刻停下。</summary>
    public void StopMove()
    {
        moveVector = Vector3.zero;
    }

    #endregion

    /// <summary>开关武器显隐。visible 是否显示。</summary>
    public void SetWeaponVisible(bool visible)
    {
        if (weapon != null) weapon.SetActive(visible || IsChannelingPulse);
    }
    #region 场景视图预览：把各种范围画出来

    [Tooltip("在 Scene 选中敌人时绘制各招式的可释放距离。招式资产还需勾选 Show Hit Preview。")]
    [SerializeField] private bool showCastRanges;
    [Tooltip("在 Scene 选中敌人时显示索敌范围等辅助线，方便调整发现目标和进入战斗的距离。")]
    [SerializeField] private bool showDetectionRanges;

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Vector3 feet = transform.position;
        if (showDetectionRanges)
        {
            DrawRangeRing(feet, detectRadius, Color.yellow);
            DrawRangeRing(feet, attackRange, Color.red);
        }

        var loadout = attackLoadout != null ? attackLoadout : GetComponent<EnemyAttackLoadout>();
        if (loadout == null) return;
        Color previous = Gizmos.color;
        for (int i = 0; i < loadout.Count; ++i)
        {
            var a = loadout.Get(i);
            if (a == null || !a.showHitPreview) continue;
            Color color = AttackRangeColor(i);
            if (showCastRanges) DrawRangeRing(feet, a.castRange, color * 0.55f, true);
            Gizmos.color = color;
            float range = Mathf.Max(0.1f, a.damageRange);
            Vector3 ground = feet + Vector3.up * 0.02f;
            switch (a.style)
            {
                case EnemyAttackStyle.Fan:
                    if (orbPrefab == null) continue;
                    Vector3 start = ResolveMuzzle();
                    Vector3 aim = FanAim(start, Target);
                    range = Mathf.Min(range, orbPrefab.MaxFlightDistance);
                    for (int lane = -1; lane <= 1; ++lane)
                    {
                        Vector3 dir = FanDirection(aim, a, lane);
                        Vector3 end = start + dir * range;
                        if (orbPrefab.TrySweep(start, dir, a.fanRadius, range, out RaycastHit hit))
                        {
                            end = start + dir * hit.distance;
                            Gizmos.color = Color.yellow;
                            Gizmos.DrawWireSphere(hit.point, orbPrefab.ExplosionRadius);
                        }
                        Gizmos.color = color;
                        SkillHitPreview.DrawCapsule(start, end, a.fanRadius);
                    }
                    break;
                case EnemyAttackStyle.PulseWave:
                    GetPulseBox(a, out Vector3 center, out Quaternion rotation, out Vector3 size);
                    SkillHitPreview.DrawBox(center, rotation, size);
                    Gizmos.color = color * 0.55f;
                    center.y = ground.y;
                    SkillHitPreview.DrawBox(center, rotation, new Vector3(size.x, 0f, size.z));
                    break;
                case EnemyAttackStyle.ArcaneSlam:
                    Gizmos.DrawWireSphere(SlamOrigin, range);
                    SkillHitPreview.DrawGroundRing(ground, range, 64);
                    break;
                case EnemyAttackStyle.Rain:
                    if (orbPrefab == null) continue;
                    range = orbPrefab.ExplosionRadius;
                    SkillHitPreview.DrawGroundRing(ground, range, 48);
                    break;
                default:
                    if (!showCastRanges) continue;
                    DrawRangeRing(feet, range, color);
                    break;
            }
            DrawRangeLabel(feet, range, $"{a.attackName} {range:F2}m", color,
                180f + i * 32f, 0.15f * (i + 1));
        }
        Gizmos.color = previous;
    }
#endif

    /// <summary>招式配色：第 1 招青、第 2 招绿、第 3 招紫，之后循环。多招同屏时靠颜色区分谁是谁，不用盯着标签读。</summary>
    private static Color AttackRangeColor(int index)
    {
        switch (index % 3)
        {
            case 0: return new Color(0.2f, 0.9f, 1f, 0.9f);
            case 1: return new Color(0.4f, 1f, 0.45f, 0.9f);
            default: return new Color(0.8f, 0.5f, 1f, 0.9f);
        }
    }

    /// <summary>在地面高度画一个圆圈（水平投影，不画球）。用 DrawLine 拼折线而不是 DrawWireSphere：球体在 Scene 视图里是"包住"敌人的，看不出水平距离；圈才是判定的真实含义。（参数 center：圆心（取世界坐标的 x/z）；radius：半径（米）；color：颜色；dashed：是否画成虚线（用来区分伤害圈）。）</summary>
    private static void DrawRangeRing(Vector3 center, float radius, Color color, bool dashed = false)
    {
        if (radius <= 0f) return;

        const int segments = 64;
        Gizmos.color = color;

        Vector3 c = new Vector3(center.x, center.y + 0.02f, center.z);
        float step = Mathf.PI * 2f / segments;

        for (int i = 0; i < segments; i++)
        {
            if (dashed && (i % 4) >= 2) continue;

            float a0 = i * step;
            float a1 = (i + 1) * step;
            Vector3 p0 = c + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * radius;
            Vector3 p1 = c + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * radius;
            Gizmos.DrawLine(p0, p1);
        }
    }

    /// <summary>在圆圈边缘写一行字（Scene 视图标签）。标签要用 Handles.Label，它属于 UnityEditor，所以整段包在 #if UNITY_EDITOR 里 —— 打包时这段会被裁掉，不会把 UnityEditor 依赖带进运行时。（参数 center：圆心；radius：半径（标签贴在圈的边上）；text：要写的字；color：文字颜色；angleDeg：贴在圆的哪个方位（0 = 正前方 +Z，90 = 右手边 +X）；extraHeight：额外抬高（米），多行标签错开用。）</summary>
    private static void DrawRangeLabel(Vector3 center, float radius, string text, Color color,
        float angleDeg = 0f, float extraHeight = 0f)
    {
#if UNITY_EDITOR
        if (radius <= 0f) return;

        float rad = angleDeg * Mathf.Deg2Rad;
        Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        Vector3 pos = new Vector3(center.x, center.y + 0.05f + extraHeight, center.z) + dir * radius;

        var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel);
        style.normal.textColor = color;
        UnityEditor.Handles.Label(pos, text, style);
#endif
    }

    #endregion



    /// <summary>开战和放弃招式时的基础等待时间（秒）。正常攻击结束后独立随机等待 1 到 2 秒。</summary>
    [Tooltip("开战和放弃招式时的基础等待时间（秒）。正常攻击结束后独立随机等待 1 到 2 秒。")]
    [SerializeField] private float totalVacuum = 2f;

    /// <summary>开战瞬间的真空倍率。</summary>
    [Tooltip("首次进入战斗时的等待倍率。实际等待秒数为 Total Vacuum 乘以此值。")]
    [SerializeField] private float engageVacuumMultiplier = 1.5f;

    /// <summary>仇恨表组件。留空时会在里自动从本物体上找。</summary>
    /// <summary>仇恨表组件。留空时会在里自动从本物体上找。</summary>
    [Tooltip("仇恨表，留空自动取本物体上的 EnemyAggro")]
    [SerializeField] private EnemyAggro aggro;

    /// <summary>目标身上"瞄准点"的高度偏移。射线打向目标的胸口而不是脚底， 否则目标站在矮墙后时，射线会擦着墙顶过去判定成"看得见"。</summary>
    /// <summary>目标身上"瞄准点"的高度偏移。射线打向目标的胸口而不是脚底， 否则目标站在矮墙后时，射线会擦着墙顶过去判定成"看得见"。</summary>
    [Tooltip("瞄向目标多高，玩家根节点通常在脚底，填 1.0 大约在胸口")]
    [SerializeField] private float aimHeight = 1f;

    /// <summary>驱动敌人动画的 Animator。允许留空 —— 留空时状态类里的动画调用会被跳过， 逻辑照常跑，方便在没有模型的占位物体上先验证 AI。</summary>
    [Tooltip("驱动敌人动画的 Animator。允许留空 —— 留空时状态类里的动画调用会被跳过， 逻辑照常跑，方便在没有模型的占位物体上先验证 AI。")]
    [SerializeField] private Animator animator;

    /// <summary>进入攻击状态的水平距离（米）。判定只取 x/z，不含高度差。</summary>
    /// <summary>进入攻击状态的水平距离（米）。判定只取 x/z，不含高度差。</summary>
    [Tooltip("进入攻击的距离，只算水平距离")]
    [SerializeField] private float attackRange = 7.5f;

    /// <summary>行为树的 Agent。留空时会自动取同物体上的组件。 行为树本身没有感知能力，它只读黑板变量。索敌仍然由和本类的范围/视线检测决定， 这里只负责把算好的结果推过去，让树去执行"追、打、回巡逻"。</summary>
    /// <summary>行为树的 Agent。留空时会自动取同物体上的组件。 行为树本身没有感知能力，它只读黑板变量。索敌仍然由和本类的范围/视线检测决定， 这里只负责把算好的结果推过去，让树去执行"追、打、回巡逻"。</summary>
    [Header("行为树")]
    [Tooltip("行为树 Agent。每帧把 HasTarget / Target 写进它的黑板")]
    [SerializeField] private Unity.Behavior.BehaviorGraphAgent behaviorAgent;

    /// <summary>【会遮挡视线的层】，通常勾地形和建筑。 这一层里【不能】放敌人自己或玩家。射线从眼睛出发，起点落在自己身上就会每一次都判定"被挡住"，表现为永远看不见人。</summary>
    /// <summary>【会遮挡视线的层】，通常勾地形和建筑。 这一层里【不能】放敌人自己或玩家。射线从眼睛出发，起点落在自己身上就会每一次都判定"被挡住"，表现为永远看不见人。</summary>
    [Tooltip("会挡住视线的层，别把 Player / Enemy 放进来")]
    [SerializeField] private LayerMask buildLayer;

    /// <summary>前摇（秒）：这一段动作开始播，到法球真正离手之间的间隔。 以前切动作和发弹发生在同一帧，所以每一段的球都在动作第 0 帧就冒出来， 看起来像"动画还没抬手，弹已经飞了"。这个值就是球比动画晚出来的那段时间。 它是加在间隔后面的，不占动作的播放时间：一发到下一发 = 间隔 + 前摇。 所以调大只会让节奏稍慢，不会把每段动画提前切走。 0.25~0.45 是正常施法手感；想几乎没前摇就填 0.05 （填 0 会被当成没配置，套回默认 0.3 秒）。</summary>
    /// <summary>前摇（秒）：这一段动作开始播，到法球真正离手之间的间隔。 以前切动作和发弹发生在同一帧，所以每一段的球都在动作第 0 帧就冒出来， 看起来像"动画还没抬手，弹已经飞了"。这个值就是球比动画晚出来的那段时间。 它是加在间隔后面的，不占动作的播放时间：一发到下一发 = 间隔 + 前摇。 所以调大只会让节奏稍慢，不会把每段动画提前切走。 0.25~0.45 是正常施法手感；想几乎没前摇就填 0.05 （填 0 会被当成没配置，套回默认 0.3 秒）。</summary>
    [Tooltip("动作开始到法球出手的前摇（秒）。越大球越晚出来，节奏也略慢")]
    [SerializeField] private float castWindup = 0.3f;

    [Header("连招表")]
    [Tooltip("每段的动画状态名，顺序即出招顺序，必须和 Animator 里的 state 名完全一致")]
    [SerializeField] private string[] comboClips = { "Attack1", "Attack2", "Attack3", "Attack4" };

    /// <summary>最早能接下一段的时机（归一化时间）。 比它早按下的点击不会被丢弃，而是进缓冲，等到了这个点再生效。</summary>
    /// <summary>最早能接下一段的时机（归一化时间）。 比它早按下的点击不会被丢弃，而是进缓冲，等到了这个点再生效。</summary>
    [Tooltip("最早能接下一段的时机（0~1），比它早按的点击会进缓冲")]
    [Range(0f, 1f)]
    [SerializeField] private float comboNextAt = 0.33f;

    /// <summary>一轮打完的"换气"时间（秒）：最后一段放完后，额外等这么久才从第一段重新开始。 四连射不能无缝循环。没有这个数时，第四发的动作刚播完， 下一个普通间隔一到第一发就接上来了，看起来像"最后一发还没落地又开始扫射"。 真正生效的时间 = 普通间隔 + 这个值。填 1 大约等于"四连射之后停一拍"。 想完全不要这段停顿就填 0.01（填 0 会被当成没配置，套回默认 1 秒）。</summary>
    /// <summary>一轮打完的"换气"时间（秒）：最后一段放完后，额外等这么久才从第一段重新开始。 四连射不能无缝循环。没有这个数时，第四发的动作刚播完， 下一个普通间隔一到第一发就接上来了，看起来像"最后一发还没落地又开始扫射"。 真正生效的时间 = 普通间隔 + 这个值。填 1 大约等于"四连射之后停一拍"。 想完全不要这段停顿就填 0.01（填 0 会被当成没配置，套回默认 1 秒）。</summary>
    [Tooltip("最后一段放完后额外等多久才从第一段重新开始（秒），建议 0.8~2")]
    [SerializeField] private float comboRoundGap = 1f;

    /// <summary>索敌半径（米）。超出这个距离的目标即使仇恨很高也不会被选中。</summary>
    /// <summary>索敌半径（米）。超出这个距离的目标即使仇恨很高也不会被选中。</summary>
    [Tooltip("索敌半径")]
    [SerializeField] private float detectRadius = 8f;

    /// <summary>眼睛相对物体原点（脚底）的偏移。射线从这里发出。 填得太低会被矮墙挡住，填得太高会"隔着墙看到头顶"。</summary>
    /// <summary>眼睛相对物体原点（脚底）的偏移。射线从这里发出。 填得太低会被矮墙挡住，填得太高会"隔着墙看到头顶"。</summary>
    [Tooltip("眼睛相对脚底的偏移，普通人身高填 1.5")]
    [SerializeField] private Vector3 eyePos = new Vector3(0f, 1.5f, 0f);

    /// <summary>允许施法的最大朝向误差（度）。 别填太小：转向是渐进的，玩家绕圈时误差会稳定在某个非零值上， 填 15 就会变成"一直跟着转、一发也放不出来"，而且不报错。</summary>
    /// <summary>允许施法的最大朝向误差（度）。 别填太小：转向是渐进的，玩家绕圈时误差会稳定在某个非零值上， 填 15 就会变成"一直跟着转、一发也放不出来"，而且不报错。</summary>
    [Range(5f, 90f)]
    [Tooltip("施法允许的朝向误差（度）。太小会在玩家绕圈时永远放不出来")]
    [SerializeField] private float fireAngle = 45f;

    [Tooltip("重力加速度（米/秒²），越大下落越急。")]
    [SerializeField] private float gravity = 10f;

    /// <summary>【要索敌的层】，通常勾 Player。 注意别和搞反：这里是"我要找谁"，那边是"什么挡住我"。 勾反了的表现是"只看得见墙，永远看不见人"。</summary>
    /// <summary>【要索敌的层】，通常勾 Player。 注意别和搞反：这里是"我要找谁"，那边是"什么挡住我"。 勾反了的表现是"只看得见墙，永远看不见人"。</summary>
    [Tooltip("要索敌的层")]
    [SerializeField] private LayerMask layer;

    /// <summary>是否打印目标获取/丢失的日志。调 AI 时打开，Console 里能直接看到判定结果。</summary>
    /// <summary>是否打印目标获取/丢失的日志。调 AI 时打开，Console 里能直接看到判定结果。</summary>
    [Tooltip("打印索敌日志，调参时打开")]
    [SerializeField] private bool logTargetChange = true;

    /// <summary>目标丢失后的记忆时长（秒）。 这段时间里敌人不会立刻忘掉目标，而是继续朝它最后所在的位置走。 这既是"绕柱子不抽搐"的保险，也是"搜索行为"的雏形。</summary>
    /// <summary>目标丢失后的记忆时长（秒）。 这段时间里敌人不会立刻忘掉目标，而是继续朝它最后所在的位置走。 这既是"绕柱子不抽搐"的保险，也是"搜索行为"的雏形。</summary>
    [Tooltip("看不见目标后还能记住多久")]
    [SerializeField] private float lostGrace = 1.5f;

    [Tooltip("移动速度（米/秒）。")]
    [SerializeField] private float moveSpeed = 4f;

    /// <summary>发射点，通常是法杖尖端。留空时依次退回 weapon 位置、自身位置。</summary>
    /// <summary>发射点，通常是法杖尖端。留空时依次退回 weapon 位置、自身位置。</summary>
    [Tooltip("发射点，留空则用法杖或自身位置")]
    [SerializeField] private Transform muzzle;

    [Header("特效")]
    [Tooltip("杖口闪光。在前摇结束、法球出手的那一帧播放")]
    [SerializeField] private GameObject muzzleFlash;

    /// <summary>法术弹预制体。留空时攻击状态只打日志，不会真的生成弹。</summary>
    /// <summary>法术弹预制体。留空时攻击状态只打日志，不会真的生成弹。</summary>
    [Tooltip("法术弹预制体，留空则只打日志")]
    [SerializeField] private SpellOrb orbPrefab;

    [Tooltip("转身速度（度/秒），越大转向越快。")]
    [SerializeField] private float rotateSpeed = 10f;

    /// <summary>索敌的检测间隔（秒）。 千万不能每帧都扫。一次索敌 = 1 次 OverlapSphere + N 次 Raycast， 场上 5 个敌人就是每帧几百次物理查询。0.2 秒一次人眼完全看不出延迟，开销降到 1/12。</summary>
    /// <summary>索敌的检测间隔（秒）。 千万不能每帧都扫。一次索敌 = 1 次 OverlapSphere + N 次 Raycast， 场上 5 个敌人就是每帧几百次物理查询。0.2 秒一次人眼完全看不出延迟，开销降到 1/12。</summary>
    [Tooltip("每隔多久扫一次目标，0.2 秒人眼察觉不到延迟")]
    [SerializeField] private float scanInterval = 0.2f;

    [Tooltip("武器模型节点，收刀与持刀时整体显隐。")]
    [SerializeField] private GameObject weapon;
}









