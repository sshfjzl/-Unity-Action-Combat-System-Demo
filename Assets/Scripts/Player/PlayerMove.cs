using UnityEngine;

/// <summary>玩家移动与物理的唯一出口：输入采集、重力、跳跃、闪避位移、以及全帧唯一一次 Move。为什么位移只在这里发生：CharacterController.Move 一帧调多次会让角色以数倍速度前进，而且每调一次都会重新做一次碰撞解算。所以约定是 "状态类只写速度（moveVector / moveY），施加位移永远只在 TickPhysics 里那一次"。输入也只在这里采集（ReadInput），状态类通过只读属性读取结果。这样"一次点击只能表达一个意思"，不会出现攻击状态和决策逻辑各读一遍同一次点击。</summary>
public class PlayerMove : MonoBehaviour
{
    [Header("移动音效")]
    [InspectorName("走路音效 / Walk Sfx")][Tooltip("走路时循环播放的脚步音效。留空则不播放。")][SerializeField] private AudioClip walkSfx;
    [InspectorName("跑步音效 / Run Sfx")][Tooltip("跑步时循环播放的脚步音效。留空则不播放。")][SerializeField] private AudioClip runSfx;
    [InspectorName("走路音效间隔 / Walk Sfx Interval")][Tooltip("走路脚步音效之间的间隔（秒）。")][SerializeField, Min(0.05f)] private float walkSfxInterval = 0.48f;
    [InspectorName("跑步音效间隔 / Run Sfx Interval")][Tooltip("跑步脚步音效之间的间隔（秒）。")][SerializeField, Min(0.05f)] private float runSfxInterval = 0.3f;
    [InspectorName("移动音效延迟 / Movement Sfx Delay")][Tooltip("脚步音效延迟，从每次脚步触发开始计时。")][SerializeField, Min(0f)] private float movementSfxDelay;
    private float movementSfxTimer;
    private bool movementSfxWasRunning;
    private CombatAudioPlayback movementSfxPlayback;
    [Header("体力")]
    [Tooltip("玩家开局体力和体力上限。右侧体力弧按当前体力占此值的比例填充。")]
    [Min(1f)] [SerializeField] private float maxStamina = 100f;
    [Header("体力消耗（闪避按次，奔跑按秒）")]
    [InspectorName("普通闪避（点/次）")]
    [Tooltip("单次普通闪避的体力消耗。连闪第二次和完美闪避分别使用下方各自的消耗。")]
    [Min(0f)] [SerializeField] private float dodgeStaminaCost = 20f;
    [InspectorName("第二闪（点/次）")]
    [Tooltip("连闪时第二次普通闪避只扣此值，不再加扣第一闪的费用。")]
    [Min(0f)] [SerializeField] private float consecutiveDodgeStaminaCost = 20f;
    [InspectorName("完美闪避（点/次）")]
    [Tooltip("触发完美闪避时的消耗，优先于连闪消耗。设为 0 可在体力耗尽时继续完美闪避。")]
    [Min(0f)] [SerializeField] private float perfectDodgeStaminaCost = 20f;
    [InspectorName("强闪最低比例")]
    [Tooltip("最低体力 = 本次消耗 × 比例。消耗 20、比例 0.5 时，剩 10 点即可闪避。体力不足全额时会扣至 0。")]
    [Range(0f, 1f)] [SerializeField] private float minimumDodgeCostRatio = 0.5f;
    [InspectorName("起跳（点/次）"), Tooltip("地面起跳或刚离开平台时消耗的体力，不足时无法起跳。")]
    [Min(0f), SerializeField] private float jumpStaminaCost = 10f;
    [InspectorName("二段跳（点/次）"), Tooltip("每次腾空最多追加一次空中跳跃，落地后重置。")]
    [Min(0f), SerializeField] private float doubleJumpStaminaCost = 15f;
    [InspectorName("下落攻击（点/次）"), Tooltip("空中按左键下劈时一次性扣除，落地命中不再扣费。")]
    [Min(0f), SerializeField] private float plungeStaminaCost = 15f;
    [InspectorName("奔跑（点/秒）")]
    [Tooltip("实际奔跑时每秒消耗的体力点数。体力耗尽后停止奔跑。")]
    [Min(0f)] [SerializeField] private float runStaminaPerSecond = 12f;
    [Header("体力恢复与连闪限制")]
    [Tooltip("满足恢复条件后每秒恢复的体力点数，设为 0 可停止自然恢复。")]
    [Min(0f)] [SerializeField] private float staminaRecoveryPerSecond = 18f;
    [Tooltip("从闪避开始计算的体力恢复延迟（秒）。闪避动作期间也不会恢复。")]
    [Min(0f)] [SerializeField] private float dodgeRecoveryDelay = 1f;
    [Tooltip("两次闪避起手间隔不超过此秒数时计为连闪。普通闪避最多连续两次。")]
    [Min(0f)] [SerializeField] private float consecutiveDodgeWindow = 0.5f;
    [Tooltip("连闪两次后，从第二次起手算起禁止再次普通闪避的时间（秒）。完美闪避可跳过此限制。")]
    [Min(0f)] [SerializeField] private float consecutiveDodgeCooldown = 1f;
    private int jumpsUsed;
    public bool AirJumpStarted { get; private set; }
    private bool plunging;
    private bool plungeWindup;
    public void ReleasePlunge() => plungeWindup = false;
    private float plungeSpeed;
    private float stamina;
    private float lastDodgeAt = -999f;
    private float staminaRecoveryBlockedUntil;
    private int consecutiveDodges;
    #region 配置项：移动与跳跃

