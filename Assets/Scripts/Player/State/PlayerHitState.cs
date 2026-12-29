using UnityEngine;

/// <summary>玩家受击状态：被打中时打断当前动作、播一下受击动画，然后把控制权交回状态机。
/// <para>【它不是靠自己在 Tick 里计时结束的】。什么时候离开 Hit，完全由 PlayerController.DecideState 决定：
/// 它每帧读 <c>health.HitsTun</c>，僵直一过期就不再返回 <c>State.Hit</c>，状态机自然把人放回 Idle/Move。</para>
/// <para>所以这个类只做两件事：进状态时播动画、出状态时什么都不用收拾。僵直的"时长"归 Health（<c>stunDuration</c>），
/// "要不要僵直"归 Health（<c>tenacity</c>），这里不重复一套计时，避免两处各记一份、对不上。</para>
/// <para>为什么受击要单独一个状态、而不是在 Move 里插一段动画：受击要【打断当前一切动作】并且【不接受移动输入】，
/// 这是状态机能表达的东西；塞进 Move 里就得在每个动作里加"我正在挨打所以别动"的判断，越加越乱。</para></summary>
/// <remarks>[受击] 搜索这个标记可以找到本项目里受击相关的四处代码：本文件、<c>Health</c> 的僵直计时、
/// <c>PlayerController.DecideState</c> 的 Hit 分支、<c>PlayerStateMachine.ToState</c> 的 Hit 映射。</remarks>
public class PlayerHitState : PlayerStateBase
{
    private const float HitAnimationWindow = 0.25f;
    #region 运行时引用

    /// <summary>持有者，用来借 Animator 等组件。状态对象不挂 GameObject，所有组件都从持有者身上取。</summary>
    private PlayerController controller;

    /// <summary>玩家的 Animator，在 Enter 里取一次并缓存 —— 受击可能每几帧就来一次，没必要每次重新 GetComponent。</summary>
    private Animator anim;
    private float hitUntil;
    private bool active;

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造受击状态。此时不取组件，留到 Enter 再做：构造发生在 Awake，那时场景里的组件引用还不保证都就绪。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerHitState(PlayerController controller)
    {
        this.controller = controller;
    }

    public bool IsActive => active && Time.time < hitUntil;

    #endregion

    #region Enter：切到受击动画

    /// <summary>进入受击状态：立刻切到 Hit 动画，把正在播的攻击/移动动作打断。
    /// <para>用 <c>CrossFadeInFixedTime</c> 而不是 <c>Play</c>：前者按固定时长淡入，不受当前动作播到哪的影响；
    /// 受击是"必须立刻有反应"的动作，过渡时间被当前动画的剩余进度左右会显得迟钝。0.08 秒是"看得出是切换、但几乎无延迟"的值。</para>
    /// <para>注意这里【不判断当前在不在攻击】—— 该不该被打断由 DecideState 决定（挥砍中不给 Hit，收刀中给），
    /// 能进到这个方法，就说明上游已经同意打断了。</para></summary>
    public override void Enter()
    {
        active = true;
        // 技能前摇被打断只需要短暂播放 Hit 表现，不能复用普通受击僵直时长，
        // 否则 Inspector 里较大的 stunDuration 会再次把玩家锁住 1～2 秒。
        hitUntil = Time.time + HitAnimationWindow;
        // 受击切入后解除技能的 walkOnly，保证 Shift 能再次进入完美闪避判定。
        controller.PlayerMove?.SetWalkOnly(false);
        anim = controller.GetAnimator;
        if (anim == null) return;
        anim.CrossFadeInFixedTime("Hit", 0.08f);
    }

    #endregion

    #region Exit：离开受击状态

    /// <summary>离开受击状态：目前没有需要收尾的东西，留空占位。 以后如果在这里临时锁过输入、改过移动速度、或者压过动画层权重，都要在这里恢复 —— 状态的"进"和"出"必须成对，否则下一次进别的状态会带着上次的脏数据。</summary>
    public override void Exit()
    {
        active = false;
        hitUntil = 0f;
    }

    #endregion

    #region Tick：受击期间的每帧逻辑

    /// <summary>受击期间【故意什么都不做】。
    /// <para>为什么不在这里计时：僵直的剩余时间由 <c>Health.HitsTun</c> 自己算（截止时间戳），这里再记一个计时器就是两份真相，
    /// 迟早对不上（比如中途被再次命中、或者被 StopHitsTun 强制解控）。</para>
    /// <para>离开 Hit 的唯一途径是 DecideState 不再返回 State.Hit —— 也就是 <c>Health.HitsTun</c> 变 false。
    /// 这也是为什么这个状态不需要"播完动画再走"的逻辑：动画只是表现，时长由数据决定。</para></summary>
    public override void Tick()
    {
        // 受击窗口由 IsActive 提供给状态决策，避免在这里重复维护另一套计时。
    }

    #endregion
}
