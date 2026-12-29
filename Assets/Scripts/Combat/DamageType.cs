/// <summary>伤害类型枚举。用于在抗性表里区分"这份伤害属于哪种元素/物理"，决定 Calculate 该去查哪一条抗性。新增取值时必须同步 Health 的 resists 配置，否则该类型会按"表里没写 = 不抗也不弱"处理（倍率 1.0），这不是 bug，但很容易在调数值时误以为抗性没生效。</summary>
public enum DamageType
{
    /// <summary>物理伤害。近战普攻、刀身扫掠命中的默认类型。</summary>
    Physical,

    /// <summary>火焰伤害。用于燃烧、爆炸类效果。</summary>
    Fire,

    /// <summary>冰冻伤害。用于霜冻、减速类效果。</summary>
    Ice,

    /// <summary> 阴阳伤害。 </summary>
    Yingyang
}
