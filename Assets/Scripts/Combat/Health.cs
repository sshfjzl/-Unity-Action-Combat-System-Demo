using System;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>一条抗性配置项：某种伤害类型减伤百分之多少。抗性是"挨打的人"的属性，不是"挥刀的人"的属性 —— 所以配在 Health 上。同一个敌人被火刀砍和被物刀砍，减伤可以不一样。之所以单独抽成一个类而不是直接写 Dictionary： Unity 的序列化系统不支持 Dictionary，无法在 Inspector 里编辑，只能退一步用 List + 可序列化的小类来"占位"，运行时再转成字典查表。</summary>
[System.Serializable]
public class ResistEntry
{
    /// <summary>这条抗性针对哪种伤害类型。</summary>
    [Tooltip("这条抗性针对哪种伤害类型。")]
    public DamageType type;

/// <summary>减伤比例，0.2 表示抗 20%（最终伤害 ×0.8）。注意当前 [Range(0f, 0.9f)] 把上限和下限都锁住了，填不了负数。而 DamagePipeline 本身是支持负值的（-0.5 表示弱点、多吃 50%），所以将来要做"怕火的怪"时，需要把这里改成 [-0.9f, 0.9f]。</summary>
    [Tooltip("对该伤害类型的减伤比例，范围 0～0.9。填 0.2 表示减少 20% 伤害。")]
    [Range(0f, 0.9f)] public float value = 0.2f;
}

/// <summary>血量与抗性组件。负责"我挨了多少、死了没有"，并把结果广播出去。职责边界很重要：这个类只管数值和事件，【不碰】 Animator、Renderer、UI、位移。同一个 Health 以后可能挂在木箱、Boss、可破坏物上，表现各不相同，谁需要反馈谁去订阅 OnDamaged / OnDeath，绝不要在这里写 if (是Boss) 播这个动画这种分支。</summary>
public class Health : MonoBehaviour
{
    [Header("共享防御")]
    [Tooltip("当前角色的 CombatDefense 组件，负责韧性、闪避、弹反和昏厥。留空时自动查找或添加。")]
    [SerializeField] private CombatDefense defense;

    /// <summary>抗性配置表，每一条是"某种伤害类型减伤百分之多少"。没配到的类型按 0 处理，也就是不抗也不弱。</summary>
    [Tooltip("抗性配置表，每一条是＂某种伤害类型减伤百分之多少＂。没配到的类型按 0 处理，也就是不抗也不弱。")]
    [SerializeField] private List<ResistEntry> resists = new List<ResistEntry>();

    /// <summary>当前血量。只在 Awake 与 ApplyDamage 里改，外部一律通过 CurrentHp 只读访问 —— 否则血条、AI 会各写各的。</summary>
    private float currentHp;

    /// <summary>由 resists 在 Awake 里转换出来的查表结构。之所以开局建一次而不是每次算伤害时新建：Dictionary 是引用类型，每次 new 都会产生垃圾，等 GC 回收时会掉帧。</summary>
    private Dictionary<DamageType, float> resistTable;

    /// <summary>受到伤害时触发。参数为最终伤害值（已过暴击、抗性、取整）与伤害类型。它在"血扣完但还没判死"的时刻也会触发 —— 被打死的那一下同样需要闪白、击退、播受击动画，所以顺序必须是"先 OnDamaged，再 OnDeath"。</summary>
    public event Action<float, DamageType, GameObject> OnDamaged;

    /// <summary>血量归零时触发，只触发一次。订阅方通常在这里播死亡表现、关碰撞、销毁尸体。</summary>
    public event Action OnDeath;

    /// <summary>【全局】任何 Health 掉血都会广播一次，比 <see cref="OnDamaged"/> 多带两个信息：
    /// 是谁被打（受伤单位本身）、这一下是不是暴击。
    /// <para>为什么做成 static：伤害飘字是"所有单位共用一套表现"，不想让每个 Health 都去挂一个组件、
    /// 也不想让 Health 反过来认识 UI。谁想要这个信息谁订阅，Health 只管广播事实。</para>
    /// <para>为什么带暴击标记：<see cref="OnDamaged"/> 只给最终伤害值，订阅方没法反推这一下暴没暴击；
    /// 自己再摇一次骰子会出现"数字写着暴击、伤害却没暴击"的错位。</para>
    /// <para>订阅者记得在 OnDisable 里 -=，否则物体销毁后还挂着一个静态委托，会一直往空引用上打。</para>
    /// </summary>
    public static event Action<Health, float, DamageType, GameObject, bool> OnAnyDamaged;

    public bool IsDead => currentHp <= 0f;

    /// <summary>当前血量（只读）。给血条、UI 用；扣血只能走 TakeDamage。</summary>
    public float CurrentHp => currentHp;

