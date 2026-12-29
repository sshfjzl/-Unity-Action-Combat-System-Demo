using UnityEngine;

/// <summary>攻击状态：停下 → 转身 → 到点出手 → 间隔，循环。这个类只做三件事：把生命周期的三个入口转给 MagicComboRunner、每帧让角色面向目标、以及不再自己持有任何组件引用。节奏、"该不该放"的全部判断都在 runner 里，和玩家法师共用同一份。刻意不主动切状态：什么时候开始、什么时候收尾，由行为树的交战节点（EnemyAttackTargetAction）决定。少一个反向依赖，以后加"受击打断攻击"时不用动这个文件。</summary>
public class EnemyAttackState
{
    /// <summary>持有者。这里只用来调 FaceTarget —— 发弹、播动画、读目标全部经 IMagicComboHost 走，不走这个字段。</summary>
    private readonly EnemyController controller;

    /// <summary>远程攻击的节奏执行器。</summary>
    private readonly MagicComboRunner runner;

    /// <summary>是否仍在攻击流程中。供交战节点判断"整套动作还在演"，演出完毕之前不重复进入。</summary>
    public bool IsAttacking => runner.IsAttacking;

    /// <summary>[BT] 累计出手次数，供行为树判断一轮是否打完（用差值与动作表长度比较）。</summary>
    public int CastCount => runner.CastCount;

    /// <summary>[BT] 当前段的下标，行为树用它去查这一段的弹道是直线还是锁定型。</summary>
    public int CurrentSegment => runner.CurrentSegment;

    /// <summary>构造攻击状态。同时充当 IMagicComboHost， runner 需要的动画、动作表、目标、发弹能力全部由它提供。（参数 controller：敌人总控，同时实现 IMagicComboHost。）</summary>
    public EnemyAttackState(EnemyController controller)
    {
        this.controller = controller;
        runner = new MagicComboRunner(controller);
    }

    /// <summary>进入攻击：站定、显示法杖、清计时、播第一个动作。不生成弹。</summary>
    public void Enter()
    {
        controller.StopMove();

        runner.Begin();
    }

    /// <summary>离开攻击：收起法杖、清标志。</summary>
    public void Exit()
    {
        runner.End();
    }

    /// <summary>每帧推进。先转向再跑节奏 —— 顺序有讲究： runner 到点时会问"朝向对准了吗"，转向前置到同一帧里才不会被判成没对准。</summary>
    public void Tick()
    {
        if (controller.IsStunned)
        {
            Exit();
            return;
        }
        controller.FaceTarget(controller.Target);

        runner.Tick();
    }
}