    #endregion

    #region 运行时状态：组件与基础移动

    /// <summary>角色控制器，位移与 isGrounded 都靠它。</summary>
    private CharacterController player;

    /// <summary>当前是否处于跑步状态。由输入层打开（按下 Shift），松开方向键时关闭。</summary>
    private bool isRunning;

    /// <summary>是否被强制成"只能走路"（技能期间打开）：移动照样生效，但只能用 walk 速度，Shift 也不再触发奔跑与闪避。</summary>
    private bool walkOnly;

    /// <summary>物理是否被冻结（大招升空期间）：为 true 时 TickPhysics 整段跳过，不与大招状态抢位移。</summary>
    private bool isFrozen;

    /// <summary>土狼时间计时器：离开地面后还能起跳的宽限时间（秒）。落地时归零，离地后累加；小于 0.1 时允许起跳，走出平台边缘也不会"跳不起来"。</summary>
    private float coyoteTimer = 999f;

    /// <summary>跳跃输入缓冲计时器：按下空格后还能起跳的宽限时间（秒）。按下时归零，之后累加；小于 0.1 时允许起跳，落地前一瞬按空格也不会被吞。</summary>
    private float jumpBufferTimer = 999f;

    /// <summary>当前垂直速度（米/秒）。重力累减、起跳时直接赋正值、着地时压成 -2。</summary>
    private float moveY;

    /// <summary>当前水平速度大小（米/秒），由 TickMove 按走/跑决定。</summary>
    private float nowSpeed;

    /// <summary>当前水平速度向量。状态类写它，TickPhysics 用它施加位移。注意它是"速度"不是"位移"，乘 deltaTime 才是这一帧走多远。</summary>
    private Vector3 moveVector;

    /// <summary>上一帧的水平输入（-1/0/1）。用于 W+S 同时按时保持上一次的方向，避免归零。</summary>
    private float lastDirH;

    /// <summary>上一帧的垂直输入（-1/0/1），同 lastDirH。</summary>
    private float lastDirV;

    /// <summary>世界空间的移动方向（已归一化），由相机朝向换算而来。没有输入时为零向量，用 HasMoveInput 判断。</summary>
    private Vector3 inputDir;

    /// <summary>本次离地是不是"主动跳出来的"。 DecideState 靠它区分空中该进 Jump 还是 Fall —— 用速度分会把 Jump 截断在最高点。</summary>
    private bool isJumping;

    /// <summary>上一帧是否在地面。用来抓"刚从空中落到地面"的那一帧，单看 isGrounded 分不出"一直站着"和"刚落地"。</summary>
    private bool wasGrounded = true;