    /// <summary>最大血量（只读）。血条算百分比时用 CurrentHp / MaxHp。</summary>
    public float MaxHp => maxHp;
    public float LastDamageRageGain { get; private set; }

    public CombatDefense Defense
    {
        get
        {
            if (defense == null) defense = GetComponent<CombatDefense>();
            if (defense == null) defense = gameObject.AddComponent<CombatDefense>();
            return defense;
        }
    }

    /// <summary>开局把血量拉满，并把抗性列表转成字典，运行时只查表不改列表。</summary>
    private void Awake()
    {
        currentHp = maxHp;      // 开局满血

        if (defense == null) defense = GetComponent<CombatDefense>();
        if (defense == null) defense = gameObject.AddComponent<CombatDefense>();

        resistTable = new Dictionary<DamageType, float>();
        for (int i = 0; i < resists.Count; i++)
        {
            resistTable[resists[i].type] = resists[i].value;
        }
    }

    /// <summary>外部无敌开关（如闪避）：为真时 <see cref="TakeDamage"/> 直接返回，不掉血、不广播受击事件、不判死。
    /// <para>为什么放在 Health 上而不是在敌人那边判断："打不动"是受击方的属性，
    /// 所有攻击途径（近战、法球、大招、脚本直接调用）都经过 TakeDamage，一处挡住就是全部挡住。
    /// 注意它不影响索敌：敌人照样能锁定玩家，只是打上去没反应 —— 这正是需求。</para></summary>
    public bool Invulnerable { get; set; }

    #region TakeDamage(DamageInfo)：推荐入口，走完整管线

    /// <summary>承受一次伤害。暴击、抗性、取整都交给 DamagePipeline 算，这边只负责扣血和广播。正式伤害一律走这个重载。（参数 info：这一刀的完整描述（基础值、暴击率、暴击倍率、伤害类型）。由攻击方在命中瞬间构造，受击方不改它。）</summary>
    public void TakeDamage(DamageInfo info) => TryTakeDamage(info);

    // 只有实际结算的命中才播放命中特效、回能。
    public bool TryTakeDamage(DamageInfo info, CombatDefense sourceCast = null)
    {
        if (IsDead) return false;     // 尸体不再接受伤害，避免死后还被连招刷日志
        if (Invulnerable) return false;   // 无敌期间完全不吃伤害，也不广播受击事件（否则玩家会被打进受击）
        // 暴击判定必须从管线的 out 参数拿，不能在这里再摇一次。
        bool isCrit;
        LastDamageRageGain = info.rageGain;
        float amount = DamagePipeline.Calculate(info, resistTable, out isCrit);
        info.critResolved = true;
        info.wasCritical = isCrit;
        if (defense != null && defense.TryDefendIncoming(info, sourceCast)) return false;
        ApplyDamage(amount, info.type, info.attacker, isCrit);
        // 施法前摇被打断时，CombatDefense 已经处理了“打断 + Hit”表现。
        // 这一击不再追加普通韧性结算，避免低韧性时又触发一段破韧昏厥。
        if (defense != null && !defense.ConsumeSuppressedPoiseDamage())
            defense.ReceivePoiseDamage(info.poiseDamage > 0f ? info.poiseDamage : amount * 0.25f, false);
        return amount > 0f;
    }

    #endregion

    #region ApplyDamage：扣血 → 报事件 → 判死

    /// <summary>两个 TakeDamage 重载最终都落到这里，保证"扣血 → 广播 → 判死" 这套流程只写一遍。
    /// <param name="amount">最终伤害值，调用方保证已算完暴击与抗性。</param>
    /// <param name="type">伤害类型，仅用于透传给 OnDamaged 的订阅方（做元素特效、伤害数字颜色）。</param>
    /// <param name="attacker">造成这次伤害的对象（可能是 null，比如场景伤害）。透传给 OnDamaged 与 OnDeath 的订阅方，用来做仇恨记录、击杀归属、死亡表现朝向攻击者。</param>
    /// <param name="isCrit">这一下是否走了暴击倍率。只用来决定表现（飘字字号），不参与任何数值计算。</param>
    /// </summary>
    private void ApplyDamage(float amount, DamageType type, GameObject attacker, bool isCrit)
    {
        if (IsDead) return;     // 已经死了就别再扣，防负数

        currentHp -= amount;
        beAtttacked = true;
        if (defense == null || (!defense.CastReleased && !defense.ConsumeSuppressedHitStun())) IsHitsTun();
        if (currentHp <= 0f) currentHp = 0f;    // 夹到 0，避免血条算出负比例


        OnDamaged?.Invoke(amount, type, attacker);
        OnAnyDamaged?.Invoke(this, amount, type, attacker, isCrit);

        if (currentHp <= 0f)
        {
            OnDeath?.Invoke();
        }
    }

