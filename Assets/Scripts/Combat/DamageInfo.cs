using UnityEngine;

/// <summary>一次伤害的完整描述：谁打了多少、会不会暴击、属于哪种元素。用 struct 而不是 class，原因有两个：一是它只有 4 个字段、用完就丢，传值不产生堆分配也就不会给 GC 添负担；二是"发出这一刀"和"接收这一刀" 之间不应该共享同一份数据，值拷贝天然隔离，受击方改不到攻击方的字段。典型用法：在武器判定命中时 new 一个，直接丢给 TakeDamage(DamageInfo)，由 DamagePipeline 算最终值。</summary>
public struct DamageInfo
{
    /// <summary>基础伤害值。抗性与暴击都在这个数字之上做乘法，它本身应当是"没有任何加成时的裸伤害"。</summary>
    [Tooltip("基础伤害值。抗性与暴击都在这个数字之上做乘法，它本身应当是＂没有任何加成时的裸伤害＂。")]
    public float baseDamage;

    /// <summary>暴击率，取值 0~1。与 value 比较，小于该值判定为暴击。填 0 表示永不暴击，填 1 表示必定暴击。</summary>
    [Tooltip("暴击率，取值 0~1。与 value 比较，小于该值判定为暴击。填 0 表示永不暴击，填 1 表示必定暴击。")]
    public float critRate;

    /// <summary>暴击倍率。通常填 1.5 或 2，表示暴击时伤害乘以这个系数。只在 critRate 判定通过时生效，未暴击时该字段被忽略。</summary>
    [Tooltip("暴击倍率。通常填 1.5 或 2，表示暴击时伤害乘以这个系数。只在 critRate 判定通过时生效，未暴击时该字段被忽略。")]
    public float critMultiplier;

    /// <summary>伤害类型。决定 DamagePipeline 去受击方的抗性表里查哪一条，查不到就按"不抗也不弱"（倍率 1.0）处理。</summary>
    [Tooltip("伤害类型。决定 DamagePipeline 去受击方的抗性表里查哪一条，查不到就按＂不抗也不弱＂（倍率 1.0）处理。")]
    public DamageType type;
    /// <summary>伤害来源（攻击者的根物体），用于结算与仇恨归属。</summary>
    [Tooltip("伤害来源（攻击者的根物体），用于结算与仇恨归属。")]
    public GameObject attacker;

    /// <summary>这一击对韧性的伤害。小于等于 0 时由 Health 按基础伤害估算。</summary>
    [Tooltip("这次命中扣除的韧性点数。填 0 时按实际伤害的 25% 计算。")]
    public float poiseDamage;

    /// <summary>技能前摇期间的攻击允许弹反。</summary>
    [Tooltip("勾选后，敌人抵御这次伤害时可以选择弹反。")]
    public bool canBeParried;
    [Tooltip("本次命中给敌人增加的怒气。")]
    public float rageGain;
    public bool critResolved;
    public bool wasCritical;

    #region 构造函数：按顺序填满 4 个字段

    /// <summary>构造一次伤害描述。struct 的字段必须全部赋值后实例才算初始化完成，所以这里没有可选参数，四个都要给。（参数 baseDamage：基础伤害值，暴击与抗性都基于它计算；critRate：暴击率 0~1，与随机数比较后决定是否暴击；critMultiplier：暴击倍率，例如 1.5 表示暴击时伤害 ×1.5；type：伤害类型，用于查受击方的抗性表。）</summary>
    public DamageInfo(float baseDamage, float critRate, float critMultiplier, DamageType type, GameObject attacker, float rageGain = 0f)
    {
        this.baseDamage = baseDamage;
        this.critRate = critRate;
        this.critMultiplier = critMultiplier;
        this.type = type;
        this.attacker = attacker;
        this.poiseDamage = Mathf.Max(0f, baseDamage * 0.25f);
        // 旧版调用点没有这个参数，按普通攻击处理为可弹反，
        // 需要禁止弹反的攻击使用带 canBeParried 参数的构造函数。
        this.canBeParried = true;
        this.rageGain = Mathf.Max(0f, rageGain);
        this.critResolved = false;
        this.wasCritical = false;
    }

    public DamageInfo(float baseDamage, float critRate, float critMultiplier, DamageType type,
                      GameObject attacker, float poiseDamage, bool canBeParried, float rageGain = 0f)
    {
        this.baseDamage = baseDamage;
        this.critRate = critRate;
        this.critMultiplier = critMultiplier;
        this.type = type;
        this.attacker = attacker;
        this.poiseDamage = Mathf.Max(0f, poiseDamage);
        this.canBeParried = canBeParried;
        this.rageGain = Mathf.Max(0f, rageGain);
        this.critResolved = false;
        this.wasCritical = false;
    }

    #endregion
}
