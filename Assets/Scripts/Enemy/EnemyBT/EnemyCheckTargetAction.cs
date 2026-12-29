using Unity.Behavior;
using UnityEngine;

/// <summary>行为树节点：检查 Agent 是否已经锁定了目标。树里必须把它放在追击分支的第一位。它没有 tick 逻辑，只在启动时判断一次，所以状态只会是 Success 或 Failure，永远不会是 Running。为什么不直接在黑板里放一个 bool、让上层自己判断：黑板变量变了，树的「执行位置」不会自动重排；而节点返回 Failure 会让上层的 Try In Order 立刻换下一条分支。这是「有目标才追」最便宜的写法。</summary>
[System.Serializable]
[NodeDescription(name: "Enemy Check Has Target", category: "Enemy", story: "检查 [Agent] 是否锁定了目标", id: "3f2a9c41d7e84b0f8c1a5b6d9e2f7a30")]
public class EnemyCheckTargetAction : Action
{

    /// <summary>EnemyController 缓存。节点实例在图的生命周期内复用，所以 GetComponent 只付一次代价。</summary>
    private EnemyController controller;

    /// <summary>条件节点：持有目标返回 Success，没有目标返回 Failure。</summary>
    protected override Status OnStart()
    {
        if (Agent.Value == null) { LogFailure("没有 Agent。"); return Status.Failure; }

        controller ??= Agent.Value.GetComponent<EnemyController>();
        if (controller == null) { LogFailure("Agent 上没有 EnemyController。"); return Status.Failure; }

        return controller.HasTarget && controller.Target != null ? Status.Success : Status.Failure;
    }

    /// <summary>行为树的 Agent，图里拖 Self 进来。</summary>
    [Tooltip("执行当前行为树节点的敌人物体。绑定黑板中的 Self，物体上需要 EnemyController。")]
    [SerializeReference] public BlackboardVariable<GameObject> Agent;
}