    #endregion

    [Tooltip("最大生命值，开局按它拉满，也决定血条比例。")]
    [SerializeField] private float maxHp = 100f;

    /// <summary> 是否被攻击过。 防御性的前置判断，避免"没判定过命中"也去掷骰子；一旦打过一次就恒为 true， 所以它不表示"这一帧正在挨打"，只表示"这个 Health 已经进入过战斗流程"。 </summary>
    private bool beAtttacked;

    // [受击] 僵直用"截止时间"表示，不用 bool：bool 需要有人在正确的时候改回 false，
    // 而那个"正确的时候"没人负责（状态机只做调度、不做计时），漏一次就是永久僵直。
    // 换成时间戳后，判定只是一次比较，自己会过期，不需要任何人记得来复位。

    /// <summary> 受击僵直时长（秒）。 默认 0.35：够看清"被打了一下"的反馈，又短到不至于吃掉一次操作。 注意它【不受韧性影响】：韧性只决定"这次会不会僵直"，僵直一旦触发，长度就固定是它。 </summary>
    [Tooltip("受击僵直时长（秒）。韧性只决定会不会僵直，僵直一旦触发就固定这么久。")]
    [SerializeField] private float stunDuration = 0.35f;

    /// <summary> 僵直到什么时候为止（Time.time 时间戳），0 表示没在僵直。 只有 IsHitsTun / StopHitsTun 写它，判定统一走 HitsTun。 </summary>
    private float hitsTunUntil;

    // [受击] 全工程判断"这个角色现在能不能动"的唯一入口：
    // 玩家由 PlayerController.DecideState 读它决定要不要进 Hit；
    // 将来敌人要受击打断，也应该读同一个入口，不要在别处另算一套。
    /// <summary> 是否正处于受击僵直中。 这是一个【即时计算】的属性，不是缓存值：每帧读都是拿当前时间和截止时间比，所以不需要谁来"更新"它。 调用方只需要问"现在能不能动"，不用关心它什么时候结束。 </summary>
    public bool HitsTun => Time.time < hitsTunUntil;

    /// <summary> 韧性，不陷入僵直的概率 </summary>
    [Tooltip("韧性--被击中后不被僵直的概率")]
    [Range(0f, 1f)]
    [SerializeField] private float tenacity = 0.6f;

    // [受击] 僵直的触发点，由 ApplyDamage 在【扣完血之后、判死之前】调用，完整顺序是：
    // 扣血 → 置 beAtttacked → 判僵直 → 夹血到 0 → 广播 OnDamaged → 判死 → 广播 OnDeath。
    // 放在这个位置的原因：不管这一下打没打死，受击反应都该先发生，死亡由后面的判死单独处理。
    /// <summary> 掷一次骰子，决定这一下是否让目标僵直。 规则：没判定过命中就不算（beAtttacked 是防御性的前置判断）；tenacity ≥ 摇出的随机数就【不僵直】 —— 所以 tenacity 是"抗僵直概率"，默认 0.6 表示六成情况挨打不僵直、只有四成会被打断动作。 为什么放在 Health 而不是每个角色自己算：僵直是所有受击者共有的属性（玩家、敌人、以后任何带血的东西），挂上 Health 就自动具备，不用每个角色复制一遍判定。 </summary>
    public void IsHitsTun()
    {
        if(!beAtttacked) return;
        if (Random.value < tenacity) return;
        hitsTunUntil = Time.time + stunDuration;
    }

    // [受击] 平时【不需要】调用它 —— 僵直会自己过期。留给这些场合：复活、进入无敌帧、
    // 剧情/演出要强制解控、或者以后做"霸体"时主动取消当前僵直。
    /// <summary> 立刻解除僵直（把截止时间清零）。 注意它不是"僵直结束"的常规路径，常规路径是时间到、HitsTun 自动变 false；这个方法只用于外部强制解控。 </summary>
    public void StopHitsTun() => hitsTunUntil = 0f;

    /// <summary>死亡判定占位方法：现在只有一句"没死就返回"，还没有内容。
    /// <para>它被设计成"主动问一次：我死了吗"，适合在不需要订阅事件的地方用
    /// （例如某个系统每帧想知道这一帧是不是刚死）。真正的死亡广播仍然是 <see cref="OnDeath"/>，
    /// 死亡表现（动画、淡出、失活）都应该订阅它，而不是轮询这个方法。</para>
    /// <para>注意：方法名是 <c>IsOnDead</c>，但返回类型是 void —— 它不返回值，
    /// 想拿结果的调用方应该直接用 <see cref="IsDead"/> 属性。</para>
    /// </summary>
    public void IsOnDead()
    {
        if(!IsDead) return;

    }
}
