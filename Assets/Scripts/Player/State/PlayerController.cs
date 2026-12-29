using UnityEngine;

public enum State
{
    Idle, Move, Jump, Fall, Land, Dodge,
    Attack,  Hit, Dead, Skill, DashSkill, Ultimate, Roll, DashAttack, Plunge,
}

/// <summary>玩家总控：持有所有状态对象与它们要用的组件，并在每帧算出"现在该是哪个状态"。它是唯一允许 new 状态对象的地方；状态对象本身不挂物体、不继承 MonoBehaviour，需要什么组件都通过这里的只读属性去借。</summary>
public partial class PlayerController : MonoBehaviour, IMeleeComboHost
{
    #region 配置项

    /// <summary>移动与物理组件，输入采集、重力、位移都归它管。</summary>
    private PlayerMove playerMove;
    private StaminaArc staminaArc;

    /// <summary> 血量控制，受击判断组件 </summary>
    private Health health;

    /// <summary>能量池：大招消耗、普攻命中回能都走它。没挂组件时为 null，大招不做能量限制。</summary>
    private PlayerEnergy energy;

    /// <summary>角色控制器。除了提供位移，还用它判断 isGrounded（是否站在地面）。</summary>
    private CharacterController characterController;

    /// <summary>状态机，负责"换人"的调度。</summary>
    private PlayerStateMachine playerStateMachine;

    /// <summary>技能状态对象。</summary>
    private PlayerSkillState skillState;

    /// <summary>突刺技能状态对象（按 R 冲刺突刺）。</summary>
    private PlayerDashSkillState dashSkillState;

    [Header("动作衔接")]
    [Tooltip("动作结束前可提前输入下一个不同技能的秒数。只记最后一次，0 表示不提前缓存。普攻使用 PlayerMove 的 Attack Buffer Time。")]
    [SerializeField, Min(0f)] private float skillInputBufferTime = 0.18f;

    [Tooltip("闪避或翻滚结束前，允许提前按下下一次闪避的秒数。执行时仍检查体力、连闪次数和冷却。")]
    [SerializeField, Min(0f)] private float dodgeInputBufferTime = 0.12f;
    private CombatInputBuffer combatInput;

    /// <summary>【大招】刀阵演出状态对象（按 Q 释放）。</summary>
    private PlayerUltimateState ultimateState;

    /// <summary>站立状态对象。</summary>
    private PlayerIdleState idleState;

    /// <summary>受击状态对象。[受击] 三处接线已经齐了：Awake 里 new、ToState 里有 case、DecideState 里返回 Hit。 它自己不计时，进不进由 DecideState 读 health.HitsTun 决定（见 PlayerHitState 的类注释）。</summary>
    private PlayerHitState hitState;

    /// <summary>跳跃上升状态对象。</summary>
    private PlayerJumpState jumpState;
    internal PlayerPlungeState PlungeState { get; private set; }

    /// <summary>落地硬直状态对象。</summary>
    private PlayerLandState landState;

    /// <summary>下落状态对象。</summary>
    private PlayerFallState fallState;

    /// <summary>地面移动状态对象。</summary>
    private PlayerMoveState moveState;

    /// <summary>闪避状态对象。</summary>
    private PlayerDodgeState dodgeState;
    public PlayerDodgeState RollState { get; private set; }
    public PlayerCounterState CounterState { get; private set; }
    private Health counterTarget;
    private float counterUntil;