    /// <summary>本帧的地面判定结果。比 <c>CharacterController.isGrounded</c> 宽松：下坡/台阶边缘会补一次向下探针，
    /// 所以它能表达"脚下贴得足够近也算站着"。状态机判 Jump/Fall 一律读这个，不直接读 CharacterController。</summary>
    private bool grounded = true;

    #endregion

    #region 运行时状态：落地硬直

    /// <summary>剩余落地硬直时间（秒）。> 0 时 IsLanding 为真。</summary>
    private float landTimer;

    /// <summary>落地硬直时长（秒）。 1.8 秒的落地动画不代表人要僵 1.8 秒：动画靠 Animator 里 Land state 的 Speed 加速播完（建议 6 → 1.82/6 ≈ 0.30 秒），代码只锁这么点时间，两个数字要对得上。</summary>
    private float LandDuration = 0.3f;

    #endregion

    #region 运行时状态：闪避

    /// <summary>剩余闪避时间（秒）。> 0 即处于闪避中。</summary>
    private float dodgeTimer;

    /// <summary>闪避方向（世界空间、已归一化）。没有输入时退化为角色背后。</summary>
    private Vector3 dodgeDir;

    /// <summary>本帧是否刚按下闪避键。只 true 一帧，DecideState 靠它决定"要不要进闪避"。它只是个"意图"，真正启动闪避的是 PlayerDodgeState.Enter，这样闪避只可能从状态机里进去，不会被输入层偷偷重开。</summary>
    private bool dodgePressed;

    #endregion

    #region 运行时状态：攻击缓冲

    /// <summary>攻击缓冲剩余时间（秒）。> 0 表示有一次还没被消费的攻击请求。</summary>
    private float attackBuffer;

    #endregion

    #region 只读属性：状态机决策用

    /// <summary>是否处于闪避中（闪避计时未结束）。</summary>
    public bool IsDodging => dodgeTimer > 0f;
    public Vector3 DodgeDirection => dodgeDir;
    public bool ShiftPressed { get; private set; }
    public bool AttackPressed { get; private set; }

    /// <summary>是否刚按下闪避键（仅按下那一帧为真）。DecideState 用它放行进入闪避。</summary>
    public bool DodgePressed => dodgePressed;

    /// <summary>缓冲里是否有待消费的攻击请求。DecideState 用它决定要不要进攻击。</summary>
    public bool AttackBuffered => attackBuffer > 0f;

    #endregion

    #region ConsumeAttack：消费掉一次攻击请求

    /// <summary>把攻击缓冲清零，表示这次请求已经被某个状态用掉了。谁用谁清，避免同一份输入被两个状态各读一次。</summary>
    public void ConsumeAttack()
    {
        attackBuffer = 0f;
    }

    #endregion

    #region 只读属性：闪避方向与移动状态

    /// <summary>给 Animator 的 BlendTree 用的闪避方向，x = 右、y = 前。注意这是【角色本地空间】，不是世界空间 —— 树里的样本就是按这个摆的。用世界方向直接喂进去，角色一转朝向你就会发现"按左闪却往右滚"。</summary>
    public Vector2 DodgeBlend { get; private set; }

    /// <summary>当前的世界空间移动方向（已归一化，无输入时为零向量）。</summary>
    public Vector3 InputDir => inputDir;

    /// <summary>本次离地是否由主动起跳造成。DecideState 用它区分 Jump 与 Fall。</summary>
    public bool IsJumping => isJumping;

    /// <summary>是否处于落地硬直中。DecideState 用它决定要不要进 Land。</summary>
    public bool IsLanding => landTimer > 0f;

    /// <summary>当前是否在跑步（影响速度选择与 Animator 的 Speed 参数）。</summary>
    public bool IsRunning => isRunning;

    /// <summary>本帧是否站在地面上（含下坡贴地补判）。状态机判 Jump / Fall 只认这个，
    /// 不要再直接读 <c>CharacterController.isGrounded</c> —— 那个在下坡时会闪 false。</summary>
    public bool IsGrounded => grounded;

    /// <summary>开关"只能走路"模式。调用方：<see cref="PlayerSkillState"/> 的 Enter / Exit。
    /// <para>参数 value：true = 只能走路（速度锁 walk、Shift 不再触发奔跑与闪避）。</para></summary>
    public void SetWalkOnly(bool value)
    {
        walkOnly = value;
        if (value) isRunning = false;   // 进技能先摘掉奔跑标记，否则退出技能时会带着 run 速度起步
    }

