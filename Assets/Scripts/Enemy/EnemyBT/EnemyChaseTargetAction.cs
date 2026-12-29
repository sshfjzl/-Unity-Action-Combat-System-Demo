using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;

/// <summary>行为树节点：追着目标跑，绕开障碍物。出发点不是「朝玩家直线走」，而是「沿 NavMesh 折线走」：从敌人脚下取最近的导航网格点，用 NavMesh.CalculatePath 求一条折线，然后一段一段地朝拐点走。上坡只有一个入口时，折线会先把你带到坡口，而不是让你贴着坡壁原地打转。进攻击距离时返回 Failure 而不是 Success： Try In Order 取「第一个不返回 Failure 的子节点」，追击一旦 Success，排在它后面的攻击节点就永远轮不到。让它主动失败，是给攻击节点让位。移动和转向都交给 EnemyController（TickMoveTowards），因为它手下有 CharacterController：这里是唯一一个既做寻路又做碰撞的地方。</summary>
[System.Serializable]
[NodeDescription(name: "Enemy Chase Target", category: "Enemy", story: "[Agent] 追击目标", id: "7b1e4d92c60a4f3e9b8d2c5a1f7e6304")]
public class EnemyChaseTargetAction : Action
{

    /// <summary>重新求路径的间隔（秒）。玩家一直走时靠它控制刷新频率。</summary>
    private const float RepathInterval = 0.25f;

    /// <summary>判定「已经走到这个拐点」的距离。 0.35 米是踩过的坑：太小（0.1）会贴着墙角切进去卡住，太大（1.0）会让它在拐角处提前切角、从坡边上掉下去。</summary>
    private const float CornerReach = 0.35f;

    /// <summary>玩家移动超过这个距离就立刻重算路径（米）。</summary>
    private const float TargetMoveThreshold = 0.5f;

    /// <summary>指向 EnemyController，取不到就 Failure。</summary>
    private EnemyController controller;

    /// <summary>NavMesh 路径对象。必须在 OnStart 里 lazy new，不能写成字段初始化：字段初始化发生在反序列化期间，new NavMeshPath() 会抛 UnityException: InitializeNavMeshPath is not allowed to be called during serialization。</summary>
    private NavMeshPath path;

    /// <summary>上一次求路径时玩家在哪，用来判断「玩家动得够不够多，值得重算」。</summary>
    private Vector3 lastTargetPos;

    /// <summary>距上次求路径过了多久。</summary>
    private float repathTimer;

    /// <summary>当前要走向折线的第几个点。 0 是敌人自己的位置，所以从 1 开始；每到达一个拐点 +1。</summary>
    private int cornerIndex = 1;

    /// <summary>进入追击：校验 Agent 与目标，取到目标后开始朝它移动。</summary>
    protected override Status OnStart()
    {
        if (Agent.Value == null) { LogFailure("没有 Agent。"); return Status.Failure; }
        controller ??= Agent.Value.GetComponent<EnemyController>();
        if (controller == null) { LogFailure("Agent 上没有 EnemyController。"); return Status.Failure; }

        Transform t = controller.Target;
        if (t == null) return Status.Failure;

        path ??= new NavMeshPath();

        repathTimer = 0f;
        lastTargetPos = t.position;
        RecalculatePath(t.position);
        return Status.Running;
    }

    /// <summary>每帧推进追击：目标丢失就停下并返回 Failure，进入攻击距离则让位给攻击节点。</summary>
    protected override Status OnUpdate()
    {
        Transform t = controller.Target;
        if (t == null) { controller.StopMove(); return Status.Failure; }

        if (controller.IsWithinAttackRange(t))
        {
            controller.FaceTarget(t);
            controller.StopMove();
            return Status.Failure;      // 进了攻击距离就让位给攻击分支，自己不抢成功
        }

        repathTimer += Time.deltaTime;
        float moved = (t.position - lastTargetPos).sqrMagnitude;
        if (repathTimer >= RepathInterval || moved > TargetMoveThreshold * TargetMoveThreshold)
        {
            repathTimer = 0f;
            lastTargetPos = t.position;
            RecalculatePath(t.position);
        }

        controller.TickMoveTowards(NextMovePoint(t.position));
        return Status.Running;
    }

    /// <summary>无论这一轮怎么结束（成功、失败、被上层打断）都要停住。少这一句的表现是：敌人已经不再追击，但还保持着上一帧的速度往前滑。</summary>
    protected override void OnEnd() { controller?.StopMove(); }

    /// <summary>从当前位置到目标求一条 NavMesh 折线，结果写进 path。先 SamplePosition 把自己吸附到网格上：敌人被击退、或者站在网格边缘外时，直接 CalculatePath 会失败并返回一条空路径，表现就是「突然不动了」。</summary>
    private void RecalculatePath(Vector3 destination)
    {
        if (path == null) return;

        cornerIndex = 1;
        Vector3 from = controller.transform.position;

        if (!NavMesh.SamplePosition(from, out NavMeshHit hit, 1f, NavMesh.AllAreas))
        {
            path.ClearCorners();
            return;
        }

        NavMesh.CalculatePath(hit.position, destination, NavMesh.AllAreas, path);
    }

    /// <summary>取「当前应该走向的那个拐点」。用 CornerReach 判到达，而不是精确相等：帧间隔里可能一帧就跨过拐点，精确判定会让它永远判不到，然后朝着身后的拐点倒着走。路径无效（没有网格、求路失败）时退回直接朝目标走，至少不会呆站。</summary>
    private Vector3 NextMovePoint(Vector3 destination)
    {
        if (path == null || path.corners == null || path.corners.Length < 2) return destination;

        while (cornerIndex < path.corners.Length - 1)
        {
            Vector3 flat = path.corners[cornerIndex] - controller.transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude < CornerReach * CornerReach) cornerIndex++;
            else break;
        }

        if (cornerIndex >= path.corners.Length) return destination;
        return path.corners[cornerIndex];
    }

    /// <summary>行为树的 Agent，图里拖 Self 进来。</summary>
    [Tooltip("执行当前行为树节点的敌人物体。绑定黑板中的 Self，物体上需要 EnemyController。")]
    [SerializeReference] public BlackboardVariable<GameObject> Agent;
}
