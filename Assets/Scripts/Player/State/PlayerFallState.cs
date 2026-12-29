using UnityEngine;

/// <summary>下落状态：不是跳出来的，而是从平台上走出去、或走下斜坡时短暂离地。和 PlayerJumpState 的区别只在语义上：这里代表"不是主动起跳的坠落"。两者播的是同一个 Animator 状态（Falling），因为动画本身不需要知道"你是怎么掉下去的"。</summary>
public class PlayerFallState : PlayerStateBase
{
    #region 运行时引用

    /// <summary>持有者，用来借 Animator 与移动组件。</summary>
    private PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造下落状态。此时不取组件，留到 Enter 再做。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerFallState(PlayerController controller)
    {
        this.controller = controller;
    }

    #endregion

    #region Enter：切到下落动画

    /// <summary>进入下落状态时播 Falling 动画。和 Jump 一样，这里原来的"进入 Fall"日志已删：站在平台上走边缘、下斜坡都会短暂离地切进 Fall，一局下来能刷几十行。</summary>
    public override void Enter()
    {
        anim = controller.GetAnimator;
        if (anim == null) return;

        anim.CrossFadeInFixedTime("Falling", 0.12f);
    }

    #endregion

    #region Exit：离开下落状态

    /// <summary>目前没有需要收尾的东西，留空占位。落地硬直的清理在 PlayerLandState 的 Exit 里做，不在这里。</summary>
    public override void Exit()
    {

    }

    #endregion

    #region Tick：下落期间继续处理水平移动与重力

    /// <summary>每帧让 TickMove 推进：重力累加、空中转向、以及唯一那次 CharacterController.Move。不调的话角色会悬在空中不动。</summary>
    public override void Tick()
    {
        controller.PlayerMove.TickMove();
    }

    #endregion
}
