using UnityEngine;

/// <summary>落地硬直状态：站着落地时播一下落地动作，硬直走完再回 Idle。只在"落地瞬间没有移动输入"时才会进这个状态 —— 跑着落地会直接继续 Move，否则玩家会觉得"落地僵一下"。这个判断在 PlayerController.DecideState 里。硬直时长不由这个类计算，而是由 PlayerMove 里的 landTimer 管；这里只负责播动画和清理速度。</summary>
public class PlayerLandState : PlayerStateBase
{
    #region 运行时引用

    /// <summary>持有者，用来借 Animator 与移动组件。</summary>
    private readonly PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造落地状态。此时不取组件，留到 Enter 再做。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerLandState(PlayerController controller) { this.controller = controller; }

    #endregion

    #region Enter：清空中速度并播落地动画

    /// <summary>进入落地状态：先把空中的水平速度清零，再从动画开头播 Land。</summary>
    public override void Enter()
    {
        anim = controller.GetAnimator;
        if (anim == null) return;

        controller.PlayerMove.StopMove();

        anim.CrossFadeInFixedTime("Land", 0.06f);
    }

    #endregion

    #region Tick：不做任何推进

    /// <summary>空着是对的：硬直时长由 PlayerMove 的 landTimer 管，状态自己不计时、也不决定什么时候走 —— 什么时候离开由 DecideState 判断。</summary>
    public override void Tick()
    {
    }

    #endregion

    #region Exit：清掉剩余的落地硬直

    /// <summary>离开落地状态时取消剩余的硬直计时。两种情况都安全： ① 硬直自然走完 → landTimer 本来就是 0，无影响； ② 硬直期间被输入抢走（切到 Move）→ 清掉，避免松手后又弹回 Land 重播落地动画。</summary>
    public override void Exit()
    {
        controller.PlayerMove.CancelLanding();
    }

    #endregion
}