    [Header("完美闪避与翻滚追击")]
    [Tooltip("检测球预计命中前多少秒按 Shift 可触发 Roll。0 表示关闭。")]
    [Min(0f)] [SerializeField] private float perfectDodgeWindow = 0.18f;
    [InspectorName("完美闪避时停时长 / Perfect Dodge Freeze Duration")]
    [Tooltip("完美闪避成功后，敌人状态停止的时间（秒）。玩家自身翻滚不会被这个字段延长。")]
    [Min(0f)] [SerializeField] private float perfectDodgeFreezeDuration = 1f;
    [InspectorName("完美闪避可打断窗口 / Perfect Dodge Interrupt Window")]
    [Tooltip("完美闪避结束前多少秒允许被移动、攻击、跳跃、技能或再次闪避输入打断。填 0 表示必须完整播完。")]
    [Min(0f)] [SerializeField] private float perfectDodgeInterruptWindow = 0.12f;
    [Tooltip("Roll 完整播放后，允许按左键追击的秒数。")]
    [Min(0f)] [SerializeField] private float counterWindow = 0.8f;
    [Tooltip("Dash_Attack 最后多少秒允许移动、闪避、攻击、跳跃或技能立即接管。没有输入时播完，0 表示必须播完。")]
    [Min(0f)] [SerializeField] private float counterInputBufferTime = 0.1f;
    [Tooltip("符文特效播放倍率。1 为原速，2 为两倍速，不改变追击动画和伤害延迟。")]
    [Min(0.1f)] [SerializeField] private float counterRuneSpeed = 1.5f;
    [Tooltip("从符文出现到伤害结算的秒数。")]
    [Min(0f)] [SerializeField] private float counterDelay = 0.45f;
    [Tooltip("以释放时目标脚下为球心的伤害半径（米）。")]
    [Min(0.01f)] [SerializeField] private float counterRadius = 2.5f;
    [HideInInspector] [SerializeField] private float counterDamage = 35f;
    internal float CounterDelay => counterDelay;
    internal float CounterRuneSpeed => counterRuneSpeed;
    internal float CounterRadius => counterRadius;
    internal float PerfectDodgeFreezeDuration => perfectDodgeFreezeDuration;
    internal float PerfectDodgeInterruptWindow => perfectDodgeInterruptWindow;
    internal float CounterDamage => normalAttack != null ? normalAttack.CounterDamage : counterDamage;
    internal float CounterPoiseDamage => normalAttack != null ? normalAttack.CounterPoiseDamage : 0f;
    internal float CounterEnemyRageGain => normalAttack != null ? normalAttack.enemyRageGainPerHit : 0f;
    public float EnemyRageGainPerHit => normalAttack != null ? Mathf.Max(0f, normalAttack.enemyRageGainPerHit) : 0f;

    public void OpenCounterWindow(Health target)
    {
        if (target == null || target.IsDead) return;
        // 弹反前输入的普攻不能变成自动追击。
        if (playerMove != null) playerMove.ConsumeAttack();
        counterTarget = target;
        counterUntil = Time.time + counterWindow;
    }

    private bool TryStartCounterAttack()
    {
        if (Time.time >= counterUntil || !playerMove.AttackBuffered) return false;

        Health victim = counterTarget != null && !counterTarget.IsDead && counterTarget.isActiveAndEnabled
            ? counterTarget : FindAutoFaceTarget();
        if (victim == null || animator == null || !animator.isActiveAndEnabled ||
            !animator.HasState(0, Animator.StringToHash("Base Layer.Dash_Attack")))
            return false;

        counterUntil = 0f;
        counterTarget = victim;
        FaceTowards(victim.transform.position);
        CounterState.AimAt(victim.transform.position);
        return true;
    }

    public void PlayParriedHit()
    {
        if (animator != null && animator.isActiveAndEnabled)
            animator.CrossFadeInFixedTime("Hit", 0.05f);
    }
    internal LayerMask EnemyMask => autoFaceMask;
    internal FxPose CounterRunePose => normalAttack != null ? normalAttack.counterRunePose : null;
    internal GameObject CounterRune => normalAttack != null ? normalAttack.CounterRune : null;

    /// <summary>攻击状态对象，内含三段连招的推进逻辑。</summary>
    private PlayerAttackState attackState;

    /// <summary> 死亡状态对象 </summary>
    private PlayerDeadState deadState;

    /// <summary>刀身判定组件，挂在 Katana 的子物体上。因为刀开局是隐藏的，查找时必须带 includeInactive。</summary>
    private WeaponBlade weaponBlade;

    #endregion

    #region 只读属性：把内部对象借给状态类

    /// <summary> 血量控制对象 </summary>
    public Health Health => health;

    internal static event System.Action<Health> CounterableSkillStarted;

    internal void NotifySkillWindup()
    {
        if (health.Defense.IsCounterable) CounterableSkillStarted?.Invoke(health);
    }

    /// <summary>场景压暗组件。大招状态通过它推 Volume 的 weight；没挂时大招照常演，只是不压暗。</summary>
    public SceneDim SceneDim => sceneDim;

    /// <summary>大招期间亮起的灯（挂在玩家身上）。由 <see cref="PlayerUltimateState"/> 在开始/结束时开关；
    /// 没指定时大招照常演，只是没有这盏灯。</summary>
    public Light UltimateLight => ultimateLight;

    /// <summary>能量池。大招消耗、普攻命中回能、每秒自然恢复都由它管；没挂组件时为 null（大招不做能量限制）。</summary>
    public PlayerEnergy Energy => energy;

