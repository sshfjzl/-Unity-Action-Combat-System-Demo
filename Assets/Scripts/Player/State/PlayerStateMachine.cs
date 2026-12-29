using UnityEngine;

/// <summary>玩家状态机。只干一件事：【什么时候换人】。它不知道"为什么"要换（那是 PlayerController.DecideState 的职责），也不知道换过去以后要做什么（那是各状态 Tick 的职责）。这种"只做调度、不做决策、不做行为"的划分，是为了让三处改动互不影响。</summary>
public class PlayerStateMachine
{
    #region 运行时状态

    /// <summary>持有者，用来向它借各种状态对象（controller.PlayerIdleState 等） 以及报错时定位物体。</summary>
    private readonly PlayerController controller;

    /// <summary>当前正在跑的状态对象，为 null 表示还没启动过。</summary>
    private PlayerStateBase currentState;

    /// <summary>当前状态的枚举值。单独记一份是为了做"目标 == 当前"的比对 —— 拿对象比也行，但枚举比引用更直观，也方便打日志。</summary>
    private State current;

    /// <summary>当前状态的只读快照。诊断日志用它回答"这一帧是谁在动角色"。</summary>
    public State Current => current;

    public void ExitCurrent()
    {
        currentState?.Exit();
        currentState = null;
        current = State.Idle;
    }

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造状态机。此时不创建任何状态对象，状态对象由 PlayerController 自己在 Awake 里准备好。（参数 controller：状态机的持有者，后续所有状态对象都从它身上取。）</summary>
    public PlayerStateMachine(PlayerController controller)
    {
        this.controller = controller;
    }

    #endregion

    #region Tick：状态机唯一入口，决定"换不换人"

    /// <summary>推进状态机。是调用方认为"现在应该是谁"，但换不换、怎么换由这里说了算。（参数 next：本帧期望进入的状态枚举，通常来自 PlayerController.DecideState 对输入与物理状态的综合判断。）</summary>
    public void Tick(State next)
    {
        if (currentState != null && next == current)
        {
            currentState.Tick();
            return;
        }

        PlayerStateBase target = ToState(next);

        if (target == null)
        {
            Debug.LogError($"状态 {next} 还没有对应的状态对象，本次切换已忽略", controller);
            return;
        }

        currentState?.Exit();
        currentState = target;
        current = next;
        currentState.Enter();
        currentState.Tick();   // 进入当帧就跑一次，避免新状态有一帧"没动作"的空窗
    }

    #endregion

    #region ToState：枚举值翻译成状态对象

    /// <summary>把状态枚举翻译成对应的状态对象。加新状态时只需要在这里加一个 case，但别忘了同时在 PlayerController 里把该状态对象 new 出来，否则这里会返回 null 并触发上面的报错分支。（参数 state：要查询的状态枚举值。）</summary>
    private PlayerStateBase ToState(State state)
    {
        switch (state)
        {
            case State.Idle: return controller.PlayerIdleState;
            case State.Move: return controller.PlayerMoveState;
            case State.Plunge: return controller.PlungeState;
            case State.Jump: return controller.PlayerJumpState;
            case State.Fall: return controller.PlayerFallState;
            case State.Land: return controller.PlayerLandState;
            case State.Dodge: return controller.PlayerDodgeState;
            case State.Roll: return controller.RollState;
            case State.DashAttack: return controller.CounterState;
            case State.Attack: return controller.PlayerAttackState;
            case State.Skill: return controller.PlayerSkillState;
            case State.DashSkill: return controller.PlayerDashSkillState;
            case State.Ultimate: return controller.PlayerUltimateState;
            case State.Dead: return controller.PlayerDeadState;
            case State.Hit: return controller.PlayerHitState;
            default: return null;
        }
    }

    #endregion
}