    /// <summary>冻结/解冻物理推进。调用方：<see cref="PlayerUltimateState"/> 的 Enter / Cleanup。
    /// <para>为什么需要它而不是只用 <see cref="SetWalkOnly"/>：大招要"原地升空再落下"，
    /// 玩家自己也得停在半空。只锁走路的话重力照常施加，每帧都会被拽回地面，
    /// 表现就是"人一直在原地抖"。冻结期间 <see cref="TickPhysics"/> 整段跳过，
    /// 位移与重力都由大招状态自己接管。</para></summary>
    /// <param name="value">true = 停止一切物理推进（含重力）；false = 恢复正常。</param>
    public void SetFrozen(bool value)
    {
        isFrozen = value;
        if (value)
        {
            moveVector = Vector3.zero;
            moveY = 0f;
            isRunning = false;
        }
    }

    /// <summary>跳跃缓冲的剩余时间，供需要自定义跳跃判定的地方查询。</summary>
    public float JumpBufferTimer => jumpBufferTimer;

    /// <summary>土狼时间的剩余时间，供需要自定义跳跃判定的地方查询。</summary>
    public float CoyoteTimer => coyoteTimer;

    /// <summary>当前垂直速度。负值表示正在下落，可用于做落地伤害或跳跃高度判断。</summary>
    public float MoveY => moveY;

    /// <summary>本帧是否有移动输入。用平方长度判断而不是 == Vector3.zero：浮点比较不可靠，且归一化后的零向量可能带极小误差。</summary>
    public bool HasMoveInput => inputDir.sqrMagnitude > 0.01f;
    public float MaxStamina => maxStamina;
    public float CurrentStamina => stamina;
    public bool CanRecoverStamina => grounded && !plunging && !IsDodging && Time.time >= staminaRecoveryBlockedUntil &&
                                    !(isRunning && HasMoveInput);

    #endregion

    /// <summary>缓存 CharacterController 引用，后面的物理推进都靠它。</summary>
    private void Start()
    {
        player = GetComponent<CharacterController>();
        stamina = maxStamina;
    }

    #region TickPhysics：落地检测 → 重力 → 起跳 → 施加位移

    /// <summary>每帧的物理主流程，由 PlayerController.Update 调用一次。内部顺序不能调换，每一步都依赖上一步的结果。</summary>
    public void TickPhysics(bool allowJump = true)
    {
        // 被大招冻结：位移与重力全交给 PlayerUltimateState（升空/下降），这里一帧都不动。
        AirJumpStarted = false;
        if (isFrozen) return;

        // 地面判定（唯一入口）：CharacterController.isGrounded 在下坡、台阶边缘、贴着斜面滑行时
        // 会闪 false 一两帧，DecideState 看到 false 就判"坠落"→ 播 Fall，于是跑下坡会抽风。
        // 这里补一次向下的 SphereCast：只要脚下 groundStickDistance 内有地面，就一律算站着。
        // 起跳上升途中（isJumping 且 moveY > 0）不做补判，否则刚离地就被按回去，跳不起来。
        bool g = player.isGrounded;
        if (!g && !isJumping && !plunging && moveY <= 0f)
        {
            // 用 center/height 反推脚底，不假设 transform.position 就在脚上（CharacterController 的 center 可能不为零）。
            Vector3 feet = transform.position + player.center - Vector3.up * (player.height * 0.5f);
            Vector3 origin = feet + Vector3.up * player.radius;
            g = Physics.SphereCast(origin, player.radius * 0.8f, Vector3.down, out _,
                                   groundStickDistance + 0.05f, groundMask, QueryTriggerInteraction.Ignore);
        }
        grounded = g;
        if (g) jumpsUsed = 0;

        if (g && !wasGrounded)
        {
            bool wasJumping = isJumping;
            isJumping = false;

            if (wasJumping || moveY < -2.5f)
            {
                landTimer = LandDuration;
            }
        }
        wasGrounded = g;

        if (landTimer > 0f) landTimer -= Time.deltaTime;

        if (g) coyoteTimer = 0f;
        else coyoteTimer += Time.deltaTime;
        if (!allowJump || plunging) jumpBufferTimer = 999f;
        else if (Input.GetKeyDown(KeyCode.Space)) jumpBufferTimer = 0f;
        else jumpBufferTimer += Time.deltaTime;

        moveY -= gravity * Time.deltaTime;
        if (g) moveY = -2f;   // 贴地：给一个向下的速度把胶囊压回坡面，不然下坡会一跳一跳

        if (jumpBufferTimer < 0.1f && !IsDodging && !plunging)
        {
            bool first = jumpsUsed == 0 && coyoteTimer < 0.1f;
            bool second = !g && !first && jumpsUsed < 2 && doubleJumpSpeed > 0f;
            jumpBufferTimer = 999f;
            if ((first || second) && SpendAirStamina(first ? jumpStaminaCost : doubleJumpStaminaCost))
            {
                jumpsUsed = first ? 1 : 2;
                AirJumpStarted = second;
                moveY = first ? jumpSpeed : doubleJumpSpeed;
                isJumping = true;
                grounded = wasGrounded = false;
                landTimer = 0f;
                coyoteTimer = 999f;
            }
        }

        if (plunging && !g) moveY = plungeWindup ? 0f : -plungeSpeed;
        CollisionFlags flags = player.Move((moveVector + Vector3.up * moveY) * Time.deltaTime);
        if ((flags & CollisionFlags.Above) != 0 && moveY > 0f) moveY = 0f;
        if (plunging && (flags & CollisionFlags.Below) != 0) grounded = true;
    }

