using UnityEngine;

/// <summary>两种闪避共用位移与无敌。Dodge 由位移计时结束，Roll 由动画播完结束。</summary>
public class PlayerDodgeState : PlayerStateBase
{
    #region 运行时引用

    /// <summary>持有者，用来借 Animator 与移动组件。</summary>
    private readonly PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;
    private readonly bool roll;
    private bool wasInvulnerable;
    private bool active;
    private AnimatorCullingMode previousCulling;

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造闪避状态。此时不取组件，留到 Enter 再做。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerDodgeState(PlayerController controller, bool roll = false)
    {
        this.controller = controller;
        this.roll = roll;
    }

    #endregion

    #region Enter：启动位移、喂方向、切动画

    /// <summary>进入闪避：先启动位移计时，再把闪避方向写进 Animator 的混合树参数，最后切动画。三步的顺序有讲究，见下面每一段的说明。</summary>
    public override void Enter()
    {
        active = true;
        wasInvulnerable = controller.Health.Invulnerable;
        controller.Health.Invulnerable = true;
        if (controller.Health.Defense != null)
            controller.Health.Defense.BeginDodge(roll ? 0.35f : 0.45f, roll);
        if (roll && controller.Health.Defense.IsPerfectDodge)
            EnemyController.FreezeAllForSeconds(controller.PerfectDodgeFreezeDuration);
        controller.PlayerMove.StartDodge(controller.PlayerMove.InputDir, roll);

        anim = controller.GetAnimator;
        if (anim == null)
        {
            Debug.LogError("PlayerController 的 Animator 字段没拖引用", controller);
            return;
        }

        if (roll)
        {
            // Roll_F_0 是向前翻滚。先按原朝向算出闪避方向，再让模型朝位移方向翻滚。
            controller.transform.rotation = Quaternion.LookRotation(controller.PlayerMove.DodgeDirection);
            controller.PlayerMove.ConsumeAttack();
            previousCulling = anim.cullingMode;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.CrossFadeInFixedTime("Roll", 0.06f, 0, 0f);
            return;
        }

        Vector2 blend = controller.PlayerMove.DodgeBlend;
        anim.SetFloat("DodgeX", blend.x);   // 本地坐标系下的左右分量 -1~1
        anim.SetFloat("DodgeY", blend.y);   // 本地坐标系下的前后分量 -1~1

        anim.CrossFadeInFixedTime("Dodge", 0.06f);
    }

    #endregion

    #region Exit：停掉闪避位移

    /// <summary>离开闪避状态时停止位移推进，把速度交还给正常移动逻辑。不调的话闪避速度会一直挂着，角色离开状态后还会继续滑行。</summary>
    public override void Exit()
    {
        if (!active) return;
        active = false;
        if (roll && anim != null) anim.cullingMode = previousCulling;
        if (controller.Health != null) controller.Health.Invulnerable = wasInvulnerable;
        if (controller.Health != null && controller.Health.Defense != null)
            controller.Health.Defense.ClearDefense();
        controller.PlayerMove.StopDodge();
    }

    #endregion

    #region Tick：推进闪避位移

    /// <summary>每帧推进闪避位移。速度曲线（前段全速、后段降到 30%）在 TickDodge 内部处理，这里只负责驱动。</summary>
    public override void Tick()
    {
        controller.PlayerMove.TickDodge();
    }

    #endregion
}
