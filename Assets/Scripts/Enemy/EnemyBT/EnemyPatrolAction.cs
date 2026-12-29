using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;

/// <summary>行为树节点：沿 Waypoints 里的空物体循环巡逻。它是树的兜底分支：没有目标时才轮到它，所以 OnUpdate 第一件事就是检查 HasTarget，有目标立刻返回 Failure 让位。巡逻节奏是「走 → 到点 → 随机待机 → 待机播完 → 走向下一个点」，不是固定秒数：待机动作长度改了不用回来改配置，而且三个待机动作轮着放，看起来不会像机器人。巡逻点要在 Enemy 的 BehaviorGraphAgent 组件上拖（场景引用），不能在图编辑器的 Blackboard 面板里拖 —— 那边只收资产，拖场景物体会被拒绝。</summary>
[System.Serializable]
[NodeDescription(name: "Enemy Patrol Points", category: "Enemy", story: "[Agent] 沿 [Waypoints] 巡逻", id: "9c3f6a18e2b74d5f8a0e1c4b7d3f2958")]
public class EnemyPatrolAction : Action
{

    /// <summary>待机动作的候选表。命中哪个就看 Animator 里有没有这个状态。</summary>
    private static readonly string[] IdleClips = { "Idle", "Idle2", "Idle3" };

    /// <summary>EnemyController 缓存，移动还是走它的 TickMoveInfo。</summary>
    private EnemyController controller;

    /// <summary>当前目标巡逻点下标。</summary>
    private int index;

    /// <summary>是否正在巡逻点原地待机（等动画播完）。</summary>
    private bool idling;

    /// <summary>是否正在「刚脱战」的原地驻留。</summary>
    private bool disengaging;

    /// <summary>驻留还剩多久。</summary>
    private float disengageTimer;

    /// <summary>进入巡逻：校验 Agent 与巡逻点；刚脱战则先原地驻留，再走向最近的巡逻点。</summary>
    protected override Status OnStart()
    {
        if (Agent.Value == null) { LogFailure("没有 Agent。"); return Status.Failure; }
        controller ??= Agent.Value.GetComponent<EnemyController>();
        if (controller == null) { LogFailure("Agent 上没有 EnemyController。"); return Status.Failure; }

        if (Waypoints.Value == null || Waypoints.Value.Count == 0) { LogFailure("没有巡逻点。"); return Status.Failure; }

        idling = false;
        disengaging = false;

        if (controller.LostTargetRecently(DisengageWindow.Value))
        {
            disengaging = true;
            disengageTimer = Mathf.Max(0f, DisengageWait.Value);
            index = NearestIndex();
            controller.StopMove();
            controller.PlayAnimHold("Idle", 0.2f);
            return Status.Running;
        }

        if (index >= Waypoints.Value.Count) index = 0;
        controller.ReleaseAnim();
        return Status.Running;
    }

    /// <summary>巡逻主循环：有目标立刻让位，处理驻留倒计时，到点后随机待机等动画播完再走下一个点。</summary>
    protected override Status OnUpdate()
    {
        if (Waypoints.Value == null || Waypoints.Value.Count == 0) return Status.Failure;

        if (controller.HasTarget) return Status.Failure;

        if (disengaging)
        {
            controller.StopMove();
            disengageTimer -= Time.deltaTime;
            if (disengageTimer > 0f) return Status.Running;

            disengaging = false;
            controller.ReleaseAnim();
            return Status.Running;
        }

        if (idling)
        {
            controller.StopMove();

            if (!controller.IsHeldAnimFinished(0.95f)) return Status.Running;

            idling = false;
            controller.ReleaseAnim();
            index = (index + 1) % Waypoints.Value.Count;
            return Status.Running;
        }

        GameObject point = Waypoints.Value[index];
        if (point == null) { index = (index + 1) % Waypoints.Value.Count; return Status.Running; }

        Vector3 a = controller.transform.position; a.y = 0f;
        Vector3 b = point.transform.position; b.y = 0f;
        if ((a - b).sqrMagnitude <= ArriveDistance.Value * ArriveDistance.Value)
        {
            BeginIdle();
            return Status.Running;
        }

        controller.TickMoveInfo(point.transform);
        return Status.Running;
    }

    /// <summary>到点了：随机挑一个待机动作按住，等它播完。</summary>
    private void BeginIdle()
    {
        idling = true;
        controller.StopMove();
        controller.PlayAnimHold(PickIdleClip(), 0.15f);
    }

    /// <summary>找出离当前位置最近的巡逻点下标。只看水平距离：巡逻点在地面，敌人可能被坡顶抬高，带 y 会永远选到坡下那个点。槽位是 None 的直接跳过，别对着空引用取 position。</summary>
    private int NearestIndex()
    {
        int best = 0;
        float bestSqr = float.MaxValue;
        Vector3 self = controller.transform.position;
        self.y = 0f;

        for (int i = 0; i < Waypoints.Value.Count; i++)
        {
            GameObject point = Waypoints.Value[i];
            if (point == null) continue;

            Vector3 p = point.transform.position;
            p.y = 0f;

            float sqr = (p - self).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                best = i;
            }
        }

        return best;
    }

    /// <summary>从 Idle / Idle2 / Idle3 里随机挑一个Animator 里确实存在的动作。必须检查存在性：老版本的 Animator 可能只有 Idle，直接播 Idle2 会报 "状态不存在"，然后角色定在第一帧不动。</summary>
    private string PickIdleClip()
    {
        Animator animator = controller.Animator;
        if (animator == null) return IdleClips[0];

        int start = Random.Range(0, IdleClips.Length);
        for (int i = 0; i < IdleClips.Length; i++)
        {
            string candidate = IdleClips[(start + i) % IdleClips.Length];
            if (animator.HasState(0, Animator.StringToHash(candidate))) return candidate;
        }
        return IdleClips[0];
    }

    /// <summary>离开巡逻分支时一定要停住、放掉动画锁，否则残留速度会让它继续滑。</summary>
    protected override void OnEnd()
    {
        controller?.StopMove();
        controller?.ReleaseAnim();
    }

    /// <summary>行为树的 Agent，图里拖 Self 进来。</summary>
    [Tooltip("执行当前行为树节点的敌人物体。绑定黑板中的 Self，物体上需要 EnemyController。")]
    [SerializeReference] public BlackboardVariable<GameObject> Agent;

    /// <summary>巡逻点列表，链接黑板上的 Waypoints；为空时节点直接失败。</summary>
    [Tooltip("巡逻点物体列表，绑定黑板中的 Waypoints。列表为空时巡逻节点失败。")]
    [SerializeReference] public BlackboardVariable<List<GameObject>> Waypoints;

    /// <summary>判定「到这个点了」的水平距离（米）。</summary>
    [Tooltip("敌人与巡逻点的水平距离小于此值时视为抵达（米）。")]
    [SerializeReference] public BlackboardVariable<float> ArriveDistance = new(0.5f);

    /// <summary>刚脱战后原地驻留的时间（秒），驻留完才往回走。</summary>
    [Tooltip("刚丢失目标后原地等待的时长（秒），等待结束后恢复巡逻。")]
    [SerializeReference] public BlackboardVariable<float> DisengageWait = new(2f);

    /// <summary>多久之内丢过目标算「刚脱战」（秒）。</summary>
    [Tooltip("进入巡逻时回看最近多少秒的目标丢失记录。窗口内丢失目标才触发脱战等待。")]
    [SerializeReference] public BlackboardVariable<float> DisengageWindow = new(3f);
}
