using UnityEngine;

/// <summary>跳跃状态：从起跳开始、到落地为止的整个上升段。判定"在跳还是在下落"靠的是【来源】而不是速度：由 PlayerMove 记下的 IsJumping 标志决定。用速度分的话 Jump 只能活到最高点，落地前那半程就变成 Fall 了；用来源分，Jump 才能覆盖起跳到落地的全过程。注意它和 PlayerFallState 播的是同一个 Animator 状态（Falling），游戏状态分两个、动画共用一个，两者不需要一一对应。</summary>
public class PlayerJumpState : PlayerStateBase
{
    #region 运行时引用

    /// <summary>持有者，用来借 Animator 与移动组件。</summary>
    private readonly PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造跳跃状态。此时不取组件，留到 Enter 再做。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerJumpState(PlayerController controller)
    {
        this.controller = controller;
    }

    #endregion

    #region Enter：切到跳跃动画

    /// <summary>进入跳跃状态时播 Jump 动画。这里原来有一行 Debug.Log("进入 Jump")，已删：一次跳跃会走 Jump → Fall → Land 三个状态，进出日志一次就刷四行，而"现在是哪个状态" 看 Animator 面板的 Current State 一眼就有。真要临时看切换就加： Debug.Log($"进入 {nameof(PlayerJumpState)}", controller);</summary>
    public override void Enter()
    {
        anim = controller.GetAnimator;
        if (anim == null) return;      // 没 Animator 就只做逻辑，不播动画
        if (!controller.PlayerMove.AirJumpStarted) anim.CrossFadeInFixedTime("Jump", 0.08f, 0, 0f);
    }

    #endregion

    #region Tick：空中也要处理水平移动

    /// <summary>空中的每帧仍然要让 TickMove 推进：它负责重力累加、空中水平输入的转向、以及唯一那次 Move 调用。不调的话角色会在空中"定住"，重力也不生效。</summary>
    public override void Tick()
    {
        if (anim == null) return;
        if (controller.PlayerMove.AirJumpStarted)
            anim.CrossFadeInFixedTime("DoubleJump", 0.05f, 0, 0f);
        controller.PlayerMove.TickMove();
    }

    #endregion

    #region Exit：离开跳跃状态

    /// <summary>目前没有需要收尾的东西，留空占位。</summary>
    public override void Exit()
    {
    }

    #endregion
}