    private bool SpendAirStamina(float cost)
    {
        if (stamina < cost) return false;
        stamina -= cost;
        if (stamina <= 0f) isRunning = false;
        return true;
    }

    public bool TryBeginPlunge(float speed)
    {
        if (grounded || plunging || !SpendAirStamina(plungeStaminaCost)) return false;
        plunging = true;
        plungeWindup = true;
        moveY = 0f;
        plungeSpeed = speed;
        jumpBufferTimer = 999f;
        StopMove();
        return true;
    }

    public void EndPlunge()
    {
        plunging = false;
        plungeWindup = false;
        CancelLanding();
    }

    #endregion

    #region TickMove：算水平速度与转向（不施加位移）

    /// <summary>计算本帧的水平速度与朝向，只在 Move / Jump / Fall 三个状态的 Tick 里调用。它只算"水平速度多快"，不施加位移 —— 施加永远在 TickPhysics 里那一次。</summary>
    public void TickMove(bool turn = true)
    {
        nowSpeed = (isRunning && !walkOnly) ? runSpeed : moveSpeed;

        if (!HasMoveInput)
        {
            moveVector = Vector3.zero;
            return;
        }

        if (turn)
        {
            Quaternion rot = Quaternion.LookRotation(inputDir);
            transform.rotation = Quaternion.Slerp(transform.rotation, rot, rotateSpeed * Time.deltaTime);
        }

        float dot = Vector3.Dot(transform.forward, inputDir);
        float turnFactor = Mathf.Lerp(0.15f, 1f, Mathf.InverseLerp(-1f, 0.7f, dot));
        moveVector = inputDir * nowSpeed * turnFactor;
        TickMovementSfx();
    }

    /// <summary>只算位移、<b>不改朝向</b>。技能期间当走位用：朝向交给鼠标（见 <see cref="FaceCameraYaw"/>），
    /// 所以这里既不做 Slerp 转向，也不套 turnFactor —— 那个减速是按"朝向与输入方向的夹角"算的，
    /// 侧移/后退时夹角接近 180°，会把速度压到 15%，而技能期间是平移射击的手感，不该被压。</summary>
    public void TickMoveNoTurn()
    {
        nowSpeed = (isRunning && !walkOnly) ? runSpeed : moveSpeed;
        moveVector = HasMoveInput ? inputDir * nowSpeed : Vector3.zero;
        TickMovementSfx();
    }

