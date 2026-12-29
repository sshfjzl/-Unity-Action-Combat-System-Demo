using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>一条仇恨记录：谁、有多恨。单独抽成一个类而不是用 Dictionary，理由有两个：一是 Unity 的序列化不支持字典，调试时看不到内容；二是"恨一个人"除了数值本身，迟早还要带更多字段（最后一次看见的时间、是否被标记等），用结构化的记录比裸字典好扩展。</summary>
public class ThreatTarget
{
    /// <summary>被恨的是谁。用 Transform 而不是 GameObject：所有位置计算都要 position，拿 Transform 省一次转换。</summary>
    [Tooltip("被恨的是谁。用 Transform 而不是 GameObject：所有位置计算都要 position，拿 Transform 省一次转换。")]
    public Transform targetTransform;

    /// <summary>仇恨值。挨一次打涨一截、被看见时维持一个保底值、每秒自然衰减。数值本身没有单位，它的唯一意义是"和目标列表里其他人比大小"。</summary>
    [Tooltip("仇恨值。挨一次打涨一截、被看见时维持一个保底值、每秒自然衰减。数值本身没有单位，它的唯一意义是＂和目标列表里其他人比大小＂。")]
    public float threatValue;

    /// <summary>缓存目标的 Health，避免每次扫描都 GetComponent 一遍。可能为 null —— 比如挂在 Player 层的木箱，没有 Health 就不该被当成敌人对待。</summary>
    [Tooltip("缓存目标的 Health，避免每次扫描都 GetComponent 一遍。可能为 null —— 比如挂在 Player 层的木箱，没有 Health 就不该被当成敌人对待。")]
    public Health health;
}

/// <summary>仇恨表：记录"谁打过我、谁在我眼前"，并据此选出当前该盯谁。职责边界：这个类【只做算术】，不认识墙、不认识视野、不认识状态机。 "看不看得见""在不在范围内"这类判断由调用方以委托形式注入 （见 PickTarget 的 canPerceive 参数），这样以后加"听觉仇恨""队友报点"时，这个文件一行都不用改。仇恨的两个来源：一是【被打】——订阅 OnDamaged，按最终伤害折算，权重高但会衰减；二是【被看见】——由 EnemyController 每轮扫描时调用 MarkSeen 打一个保底值，保证"从没打过我的玩家"也能被发现。没有第二条，敌人就只会追着打过它的人跑，站在它面前一动不动反而永远看不见你。</summary>
public class EnemyAggro : MonoBehaviour
{
    #region 配置项

    /// <summary>每点伤害换算成多少仇恨。</summary>
    [Tooltip("每点伤害换算成多少仇恨。")]
    [SerializeField] private float threatPerDamage = 1f;

    /// <summary>被看见时仇恨至少抬到这么高，是地板不是累加值。</summary>
    [Tooltip("被看见时仇恨至少抬到这么高，是地板不是累加值。")]
    [SerializeField] private float sightThreat = 20f;

    /// <summary>在位优势：当前目标比最高仇恨者高出的倍率门槛。</summary>
    [Tooltip("在位优势：当前目标比最高仇恨者高出的倍率门槛。")]
    [SerializeField] private float keepRatio = 1.2f;

    /// <summary>仇恨每秒自然衰减的量。</summary>
    [Tooltip("仇恨每秒自然衰减的量。")]
    [SerializeField] private float decayPerSecond = 2f;

    #endregion

    #region 运行时状态

    /// <summary>仇恨记录列表。用 List 而不是 Dictionary：每轮都要遍历全部比大小，记录数量又只有个位数（场上几个玩家而已），List 的顺序遍历反而更快也更好调试。</summary>
    private readonly List<ThreatTarget> threats = new List<ThreatTarget>();

    /// <summary>自己的血条组件，用来订阅挨打事件。允许为 null（挂在没有 Health 的物体上时）。</summary>
    private Health health;

    #endregion

    #region 生命周期：订阅 / 退订挨打事件

    /// <summary>缓存 Health。必须在 OnEnable 之前拿到，因为 Unity 的调用顺序是 Awake → OnEnable，订阅写在 OnEnable 里就得先有引用。</summary>
    private void Awake()
    {
        health = GetComponent<Health>();
    }

    /// <summary>组件启用时订阅挨打事件。订阅写在 OnEnable 而不是 Awake，是为了配合 OnDisable 成对出现：对象被 SetActive(false) 之后不该继续攒仇恨，重新启用时又能自动接上。</summary>
    private void OnEnable()
    {
        if (health != null) health.OnDamaged += HandleDamaged;
    }

    /// <summary>组件停用时退订。漏掉这一句的后果是：对象被禁用后仍然响应伤害，而且因为委托还挂着，这个对象永远不会被 GC 回收。</summary>
    private void OnDisable()
    {
        if (health != null) health.OnDamaged -= HandleDamaged;
    }

