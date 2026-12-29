using UnityEngine;

/// <summary>站立状态：没有移动输入、站在地面、也没在攻击或闪避时停留在这里。除了播待机动画，它还负责一件小事：待机动画播完一轮后随机换一个变体 （Idle / Idle2 / Idle3），避免角色站着像雕像。</summary>
public class PlayerIdleState : PlayerStateBase
{
    #region 常量与运行时状态

    /// <summary>待机变体之间滑过去用多久（秒）。0 就是硬切（姿势会跳），0.3~0.4 看起来像"换个姿势站"。</summary>
    private const float FadeSeconds = 0.35f;

    /// <summary>状态对象不是组件，拿不到 transform / GetComponent，需要什么一律从 controller 借。</summary>
    private readonly PlayerController controller;

    /// <summary>玩家的 Animator，Enter 里取一次并缓存。</summary>
    private Animator anim;

    /// <summary>当前正在播的待机变体在 IdleNames 里的下标。</summary>
    private int currentIndex;

    /// <summary>待机动画变体名，必须与 Animator 里的状态名一致。用 static readonly 是因为所有实例共用一份，不随对象复制。</summary>
    private static readonly string[] IdleNames = { "Idle", "Idle2", "Idle3" };

    #endregion

    #region 构造函数：绑定持有者

    /// <summary>构造站立状态。此时不取组件，留到 Enter 再做。（参数 controller：状态持有者，后续所有组件都从它身上借。）</summary>
    public PlayerIdleState(PlayerController controller)
    {
        this.controller = controller;
    }

    #endregion

    #region Enter：播第一个待机变体

    /// <summary>进入站立状态时播 Idle（变体表的第一项），并把变体下标归零。</summary>
    public override void Enter()
    {
        anim = controller.GetAnimator;
        if (anim == null)
        {
            Debug.LogError("PlayerController 的 Animator 字段没拖引用", controller);
            return;
        }

        currentIndex = 0;
        anim.CrossFadeInFixedTime(IdleNames[0], 0.1f);
    }

    #endregion

    #region Tick：播完一轮后随机换一个待机变体

    /// <summary>检测当前待机动画是否快播完，快播完时随机切到另一个变体。变体选择保证与当前不同，否则会出现"切了一下但看起来没变"。</summary>
    public override void Tick()
    {
        if (anim == null) return;
        if (anim.IsInTransition(0)) return;

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);

        float t = st.normalizedTime;
        if (t > 1f) t = Mathf.Repeat(t, 1f);
        if (t < 0.9f) return;      // 还没播到九成，继续等

        int next = currentIndex;
        while (IdleNames.Length > 1 && next == currentIndex) next = Random.Range(0, IdleNames.Length);

        currentIndex = next;
        anim.CrossFadeInFixedTime(IdleNames[next], FadeSeconds);
    }

    #endregion

    #region Exit：离开站立状态

    /// <summary>目前没有需要收尾的东西，留空占位。待机没有判定窗口、没有计时器，所以离开时不需要清理任何状态。</summary>
    public override void Exit()
    {

    }

    #endregion
}