    private void TickMovementSfx()
    {
        if (!HasMoveInput || IsDodging || walkOnly)
        {
            movementSfxTimer = 0f;
            StopMovementSfx();
            return;
        }

        AudioClip clip = isRunning ? runSfx : walkSfx;
        float interval = Mathf.Max(0.05f, isRunning ? runSfxInterval : walkSfxInterval);
        if (movementSfxWasRunning != isRunning)
        {
            movementSfxTimer = 0f;
            StopMovementSfx();
        }
        movementSfxWasRunning = isRunning;
        movementSfxTimer -= Time.deltaTime;
        if (clip != null && movementSfxTimer <= 0f)
        {
            StopMovementSfx();
            movementSfxPlayback = CombatAudio.PlayDelayed(clip, transform.position, movementSfxDelay);
            movementSfxTimer = interval;
        }
    }

    public void StopMovementSfx()
    {
        movementSfxPlayback?.Stop();
        movementSfxPlayback = null;
    }

    /// <summary>把角色朝向立刻对齐相机的水平朝向 —— 也就是"鼠标当前控制的方向"。
    /// <para>技能期间每帧调用：鼠标转到哪，人就转到哪，和位移方向完全解耦。</para>
    /// <para>没有相机引用或相机垂直向下时直接跳过，避免算出零向量让 LookRotation 报警。</para></summary>
    public void FaceCameraYaw()
    {
        if (mainCamera == null) return;

        Vector3 forward = Vector3.ProjectOnPlane(mainCamera.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f) return;

        transform.rotation = Quaternion.LookRotation(forward.normalized);
    }

    #endregion

    #region StopMove：停住水平移动

    /// <summary>把水平速度清零。由 PlayerMoveState.Exit / PlayerLandState.Enter 调用。不清的话，离开移动状态后 moveVector 会保留上一帧的值，角色继续往前飘。</summary>
    public void StopMove()
    {
        moveVector = Vector3.zero;
        StopMovementSfx();
    }

    #endregion

    #region CancelLanding：取消剩余的落地硬直

    /// <summary>把落地硬直计时清零。由 PlayerLandState.Exit 调用。用途：落地硬直期间玩家按了方向键，状态被输入抢走切到 Move，这时如果不清 landTimer，松手后 IsLanding 还是 true，会再进一次 Land、把落地动画重播一遍，看起来像"落地抽搐两次"。</summary>
    public void CancelLanding()
    {
        landTimer = 0f;
    }

    #endregion

    #region ReadAxis：把"按下/没按"翻译成 -1 / 0 / 1

    /// <summary>单轴输入读取。同时按下正负两个方向时保持上一次的值，避免 W+S 同按导致方向瞬间归零、角色原地卡住。（参数 positive：正方向键是否按住（右 / 上）；negative：负方向键是否按住（左 / 下）；lastValue：上一次的输出值，两个方向同时按下时原样返回它。）</summary>
    public float ReadAxis(bool positive,  bool negative, float lastValue)
    {
        if( positive && negative) return lastValue;   // 同时按住，维持上一次的方向
        if (positive) return 1f;
        if (negative) return -1f;
        return 0f;
    }

    #endregion

    #region ReadInput：采集全部输入（每帧一次）

    /// <summary>采集闪避、跑步、攻击、方向四类输入，并把方向换算成"相机相对"的世界方向。每帧由 PlayerController.Update 调用一次，全工程只有这一处读键鼠。</summary>
    public void ReadInput()
    {

        ShiftPressed = !walkOnly && (Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift));
        dodgePressed = ShiftPressed || (!walkOnly && Input.GetMouseButtonDown(1));
        if (dodgePressed) isRunning = true;

        AttackPressed = Input.GetMouseButtonDown(0);
        if (AttackPressed) attackBuffer = attackBufferTime;
        else if (attackBuffer > 0f) attackBuffer -= Time.deltaTime;