    #endregion

    #region HandleDamaged：挨打 → 折算成仇恨

    /// <summary>OnDamaged 的回调：有人打了我，把伤害折算成对他的仇恨。（参数 amount：最终伤害值，已过暴击与抗性，不是基础值；type：伤害类型。仇恨目前不区分类型，留着给以后做"怕火的怪更记火系的仇"；attacker：攻击者的根物体。可能为 null —— 陷阱、环境伤害这类没有攻击者的伤害源要能容忍。）</summary>
    private void HandleDamaged(float amount, DamageType type, GameObject attacker)
    {
        if (attacker == null) return;

        AddThreat(attacker.transform, amount * threatPerDamage);
    }

    #endregion

    #region AddThreat：往表里加一笔仇恨

    /// <summary>给指定目标增加仇恨值，表里没有就新建一条。除了挨打，这个方法也可以被外部直接调用 —— 比如以后做"嘲讽技能" （aggro.AddThreat(tank.transform, 999) 强行把仇恨拉过去）。（参数 who：仇恨目标，通常是攻击者的根 Transform；value：增加的仇恨值，可以是负数（用来做"消仇恨"）。）</summary>
    public void AddThreat(Transform who, float value)
    {
        if (who == null) return;

        ThreatTarget entry = threats.Find(t => t.targetTransform == who);

        if (entry == null)
        {
            threats.Add(new ThreatTarget
            {
                targetTransform = who,
                threatValue = value,
                health = who.GetComponentInParent<Health>()
            });
        }
        else
        {
            entry.threatValue += value;
        }
    }

    #endregion

    #region MarkSeen：被看见 → 打一个保底仇恨

    /// <summary>标记"这个目标此刻在我视野里"，把它的仇恨抬到至少 sightThreat。注意是 Mathf.Max 而不是累加。累加的话，玩家在敌人面前站 10 秒，仇恨涨到几百，之后就再也抢不回来了 —— 保底值应该是地板，不是工资。调用方（EnemyController）必须先确认视线没被挡住再调这里，否则躲在墙后的玩家也会被"看见"。（参数 who：被看见的目标。）</summary>
    public void MarkSeen(Transform who)
    {
        if (who == null) return;

        ThreatTarget entry = threats.Find(t => t.targetTransform == who);

        if (entry == null)
        {
            threats.Add(new ThreatTarget
            {
                targetTransform = who,
                threatValue = sightThreat,
                health = who.GetComponentInParent<Health>()
            });
        }
        else if (entry.threatValue < sightThreat)
        {
            entry.threatValue = sightThreat;
        }
    }

    #endregion

    #region PickTarget：挑出当前该盯的人

    /// <summary>从仇恨表里挑一个"仇恨最高、并且当前还能感知到"的目标。（参数 canPerceive：感知判定，由调用方注入，返回 true 表示"这个目标现在能被感知到"。为什么用委托而不是在这里直接查距离和射线：仇恨表只该管数值。一旦它开始关心 layer、墙体、视野锥，就会变成一个什么都知道的上帝类，以后加"潜行状态下感知距离减半"这种规则时到处都要改；current：当前正在追的目标，可以为 null。它会被乘上 keepRatio 享受在位优势。）</summary>
    public Transform PickTarget(Func<Transform, bool> canPerceive, Transform current)
    {
        Transform best = null;
        float bestScore = 0f;

        for (int i = 0; i < threats.Count; i++)
        {
            ThreatTarget entry = threats[i];

            if (entry.targetTransform == null) continue;

            if (entry.health == null) continue;
            if (entry.health.IsDead) continue;

            if (canPerceive != null && !canPerceive(entry.targetTransform)) continue;

            float score = entry.targetTransform == current
                ? entry.threatValue * keepRatio
                : entry.threatValue;

            if (score > bestScore)
            {
                bestScore = score;
                best = entry.targetTransform;
            }
        }

        return best;
    }

    #endregion

    #region Update：衰减与清理

    /// <summary>每帧做两件事：所有记录统一衰减、把过期或失效的记录剔掉。倒序遍历是因为 RemoveAt 会让后面的元素前移，正序删会跳过紧邻的下一个元素。</summary>
    private void Update()
    {
        float delta = decayPerSecond * Time.deltaTime;

        for (int i = threats.Count - 1; i >= 0; i--)
        {
            ThreatTarget entry = threats[i];

            if (entry.targetTransform == null)
            {
                threats.RemoveAt(i);
                continue;
            }

            entry.threatValue -= delta;

            if (entry.threatValue <= 0f) threats.RemoveAt(i);
        }
    }

    #endregion

    #region Clear：清空仇恨表

    /// <summary>清空所有仇恨。给"脱战重置""读档""敌人被魅惑"这类需求留的入口。</summary>
    public void Clear()
    {
        threats.Clear();
    }

    #endregion
}