    public SkillDefinition SkillSlot => skillSlot;
    public DashSkillDefinition DashSkillSlot => dashSkillSlot;

    /// <summary>当前装备的大招数据。能量上限取自它的 <see cref="UltimateDefinition.EnergyCost"/>。</summary>
    public UltimateDefinition UltimateSlot => ultimateSlot;

    /// <summary>站立状态对象。</summary>
    public PlayerIdleState PlayerIdleState => idleState;

    /// <summary>技能状态对象。</summary>
    public PlayerSkillState PlayerSkillState => skillState;

    /// <summary>突刺技能状态对象，状态机靠它切进 DashSkill。</summary>
    public PlayerDashSkillState PlayerDashSkillState => dashSkillState;

    /// <summary>【大招】刀阵演出状态对象，状态机靠它切进 Ultimate。</summary>
    public PlayerUltimateState PlayerUltimateState => ultimateState;

    /// <summary>受击状态对象。</summary>
    public PlayerHitState PlayerHitState => hitState;

    /// <summary>跳跃状态对象。</summary>
    public PlayerJumpState PlayerJumpState => jumpState;

    /// <summary>落地状态对象。</summary>
    public PlayerLandState PlayerLandState => landState;

    /// <summary>下落状态对象。</summary>
    public PlayerFallState PlayerFallState => fallState;

    /// <summary>移动组件。状态类需要读输入方向、判断是否在闪避时都找它。</summary>
    public PlayerMove PlayerMove => playerMove;

    /// <summary>地面移动状态对象。</summary>
    public PlayerMoveState PlayerMoveState => moveState;

    /// <summary>闪避状态对象。</summary>
    public PlayerDodgeState PlayerDodgeState => dodgeState;

    /// <summary>攻击状态对象。</summary>
    public PlayerAttackState PlayerAttackState => attackState;

    /// <summary> 死亡判定对象。 </summary>
    public PlayerDeadState PlayerDeadState => deadState;

    /// <summary>玩家的 Animator，状态类播动画时用。</summary>
    public Animator GetAnimator => animator;

    /// <summary>角色控制器，状态类读 isGrounded 或做位移时用。</summary>
    public CharacterController CharacterController => characterController;

    /// <summary>连招表：每段的动画状态名，顺序即出招顺序。 PlayerAttackState 靠它决定播哪一段。
    /// <para><b>数据来源：</b>只认 <see cref="normalAttack"/> 资产。没配资产时返回空数组，
    /// <see cref="MeleeComboRunner"/> 会因此判定"没有连招表"而直接不接攻击，
    /// 同时 Awake 里会报一条明确的错误，避免"按键没反应但没有任何提示"。</para>
    /// </summary>
    public string[] ComboClips => normalAttack != null && normalAttack.IsValid ? normalAttack.Clips : EmptyClips;
    public PlayerAttackDefinition NormalAttackDefinition => normalAttack;

    /// <summary>连招表：每段的收刀点，与 ComboClips 一一对应。超过这个归一化时间就不能再往后接下一段。</summary>
    public float[] ComboSheathAt => normalAttack != null && normalAttack.IsValid ? normalAttack.ComboSheathAt : EmptySheath;

    /// <summary>连招表：最早能接下一段的归一化时间。比它早按的点击会进缓冲，等到了这个点再生效。没配资产时返回 1（等于永远接不上，回退到"一击一停"）。</summary>
    public float ComboNextAt => normalAttack != null && normalAttack.IsValid ? normalAttack.ComboNextAt : 1f;

    /// <summary>刀身判定组件，供近战连招接口使用。</summary>
    public WeaponBlade Blade => weaponBlade;

    // 没配资产时的空表。用静态只读字段而不是每次 new 数组：属性每帧都可能被 runner 读，
    // 每次分配一个小数组纯属给 GC 添乱，而且空数组本来就是不可变的。
    private static readonly string[] EmptyClips = new string[0];
    private static readonly float[] EmptySheath = new float[0];

    #endregion

    #region 近战连招接口：IMeleeComboHost 的实现

    /// <summary>IMeleeComboHost 要求的 Animator。用显式接口实现（而不是 public Animator Animator），是为了避免属性名与类型名 Animator 在同一个类里重名 —— 那样类内部再写 Animator 就会产生歧义。对外仍然通过 GetAnimator 暴露同一个对象。</summary>
    Animator IMeleeComboHost.Animator => animator;