        bool up = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
        bool down = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);
        bool rightM = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool leftM = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);

        lastDirH = ReadAxis(rightM, leftM, lastDirH);
        lastDirV = ReadAxis(up, down, lastDirV);

        if (lastDirH == 0f && lastDirV == 0f) isRunning = false;

        if (CanRecoverStamina)
            stamina = Mathf.MoveTowards(stamina, maxStamina, staminaRecoveryPerSecond * Time.deltaTime);

        if (stamina <= 0f)
            isRunning = false;

        if (mainCamera == null)
        {
            inputDir = Vector3.zero;
            return;
        }

        Vector3 forward = Vector3.ProjectOnPlane(mainCamera.forward, Vector3.up).normalized;
        Vector3 right = Vector3.ProjectOnPlane(mainCamera.right, Vector3.up).normalized;
        inputDir = (right * lastDirH + forward * lastDirV).normalized;
    }

    #endregion

    // 由 Move 状态调用，防止按下 Shift 进入闪避时再扣一次奔跑费用。
    public void ConsumeRunStamina()
    {
        if (!isRunning || walkOnly || !HasMoveInput || IsDodging) return;
        stamina = Mathf.MoveTowards(stamina, 0f, runStaminaPerSecond * Time.deltaTime);
        if (stamina <= 0f) isRunning = false;
    }

    #region TickDodge：推进闪避位移

    /// <summary>每帧推进闪避位移。速度曲线是"前段全速、后段降到 30%"，让闪避看起来是"窜出去然后收住"，而不是匀速平移。</summary>
    public void TickDodge()
    {
        if (dodgeTimer <= 0f) { moveVector = Vector3.zero; return; }
        dodgeTimer -= Time.deltaTime;

        float t = dodgeTimer / dodgeNeedTime;   // 剩余比例 1 → 0
        float scale = Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(t * 2f));
        moveVector = dodgeDir * dodgeSpeed * scale;
    }

    #endregion

    #region StartDodge：启动闪避并算出动画方向

    /// <summary>启动闪避：记录方向、重置闪避计时，并把世界方向换算成角色本地的混合树参数。（参数 dir：期望的闪避方向（世界空间）。传零向量表示"没有输入"，此时退化为朝角色背后闪（-transform.forward）。）</summary>
    public void StartDodge(Vector3 dir, bool perfect = false)
    {
        if (!CanDodge(perfect)) return;
        float now = Time.time;
        // 体力达到完整消耗时正常扣除。达到半次消耗时允许强制闪避并清空体力。
        stamina = Mathf.Max(0f, stamina - DodgeCost(perfect));
        if (stamina <= 0f) isRunning = false;
        staminaRecoveryBlockedUntil = now + dodgeRecoveryDelay;
        consecutiveDodges = now - lastDodgeAt <= consecutiveDodgeWindow ? consecutiveDodges + 1 : 1;
        lastDodgeAt = now;
        dodgeDir = dir.sqrMagnitude > 0.01f ? dir.normalized : -transform.forward;
        dodgeTimer = dodgeNeedTime;

        Vector3 local = transform.InverseTransformDirection(dodgeDir);
        DodgeBlend = new Vector2(local.x, local.z);   // z 是本地前后，对应混合树的 y 轴

        StopMove();   // 清掉当前水平速度，闪避速度完全由 TickDodge 提供
    }

    private float DodgeCost(bool perfect)
    {
        if (perfect) return perfectDodgeStaminaCost;
        return Time.time - lastDodgeAt <= consecutiveDodgeWindow
            ? consecutiveDodgeStaminaCost : dodgeStaminaCost;
    }

    public bool CanDodge(bool perfect = false)
    {
        if (stamina < DodgeCost(perfect) * minimumDodgeCostRatio) return false;
        if (perfect) return true;
        if (consecutiveDodges >= 2 && Time.time < lastDodgeAt + consecutiveDodgeCooldown)
            return false;
        return true;
    }

    #endregion

    #region StopDodge：强制结束闪避

    /// <summary>立即结束闪避并把速度清零。由 PlayerDodgeState.Exit 调用。为什么需要：dodgeTimer 只在 TickDodge 里递减，而 TickDodge 只有 Dodge 状态才调。万一闪避途中掉下平台，状态被 Fall 抢走，计时器就冻在半路，落地后 IsDodging 还是 true，会莫名其妙再闪一次。</summary>
    public void StopDodge()
    {
        dodgeTimer = 0f;
        moveVector = Vector3.zero;
    }

    #endregion

    /// <summary>攻击输入缓冲时长（秒），默认 0.15。 为什么要缓冲：闪避的 0.45 秒里 DecideState 一直返回 Dodge， 这期间点左键根本没有状态去接，玩家会觉得"我明明点了"。 缓冲让它等闪避一结束就自动接上。 记在 PlayerMove 里而不是状态里：输入只在一个地方采，状态只负责消费。 调到 0.1 可以让"落地瞬间自动挥刀"这种附带行为明显收敛。</summary>
    [Tooltip("攻击输入缓冲时长（秒），默认 0.15。 为什么要缓冲：闪避的 0.45 秒里 DecideState 一直返回 Dodge， 这期间点左键根本没有状态去接，玩家会觉得＂我明明点了＂。 缓冲让它等闪避一结束就自动接上。 记在 PlayerMove 里而不是状态里：输入只在一个地方采，状态只负责消费。 调到 0.1 可以让＂落地瞬间自动挥刀＂这种附带行为明显收敛。")]
    [SerializeField] private float attackBufferTime = 0.15f;
    /// <summary>闪避总时长（秒）。这段时间内状态机会一直把玩家锁在 Dodge 状态。</summary>
    [Tooltip("闪避总时长（秒）。这段时间内状态机会一直把玩家锁在 Dodge 状态。")]
    [SerializeField] private float dodgeNeedTime = 0.45f;
    /// <summary>闪避期间的水平速度（米/秒），通常明显高于跑步速度，才有"窜出去"的感觉。</summary>
    [Tooltip("闪避期间的水平速度（米/秒），通常明显高于跑步速度，才有＂窜出去＂的感觉。")]
    [SerializeField] private float dodgeSpeed = 9f;
    /// <summary>重力加速度（米/秒²）。越大下落越"实"，越小越飘。</summary>
    [Tooltip("重力加速度（米/秒²）。越大下落越＂实＂，越小越飘。")]
    [SerializeField] private float gravity = 10f;
    /// <summary>起跳瞬间赋给垂直速度的初值（米/秒）。跳多高由它和重力共同决定。</summary>
    [Tooltip("起跳瞬间赋给垂直速度的初值（米/秒）。跳多高由它和重力共同决定。")]
    [SerializeField] private float jumpSpeed = 3f;
    [Tooltip("二段跳重设的竖直速度（米/秒）。设为 0 关闭二段跳。")]
    [Min(0f), SerializeField] private float doubleJumpSpeed = 5f;
    /// <summary>下坡贴地判定的距离（米）。脚下这么近有地面就算"站着"，用来盖掉 CharacterController.isGrounded 的抖动。</summary>
    [Tooltip("下坡贴地判定的距离（米）。脚下这么近有地面就算站着，避免跑下坡被误判成坠落播 Fall。")]
    [SerializeField] private float groundStickDistance = 0.35f;
    /// <summary>贴地探针检测的层。地面（Plane / 地形 / 坡）必须在这几层里，否则下坡照样会判成坠落。</summary>
    [Tooltip("贴地探针检测的层。地面（Plane / 地形 / 坡）必须在这几层里。")]
    [SerializeField] private LayerMask groundMask = ~0;
    /// <summary>主相机。移动方向是"相机相对"的：按 W 永远朝屏幕里走，而不是朝世界的 +Z。 留空会导致恒为零，角色无法移动。</summary>
    [Tooltip("主相机。移动方向是＂相机相对＂的：按 W 永远朝屏幕里走，而不是朝世界的 +Z。 留空会导致 恒为零，角色无法移动。")]
    [SerializeField] private Transform mainCamera;
    /// <summary>走路速度（米/秒），未处于跑步状态时的水平速度。</summary>
    [Tooltip("走路速度（米/秒），未处于跑步状态时的水平速度。")]
    [SerializeField] private float moveSpeed = 3f;
    /// <summary>转身插值速度。越大转得越快，10 大约是 0.2 秒转完 180 度。</summary>
    [Tooltip("转身插值速度。越大转得越快，10 大约是 0.2 秒转完 180 度。")]
    [SerializeField] private float rotateSpeed = 10f;
    /// <summary>跑步速度（米/秒）。按一下 Shift 后一直保持，松开方向键才回到走路。</summary>
    [Tooltip("跑步速度（米/秒）。按一下 Shift 后一直保持，松开方向键才回到走路。")]
    [SerializeField] private float runSpeed = 6f;

}
