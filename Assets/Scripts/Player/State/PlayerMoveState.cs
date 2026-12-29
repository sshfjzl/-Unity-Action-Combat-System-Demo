using UnityEngine;

/// <summary>地面移动状态：有移动输入且站在地面时停留在这里。它自己不做位移计算 —— 真正的"读方向、施加重力、推速度、调 Move" 全在 PlayerMove 里，这里只负责切动画和把跑/走速度喂给 Animator。判断"该不该离开 Move"也不在这里，那是 PlayerController.DecideState 的事。</summary>
public class PlayerMoveState : PlayerStateBase
{
    #region 运行时引用

    /// <summary>状态对象不是组件，拿不到 transform / GetComponent，需要什么一律从 controller 借。</summary>
    private readonly PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;

    /// <summary>喂给 Animator 的 Speed 参数：1 = 跑、0 = 走。目前是二值，将来要做加减速混合树时改成连续值即可。</summary>
    private float sValue;

    #endregion

    public PlayerMoveState(PlayerController controller)
    {
        this.controller = controller;
    }

    #region Enter：切到移动动画

    /// <summary>进入移动状态时播 Move 动画，淡入 0.1 秒。</summary>
    public override void Enter()
    {
        anim = controller.GetAnimator;
        if (anim == null)
        {
            Debug.LogError("PlayerController 的 Animator 字段没拖引用", controller);
            return;
        }
        anim.CrossFadeInFixedTime("Move", 0.1f);
    }

    #endregion

    #region Tick：推进移动并把速度喂给 Animator

    /// <summary>每帧调用 TickMove 做实际位移，然后把"是否在跑"翻译成 Animator 的 Speed 参数，驱动走/跑混合树。</summary>
    public override void Tick()
    {
        if (anim == null) return;

        controller.PlayerMove.ConsumeRunStamina();
        controller.PlayerMove.TickMove();

        if (controller.PlayerMove.IsRunning) sValue = 1f;
        else sValue = 0f;
        anim.SetFloat("Speed", sValue);
    }

    #endregion

    #region Exit：停掉移动

    /// <summary>离开移动状态时把水平速度清零。不清的话，切到 Idle 后角色还会带着上一帧的速度滑一段，看起来像"刹不住"。</summary>
    public override void Exit()
    {
        controller.PlayerMove.StopMove();
    }

    #endregion
}