    /// <summary>播某一段连招动画。淡入时长由 MeleeComboRunner 传进来，它统一用 0.08 秒。包一层而不是让 runner 直接调 CrossFadeInFixedTime，是为了以后玩家和敌人想用不同淡入时长时只改这里，runner 一行不动。（参数 clip：Animator 里的状态名，必须一字不差；fadeTime：淡入时长（秒）。）</summary>
    public void PlayComboClip(string clip, float fadeTime)
    {
        // [攻击数据] 每段开播前把当前招式的判定窗口交给刀。
        // 放在这里而不是 Begin 里：连招中途可能换招式（以后接技能），每段都同步一次最省心。
        if (weaponBlade != null && normalAttack != null && normalAttack.IsValid)
        {
            weaponBlade.SetWindows(normalAttack.Windows);
            weaponBlade.SetFinisherAt(normalAttack.FinisherAt);   // 收刀锚点也跟着招式走
        }

        if (animator != null) animator.CrossFadeInFixedTime(clip, fadeTime);
        if (normalAttack != null)
        {
            PlayerAttackDefinition.SegmentAudio audio = normalAttack.GetSegmentAudio(clip);
            if (audio != null)
                CombatAudio.PlayDelayed(audio.swingSfx, transform.position, audio.swingSfxDelay);
        }
    }

    /// <summary>取走一次攻击请求。返回 true 表示这一帧确实有请求，并且已经消费掉。必须是"取走"语义：如果只返回 Buffered 而不消费，同一次点击会在连续多帧里都被读到，造成一次输入接两段。</summary>
    public bool TakeAttackRequest()
    {
        if (playerMove == null) return false;

        // 技能尾段的点击由 PlayerMove 暂存，只有进入普攻状态后才允许消费。
        if (IsCastingSkill())
        {
            playerMove.ConsumeAttack();
            return false;
        }

        if (!playerMove.AttackBuffered) return false;

        playerMove.ConsumeAttack();
        return true;
    }

    /// <summary>这一段有没有收刀追击伤害。
    /// <para>优先问攻击数据资产（每段一个开关，数据驱动）；没配资产时回退成老规则"只有最后一段有"，
    /// 这样不填资产的旧场景表现完全不变。</para>
    /// <param name="segment">段下标，从 0 开始，对应 <see cref="ComboClips"/>。</param>
    /// </summary>
    public bool HasFinisher(int segment)
    {
        return normalAttack != null && normalAttack.IsValid && normalAttack.HasFinisher(segment);
    }

    /// <summary>这一段收刀追击打多少伤害。0 = 不打。
    /// <para>数据只在 <see cref="normalAttack"/> 里，不再回退刀上的值 —— 收刀伤害属于招式，
    /// 不属于刀：同一把刀换一招，这一下该多疼由招式决定，否则两处数据迟早打架。</para>
    /// <param name="segment">段下标，从 0 开始。</param>
    /// </summary>
    public float GetFinisherDamage(int segment)
    {
        return normalAttack != null && normalAttack.IsValid ? normalAttack.GetFinisherDamage(segment) : 0f;
    }

    #endregion

    #region Awake：取组件、建状态对象

    /// <summary>初始化顺序：先取 CharacterController（缺了就直接禁用脚本），再建状态机与全部状态对象，最后找刀身判定。</summary>
    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        if (characterController == null)
        {
            Debug.LogError("Player 上没有 CharacterController", this);
            enabled = false;
            return;
        }

        EnsureAttackData();

        playerStateMachine = new PlayerStateMachine(this);
        jumpState = new PlayerJumpState(this);
        PlungeState = new PlayerPlungeState(this, normalAttack);
        fallState = new PlayerFallState(this);
        idleState = new PlayerIdleState(this);
        moveState = new PlayerMoveState(this);
        landState = new PlayerLandState(this);
        dodgeState = new PlayerDodgeState(this);
        RollState = new PlayerDodgeState(this, true);
        CounterState = new PlayerCounterState(this);
        attackState = new PlayerAttackState(this);
        deadState = new PlayerDeadState(this);
        skillState = new PlayerSkillState(this);
        dashSkillState = new PlayerDashSkillState(this);
        ultimateState = new PlayerUltimateState(this);
        hitState = new PlayerHitState(this);
        playerMove = GetComponent<PlayerMove>();
        if (playerMove != null) staminaArc = StaminaArc.Create();
        health = GetComponentInParent<Health>();
        energy = GetComponent<PlayerEnergy>();

        // 加上各技能状态里自己推的那几段）。动画不允许再自己写 transform。
        // 玩家用的模型 prefab（School_Katana_FullBody-Magica cloth2）默认勾着 Apply Root Motion，
        // 一旦播到带根位移的动画，Animator 每帧会把角色拉回根骨骼累积出来的位置，
        // 和 cc.Move 推出去的位置互相打架 —— 表现就是「冲刺过去后又瞬移回原点、然后反复冲」。
        // 放在代码里而不是只改 prefab，是为了以后换模型时不会再踩一次。
        if (animator != null) animator.applyRootMotion = false;

        SetWeaponVisible(false);

        weaponBlade = Katana != null ? Katana.GetComponentInChildren<WeaponBlade>(true) : null;
        if (weaponBlade == null)
        {
            Debug.LogWarning("Katana 上没有 WeaponBlade 组件，刀身判定不会生效", this);
        }
    }

    #endregion

private void Start()
    {
        if (weaponBlade != null) weaponBlade.PrepareCombat(normalAttack != null ? normalAttack.Windows : null);
        if (normalAttack != null)
        {
            VfxPool.QueueWarmup(normalAttack.CounterRune);
            VfxPool.QueueWarmup(normalAttack.plungeFx);
        }
        if (skillSlot != null) VfxPool.QueueWarmup(skillSlot.FxPrefab);
        if (dashSkillSlot != null)
        {
            VfxPool.QueueWarmup(dashSkillSlot.TrailFx);
            VfxPool.QueueWarmup(dashSkillSlot.BurstFx);
        }
        if (ultimateSlot != null && ultimateSlot.IsValid)
            StartCoroutine(ultimateState.Prepare(ultimateSlot));
    }

    #region 连招表：启动时校验

    /// <summary>启动时检查普通攻击数据是否就位。没配资产就报一条明确的错误，而不是让玩家按攻击键毫无反应 —— 静默失败是最难查的一类问题。</summary>
    private void EnsureAttackData()
    {
        if (normalAttack == null)
        {
            Debug.LogError(
                $"[{name}] 没有配置普通攻击数据（PlayerAttackDefinition）。" +
                "Assets 里右键 Create > Player > Attack Definition 建一个，拖到 Player 的 Normal Attack 字段上，否则攻击键不会有任何反应。",
                this);
            return;
        }

        if (!normalAttack.IsValid)
        {
            Debug.LogError(
                $"[{name}] 普通攻击数据 {normalAttack.name} 不完整：至少要有一个动画状态名。",
                this);
        }
    }

    #endregion

    #region Update：输入 → 物理 → 状态机

    /// <summary>每帧的三步固定顺序，不能调换： 1. 采集输入（只在这一处读键鼠，避免多个地方读同一次点击）； 2. 推进物理与位移（重力、唯一一次 Move）； 3. 算出该是哪个状态并交给状态机。</summary>
    private void Update()
    {
        // 弹反顿帧只冻结当前状态和位移，使用非缩放时间，因此冷却与反馈仍会继续计时。
        if (CombatFreeze.IsFrozen)
        {
            if (animator != null) animator.speed = 0f;
            return;
        }
        if (animator != null && animator.speed == 0f)
            animator.speed = 1f;

        // [死亡] 死了就只剩一件事：把 Dead 状态交给状态机，然后 return。
        // 这里刻意在 ReadInput 之前拦截 —— 死人不该再产生输入，否则会出现"尸体还能转向/还能缓冲一次攻击"。
        // 每帧都调 Tick(State.Dead) 是安全的：状态机看到"目标状态和当前一样"就不会重新 Enter。
        if (health.IsDead)
        {
            combatInput.Clear();
            playerStateMachine.Tick(State.Dead);
            return;
        }

        // 翻滚结束以动画第一遍播完为准，独立于 Dodge 位移的计时。
        State current = playerStateMachine.Current;
        // 技能前摇被打断后，立即解除技能的 walkOnly 输入锁，保证这一帧就能读到闪避键。
        if (health.Defense.CastInterrupted)
            playerMove.SetWalkOnly(false);
        playerMove.ReadInput();
        // 受击期间仍要保留闪避输入，后面的 DecideState 会让闪避抢占 Hit。
        // 其它攻击输入继续清掉，避免受击结束后误接一段普攻。
        bool dodgeDuringHit = playerMove.DodgePressed &&
            (health.Defense.IsStunned || health.Defense.CastInterrupted ||
             health.HitsTun || current == State.Hit);
        if ((health.Defense.IsStunned || health.Defense.CastInterrupted ||
             (health.HitsTun && !attackState.IsAttacking)) && !dodgeDuringHit)
        {
            combatInput.Clear();
            playerMove.ConsumeAttack();
        }
        else if ((current == State.Dodge || current == State.Roll) && playerMove.DodgePressed)
        {
            combatInput.CaptureDodge(Time.time, dodgeInputBufferTime, playerMove.ShiftPressed);
            playerMove.ConsumeAttack();
        }
        else combatInput.Capture(Time.time, skillInputBufferTime, current, playerMove.AttackPressed);

        // 同一状态连续进入需要先退出，才能重新执行 Enter 和体力检查。
        if (current == State.Dodge && !playerMove.IsDodging)
            playerStateMachine.ExitCurrent();
        bool canCancelCounter = false;
        if (current == State.Roll || current == State.DashAttack)
        {
            bool rolling = current == State.Roll;
            bool playing = PlayingOnce(rolling ? "Roll" : "Dash_Attack", out bool completed, out float remaining);
            // 进入窗口后直接走正常输入和状态选择，不能一直等到 normalizedTime >= 1。
            canCancelCounter = !rolling && playing && counterInputBufferTime > 0f &&
                               remaining <= counterInputBufferTime;
            bool canInterruptPerfectDodge = rolling && playing &&
                perfectDodgeInterruptWindow > 0f && remaining <= perfectDodgeInterruptWindow &&
                HasActionInputDuringRoll();
            if (canInterruptPerfectDodge)
            {
                // 提前结束翻滚只改变释放时机，不能取消完美闪避追击窗口。
                // 保留原目标并从此刻重新开始计时，左键仍会进入 Dash_Attack。
                counterUntil = Time.time + counterWindow;
                playerMove.StopDodge();
                playerStateMachine.ExitCurrent();
                current = State.Idle;
                playing = false;
            }
            if (playing && !canCancelCounter)
            {
                playerMove.TickPhysics(false);
                playerStateMachine.Tick(current);
                return;
            }
            if (!playing) playerStateMachine.ExitCurrent();
            if (rolling && completed)
            {
                counterUntil = Time.time + counterWindow;
            }
        }

        if ((current != State.Plunge || PlungeState.Finished) && !playerMove.IsDodging &&
            !IsCastingSkill() && !health.HitsTun)
            DispatchSkill(current);

        // 通常 Move 在物理之后才准备速度。追击结束这一帧先准备，避免原地停一帧。
        if (current == State.DashAttack && playerMove.HasMoveInput && !playerMove.DodgePressed &&
            !playerMove.AttackBuffered && !IsCastingSkill() && !health.HitsTun)
            playerMove.TickMove(turn: false);
        bool canJump = current != State.Plunge && current != State.Hit && !IsCastingSkill()
            && !health.HitsTun && !health.Defense.IsStunned && !playerMove.DodgePressed;
        playerMove.TickPhysics(canJump);
        State next = DecideState();
        if (canCancelCounter && (next == State.Idle || next == State.Land))
            next = State.DashAttack;
        playerStateMachine.Tick(next);
    }

    private bool HasActionInputDuringRoll()
    {
        return playerMove.AttackPressed || playerMove.AttackBuffered || playerMove.HasMoveInput ||
               playerMove.IsJumping || playerMove.DodgePressed;
    }

    #endregion

    private bool PlayingOnce(string stateName, out bool completed, out float remaining)
    {
        completed = false;
        remaining = float.PositiveInfinity;
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return false;
        AnimatorStateInfo state = animator.IsInTransition(0)
            ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
        if (!state.IsName(stateName)) return false;
        completed = state.normalizedTime >= 1f;
        if (animator.speed > 0f && state.length > 0f)
            remaining = (1f - state.normalizedTime) * state.length / animator.speed;
        return !completed;
    }

    private void LateUpdate()
    {
        if (staminaArc != null) staminaArc.Refresh(playerMove, playerStateMachine.Current);
    }

    private void OnDestroy()
    {
        if (staminaArc != null) staminaArc.Dispose();
        ultimateState?.Dispose();
    }

    private void OnDisable()
    {
        combatInput.Clear();
        if (playerMove != null) playerMove.ConsumeAttack();
        if (staminaArc != null) staminaArc.Hide();
        if (playerStateMachine == null) return;
        State current = playerStateMachine.Current;
        if (current == State.Attack || current == State.Dodge || current == State.Roll || current == State.DashAttack || current == State.Plunge
            || current == State.Skill || current == State.DashSkill || current == State.Ultimate)
            playerStateMachine.ExitCurrent();
        counterUntil = 0f;
        counterTarget = null;
    }

    #region SetWeaponVisible：显示或隐藏刀与刀鞘

    /// <summary>同时显示或隐藏刀与刀鞘。只在"拔出/收起"的时机调用，不是每帧调用 —— SetActive 会触发层级变更，有实际开销。（参数 visible：true 显示刀（攻击时拔刀）；false 隐藏刀（收刀、待机）。隐藏刀同时也就关掉了 WeaponBlade 所在物体，它的 OnDisable 会清掉残留的判定状态。）</summary>
    public void SetWeaponVisible(bool visible)
    {
        if (Katana != null) Katana.SetActive(visible);
        if(Sheath != null) Sheath.SetActive(visible);
    }

    #endregion

    #region 攻击自动转向设置

    // [自动转向] 三个参数的用途：半径决定"找多远"，角度决定"背后的目标要不要回头"，
    // 层遮罩决定"谁算敌人"。都放在 Controller 而不是 WeaponBlade 上，
    // 是因为"打谁"是角色的决策，不是刀的知识。

    /// <summary>自动转向的搜寻半径（米）。只在这个范围内找目标，超出就不转。</summary>
    [Tooltip("攻击时自动朝向敌人的搜寻半径（米），超出这个范围就不转。")]
    [SerializeField] private float autoFaceRadius = 6f;

    /// <summary>允许自动转向的最大角度（度）。180 = 背后也能转过来；90 = 只转侧前方，背后的目标不回头。</summary>
    [Tooltip("允许自动转向的最大角度（度）。180 = 背后也能转过来；90 = 只转侧前方。")]
    [Range(0f, 180f)]
    [SerializeField] private float autoFaceMaxAngle = 180f;

    /// <summary>算作敌人的层，默认 Enemy(6)。</summary>
    [Tooltip("算作敌人的层，默认 Enemy(6)。")]
    [SerializeField] private LayerMask autoFaceMask = 1 << 6;

    /// <summary>第一段普通攻击是否要先瞬移到敌人身前。</summary>
    [Tooltip("第一段普通攻击是否先瞬移到敌人身前。关掉就只转向、不位移。")]
    [SerializeField] private bool teleportOnFirstAttack = true;

    /// <summary>瞬移后停在离敌人多远的位置（米）。</summary>
    [Tooltip("瞬移后停在离敌人多远的位置（米）。只有当前距离比它更远才会瞬移。")]
    [Min(0.05f)]
    [SerializeField] private float teleportDistance = 0.5f;

    // [自动转向] 结果容器。长度 16 = 一次最多接住 16 个碰撞体；
    // 复用数组是为了不在攻击的高频路径上产生 GC 垃圾（每次 new 都要等 GC 来收）。
    /// <summary>OverlapSphereNonAlloc 的结果容器，长度 16 表示一次最多接住 16 个碰撞体。</summary>
    private readonly Collider[] autoFaceBuffer = new Collider[16];

    #endregion

    /// <summary>刀的对象。没在攻击时会整体隐藏；它身上挂着 <see cref="WeaponBlade"/>，挥砍判定靠它。</summary>
    [Tooltip("刀的对象。没在攻击时会整体隐藏；它身上挂着 WeaponBlade，挥砍判定靠它。")]
    [SerializeField] private GameObject Katana;
    /// <summary>刀鞘对象。与刀一起显示/隐藏，目前只是视觉物件，不参与判定。</summary>
    [Tooltip("刀鞘对象。与刀一起显示/隐藏，目前只是视觉物件，不参与判定。")]
    [SerializeField] private GameObject Sheath;
    /// <summary>玩家身上的 Animator，状态类通过这个引用切动画（读 <see cref="Animator"/>）。</summary>
    [Tooltip("玩家身上的 Animator，状态类通过它切动画。")]
    [SerializeField] private Animator animator;
    [Header("普通攻击")]
    [Tooltip("普通攻击的数据资产（Create > Player > Attack Definition）。段名、接段时机、收刀点、判定窗口、收刀伤害全在这里配。留空则玩家打不出连招，Awake 会报错。")]
    [SerializeField] private PlayerAttackDefinition normalAttack;

    [Header("技能")]
    [Tooltip("按 E 释放的技能数据（Create > Player > Skill Definition）。留空则按 E 没反应。")]
    [SerializeField] private SkillDefinition skillSlot;

    [Header("突刺技能")]
    [Tooltip("按 R 释放的突刺技能数据（Create > Player > Dash Skill Definition）。留空则按 R 没反应。")]
    [SerializeField] private DashSkillDefinition dashSkillSlot;

    [Header("大招")]
    [Tooltip("按 Q 释放的大招数据（Create > Player > Ultimate Definition）。留空则按 Q 没反应。")]
    [SerializeField] private UltimateDefinition ultimateSlot;

    [Tooltip("场景压暗组件（挂在带 Volume 的物体上）。留空则大招不压暗，其它演出照常。")]
    [SerializeField] private SceneDim sceneDim;

    /// <summary>大招期间亮起的灯（挂在玩家身上）。只在大招进行时 enabled，其余时间关着。</summary>
    [Tooltip("大招演出时启用的灯光组件。拖入场景中的 Light，留空则跳过该灯光效果。")]
    [SerializeField] private Light ultimateLight;


    #region Gizmos：技能伤害范围预览

    /// <summary>在 Scene 视图里画出当前技能的伤害判定区域，选中角色就能看到。
    /// <para>为什么值得画：技能判定是由 <see cref="SkillDefinition"/> 的 Shape / Radius / Range 三个数算出来的，
    /// 光看 Inspector 里的数字根本想象不出"打到多远、多宽"，调技能时基本靠盲试。画出来以后改一个数就能立刻看到区域变化。</para>
    /// <para>原点取「角色位置 + 技能资产里的 Hit Offset」，必须和 <see cref="PlayerSkillState.DealDamage"/> 里的
    /// origin 保持完全一致 —— 差一点就会让人以为判定范围和画面不符，从而去改本来正确的参数。</para>
    /// <para>只在编辑器里绘制：<see cref="Gizmos"/> 在打包后不产生任何渲染调用，不影响运行时性能。</para></summary>
    private void OnDrawGizmosSelected()
    {
#if UNITY_EDITOR
        DrawSkillGizmo();
        DrawDashSkillGizmo();
        if (normalAttack != null && normalAttack.showPlungePreview)
        {
            Color previous = Gizmos.color;
            Gizmos.color = new Color(1f, 0.58f, 0.1f);
            SkillHitPreview.DrawGroundRing(transform.position, normalAttack.plungeRadius, 48);
            Gizmos.color = previous;
        }
#endif
    }

    /// <summary>普通技能（E）的判定体积预览。画法在 <see cref="SkillHitPreview"/> 里，这里只负责"取哪些数"。</summary>
    private void DrawSkillGizmo()
    {
#if UNITY_EDITOR
        if (skillSlot == null || !skillSlot.IsValid || !skillSlot.ShowHitPreview) return;

        // 必须和 PlayerSkillState.DealDamage 里的算法一模一样，否则调偏移时会看到"圈和实际判定对不上"。
        Vector3 origin = SkillHitDetector.OriginOf(transform, skillSlot.HitOffset);

        SkillHitPreview.Draw(skillSlot.Shape, origin, transform.forward, transform.rotation,
                             skillSlot.Radius, skillSlot.Range);
#endif
    }

    /// <summary>突刺技能（R）的预览：黄圈 = 自动索敌半径，绿线 = 突刺距离。
    /// <para>绿线按"当前朝向"画，是概览用；真跑起来时方向由本脚本起手那一刻的自动索敌决定
    /// （有条目就转过去，没有就用这一帧的朝向），所以这条线不代表每次都会朝这里冲。</para></summary>
    private void DrawDashSkillGizmo()
    {
#if UNITY_EDITOR
        if (dashSkillSlot == null || !dashSkillSlot.IsValid || !dashSkillSlot.ShowHitPreview) return;

        Vector3 origin = transform.position;
        Vector3 forward = transform.forward;

        // 自动索敌范围
        Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        SkillHitPreview.DrawGroundRing(origin, dashSkillSlot.AutoLockRadius, 48);

        // 突刺距离与落点
        Gizmos.color = new Color(0.4f, 1f, 0.4f, 1f);
        Vector3 end = origin + forward * dashSkillSlot.DashDistance;
        Gizmos.DrawLine(origin + Vector3.up * 0.1f, end + Vector3.up * 0.1f);
        Gizmos.DrawWireSphere(end + Vector3.up * 0.1f, 0.25f);

        // 伤害判定体积：和 PlayerDashSkillState.ApplySegment 用的是同一组数（形状/半径/距离/偏移）
        Vector3 hitOrigin = SkillHitDetector.OriginOf(transform, dashSkillSlot.HitOffset);
        SkillHitPreview.Draw(dashSkillSlot.Shape, hitOrigin, forward, transform.rotation,
                             dashSkillSlot.Radius, dashSkillSlot.Range, false);
#endif
    }

    #endregion
}






