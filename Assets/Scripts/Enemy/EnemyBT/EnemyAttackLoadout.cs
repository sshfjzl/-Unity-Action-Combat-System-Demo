using System.Collections.Generic;
using UnityEngine;

/// <summary>真空期的三种来路。倍率不同，基础时长是同一个（敌人身上的总真空时间）。</summary>
public enum VacuumReason
{
    /// <summary>刚进入攻击范围、还没出过手：先愣一下（倍率 0.5）。</summary>
    EngageStart,

    /// <summary>一套动作完整演完：正常节奏（倍率取这一招自己的成功倍率，默认 1.0）。</summary>
    CastSuccess,

    /// <summary>选中了但一直没能放出去，超时放弃：白忙一场，且这一招不进 CD（倍率默认 0.7）。</summary>
    GiveUp,
}

/// <summary>攻击装载：一个敌人身上所有「攻击方式」的运行时计时器。三种时间刻意分开，因为它们的作用完全不同：每招的 CD（EnemyAttackDefinition.cooldown）：这一招用完多久能再用。近战和远程各算各的，互不影响。真空期：不管用哪一招，用完之后整只敌人在这段时间里都不出手，进入待机。基础时长来自 TotalVacuum，再乘一次「状况倍率」—— 开战 0.5 / 成功 1.0 / 放弃 0.7。所以它是「状态」而不是「招式属性」。放弃：超时没放出去，只进真空期、不进 CD，下次还能立刻选同一招。这个类本身不驱动任何东西，只是被行为树节点每帧问一次「现在能打吗」。计时全部用 Time.time 的绝对时刻，不用累加 delta，暂停/跳帧都不会跑偏。</summary>
public class EnemyAttackLoadout : MonoBehaviour
{

    /// <summary>每招「下次可用的时刻」，和 attacks 一一对应。懒分配，列表变了会自动重建。</summary>
    private float[] nextReadyAt;

    /// <summary>真空期结束的时刻。当前时间小于它就是「还在真空期」。</summary>
    private float vacuumUntil;

    [Header("攻击结束后的间歇")]
    [Tooltip("每轮攻击结束时选择走位的概率。0 始终待机，0.5 为 50%，1 始终尝试走位。间歇持续 1～2 秒。")]
    [Range(0f, 1f)] [SerializeField] private float recoveryMoveChance = 0.5f;
    [Tooltip("攻击间歇的走位速度（米/秒）。身体面向目标，移动偏角在左右各 60° 内随机选取一次。设为 0 原地待机。")]
    [Min(0f)] [SerializeField] private float recoveryMoveSpeed = 1.5f;
    [Tooltip("间歇走位时与目标保留的水平距离（米）。接近该距离后停步，仍面向目标。")]
    [Min(0f)] [SerializeField] private float recoveryStopDistance = 1.5f;
    private bool recovering;
    public bool IsRecovering => recovering && IsInVacuum;
    public float RecoveryYaw { get; private set; }
    public float RecoverySpeed { get; private set; }
    public float RecoveryStopDistance => recoveryStopDistance;

    public float BeginRecovery()
    {
        float seconds = Random.Range(1f, 2f);
        recovering = true;
        vacuumUntil = Time.time + seconds;
        bool walk = recoveryMoveChance >= 1f || Random.value < recoveryMoveChance;
        RecoverySpeed = walk ? recoveryMoveSpeed : 0f;
        RecoveryYaw = walk ? Random.Range(-60f, 60f) : 0f;
        return seconds;
    }


    /// <summary>正在演的这一招的下标；没在演就是 -1。</summary>
    private int activeIndex = -1;

    /// <summary>随机挑招用的临时容器，避免每次挑选都分配新 List。</summary>
    private readonly List<int> candidates = new List<int>(4);
    private int nextAttackIndex;

    /// <summary>同物体上的敌人控制器，用来读总真空时间。懒取，不拖也能用。</summary>
    private EnemyController controller;

    /// <summary>敌人控制器。取不到就返回 null，真空期会按 0 秒处理而不是崩。</summary>
    private EnemyController Controller =>
        controller != null ? controller : (controller = GetComponent<EnemyController>());

    /// <summary>正在演的这一招的定义。没在演时为 null。</summary>
    public EnemyAttackDefinition ActiveAttack { get; private set; }

    /// <summary>是否还在真空期（整只敌人不许出手）。</summary>
    public bool IsInVacuum => Time.time < vacuumUntil;

    /// <summary>真空期还剩多少秒。给调试和「待机分支」用。</summary>
    public float VacuumRemaining => Mathf.Max(0f, vacuumUntil - Time.time);

    /// <summary>选中一招后最多等多久还没放出去就放弃（秒）。</summary>
    public float EngageTimeout => engageTimeout;

    /// <summary>伪瞬移的最短距离（米）。</summary>
    public float BlinkMinDistance => blinkMinDistance;

    /// <summary>伪瞬移的最长距离（米）。</summary>
    public float BlinkMaxDistance => blinkMaxDistance;

    /// <summary>伪瞬移相对目标方向的随机偏角（度，左右各这么多）。</summary>
    public float BlinkAngle => blinkAngle;

    /// <summary>两次伪瞬移之间的最小间隔（秒）。</summary>
    public float BlinkInterval => blinkInterval;

    /// <summary>伪瞬移的移动速度（米/秒）。</summary>
    public float BlinkSpeed => blinkSpeed;

    /// <summary>[BT] 瞬移之后先正常走多少秒，再考虑下一次瞬移。</summary>
    public float WalkWindow => Mathf.Max(0f, walkWindow);

    /// <summary>一次贴近允许的最大瞬移次数；0 表示不限。</summary>
    public int BlinkMaxCount => blinkMaxCount;

    /// <summary>调试开关：是否打印伪瞬移日志。</summary>
    public bool LogBlink => logBlink;

    /// <summary>是否已经"开过战"——用来保证开战那 0.5 倍率的真空期一场战斗只触发一次。进攻击范围时置 true；彻底丢失目标（不是换目标、也不是暂时看不见）时由 ResetEngage 清回 false，这样下一次遭遇又是"先愣一下"。</summary>
    public bool EngagedOnce { get; private set; }

    /// <summary>标记已开战，之后不再重复触发开战真空期。</summary>
    public void MarkEngaged() => EngagedOnce = true;

    /// <summary>彻底脱战：下次再遇到目标时重新算一次开战真空期。</summary>
    public void ResetEngage() => EngagedOnce = false;

    /// <summary>攻击表里有几条。</summary>
    public int Count => attacks != null ? attacks.Count : 0;

    /// <summary>安全取下标的某一招，越界返回 null。</summary>
    public EnemyAttackDefinition Get(int index)
        => (index >= 0 && index < Count) ? attacks[index] : null;

    /// <summary>保证计时数组和攻击表等长。为什么不在 Awake 里一次分配：资产是运行时可以改的（调试时往列表里拖东西），这里每次用之前对一下长度，比监听列表变化省事。</summary>
    private void EnsureTimers()
    {
        if (nextReadyAt == null || nextReadyAt.Length != Count) nextReadyAt = new float[Count];
    }

    /// <summary>第招现在能不能用（只看 CD，不看范围和真空期）。</summary>
    public bool IsReady(int index)
    {
        EnsureTimers();
        return index >= 0 && index < Count && attacks[index] != null && Time.time >= nextReadyAt[index];
    }

    /// <summary>水平距离（忽略 y）。用水平距离而不是直线距离，是因为敌人和玩家常常踩在不同高度的地面/坡上，按 3D 距离算会出现「明明在眼前却够不着」。</summary>
    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    /// <summary>第招此刻是否「够得着」——目标在它的可释放范围内。注意用的是 castRange，不是伤害范围：伤害范围只决定打不打得到，不决定能不能放。</summary>
    public bool IsInCastRange(int index, Vector3 from, Transform target)
    {
        EnemyAttackDefinition a = Get(index);
        if (a == null || target == null) return false;
        return FlatDistance(from, target.position) <= a.castRange;
    }

    /// <summary>第招此刻是否「打得到」——目标在它的可造成伤害范围内。和 IsInCastRange 是两个问法：前者问「放得出去吗」（castRange），这里问「放出去还算不算打到」（damageRange，目标脱离即失效）。</summary>
    public bool IsInDamageRange(int index, Vector3 from, Transform target)
    {
        EnemyAttackDefinition a = Get(index);
        if (a == null || target == null) return false;
        return FlatDistance(from, target.position) <= a.damageRange;
    }

    /// <summary>在冷却结束且距离合适的招式中轮换。</summary>
    public int PickRandomIndex(Vector3 from, Transform target)
    {
        if (IsInVacuum || target == null) return -1;
        EnsureTimers();

        candidates.Clear();
        for (int i = 0; i < Count; i++)
        {
            EnemyAttackDefinition a = attacks[i];
            // 标记为大招的招式不属于普通随机攻击池，避免行为树先播放动画再因怒气不足而空放。
            if (a == null || a.isUltimate || !IsReady(i)) continue;
            if (FlatDistance(from, target.position) <= a.castRange) candidates.Add(i);
        }

        return PickNextReady();
    }

    /// <summary>掷骰挑一招，不看距离，只看 CD 和真空期。为什么需要它：目标在总攻击范围内、但离所有招都还够不着的时候， 「按范围挑」会一招都挑不出来 —— 那样就永远走不到「瞬移贴脸」那一步，敌人只会用普通速度慢慢挪过去，瞬移形同不存在。所以先用这一版随便挑一招，挑中之后再去判断够不够得着。</summary>
    public int PickRandomReadyIndex()
    {
        if (IsInVacuum) return -1;
        EnsureTimers();

        candidates.Clear();
        for (int i = 0; i < Count; i++)
        {
            if (attacks[i] != null && !attacks[i].isUltimate && IsReady(i)) candidates.Add(i);
        }

        return PickNextReady();
    }

    public int PickUltimateReadyIndex()
    {
        EnsureTimers();
        EnemyRage rage = GetComponent<EnemyRage>();
        if (rage == null || !rage.IsReady || IsInVacuum) return -1;
        candidates.Clear();
        for (int i = 0; i < Count; i++)
            if (attacks[i] != null && attacks[i].isUltimate && IsReady(i)) candidates.Add(i);
        return PickNextReady();
    }

    // 按原始下标轮换，避免候选列表随冷却变化时一直跳过普攻。
    private int PickNextReady()
    {
        if (candidates.Count == 0) return -1;
        int selected = candidates[0];
        foreach (int index in candidates)
        {
            if (index < nextAttackIndex) continue;
            selected = index;
            break;
        }
        nextAttackIndex = (selected + 1) % Count;
        return selected;
    }

    /// <summary>老的「按顺序挑第一招」版本，保留给旧的攻击节点用。新代码请用 PickRandomIndex。</summary>
    public int PickIndex(Vector3 from, Transform target)
    {
        if (IsInVacuum || target == null) return -1;
        EnsureTimers();

        for (int i = 0; i < Count; i++)
        {
            EnemyAttackDefinition a = attacks[i];
            if (a == null || a.isUltimate || !IsReady(i)) continue;
            if (FlatDistance(from, target.position) <= a.castRange) return i;
        }
        return -1;
    }

    /// <summary>标记「开始演第 index 招」。不在这里动 CD，CD 要等演完才上。</summary>
    public void Begin(int index)
    {
        activeIndex = index;
        ActiveAttack = Get(index);
    }

    /// <summary>只给「正在演的这一招」上 CD，不动真空期。和真空期拆开，是因为「成功」和「放弃」只差这一步 —— 放弃不写 CD。</summary>
    public void MarkCooldown()
    {
        if (ActiveAttack == null || activeIndex < 0) return;
        EnsureTimers();
        if (activeIndex < nextReadyAt.Length)
            nextReadyAt[activeIndex] = Time.time + Mathf.Max(0f, ActiveAttack.cooldown);
    }

    /// <summary>进入真空期：时长 = 敌人总真空时间 ×。</summary>
    public float EnterVacuum(float multiplier)
    {
        recovering = false;
        float baseTime = Controller != null ? Controller.TotalVacuum : 0f;
        float seconds = Mathf.Max(0f, baseTime) * Mathf.Max(0f, multiplier);
        vacuumUntil = Time.time + seconds;
        return seconds;
    }

    /// <summary>进入真空期，倍率按来路自动取：开战用敌人的开战倍率，成功/放弃用「正在演的这一招」上配的倍率。</summary>
    public float EnterVacuum(VacuumReason reason)
    {
        switch (reason)
        {
            case VacuumReason.CastSuccess:
                return BeginRecovery();
            case VacuumReason.GiveUp:
                return EnterVacuum(ActiveAttack != null ? ActiveAttack.giveUpMultiplier : 1f);
            default:
                return EnterVacuum(Controller != null ? Controller.EngageVacuumMultiplier : 1f);
        }
    }

    /// <summary>这一招没事了、要开始下一招之前先「愣一下」：进开战倍率的真空期。由交战节点在「刚进攻击范围、还没出过手」时调用一次。</summary>
    public void EnterEngageVacuum() => EnterVacuum(VacuumReason.EngageStart);

    /// <summary>本轮出手完成，记冷却并清理当前招式。</summary>
    public bool FinishSuccess()
    {
        if (ActiveAttack == null)
        {
            ClearActive();
            return false;
        }

        MarkCooldown();
        // 持续施法从出手算冷却，间歇由最后一震启动。
        if (Controller == null || !Controller.IsChannelingPulse)
            EnterVacuum(VacuumReason.CastSuccess);
        ClearActive();
        return true;
    }

    /// <summary>一次攻击失败收尾（超时没能放出去）：进真空期，但不写 CD。这样下次它还能立刻被重新选中，不会因为一次走位失误把技能锁死。</summary>
    public void GiveUp()
    {
        if (ActiveAttack != null) EnterVacuum(VacuumReason.GiveUp);
        ClearActive();
    }

    /// <summary>老接口：等同 FinishSuccess，保留给旧的攻击节点用。</summary>
    public void Finish() => FinishSuccess();

    /// <summary>清掉「正在演」的状态，不动任何计时器。被打断时用这个。</summary>
    public void ClearActive()
    {
        activeIndex = -1;
        ActiveAttack = null;
    }

    /// <summary>招式表，按顺序或随机挑选。</summary>
    [Tooltip("招式表，按顺序或随机挑选。")]
    [SerializeField] private List<EnemyAttackDefinition> attacks = new List<EnemyAttackDefinition>();

    /// <summary>两次出招之间的走动窗口（秒）。</summary>
    [Tooltip("接近目标时，瞬移落地或选择步行后维持普通移动的时间（秒）。攻击结束后的走位由 Recovery 参数控制。")]
    [SerializeField] private float walkWindow = 1f;

    /// <summary>交战超过这么久还没打到人就开始游走（秒）。</summary>
    [Tooltip("交战超过这么久还没打到人就开始游走（秒）。")]
    [SerializeField] private float engageTimeout = 8f;

    /// <summary>游走瞬移的最小距离（米）。</summary>
    [Tooltip("游走瞬移的最小距离（米）。")]
    [SerializeField] private float blinkMinDistance = 3f;

    /// <summary>游走瞬移的最大距离（米）。</summary>
    [Tooltip("游走瞬移的最大距离（米）。")]
    [SerializeField] private float blinkMaxDistance = 6f;

    /// <summary>瞬移的随机角度范围（度）。</summary>
    [Tooltip("接近目标时进场方向的最大左右偏角（度）。攻击间歇走位使用独立的左右各 60°。")]
    [SerializeField] private float blinkAngle = 120f;

    /// <summary>两次瞬移之间的间隔（秒）。</summary>
    [Tooltip("两次瞬移之间的间隔（秒）。")]
    [SerializeField] private float blinkInterval = 4f;

    /// <summary>瞬移的移动速度。</summary>
    [Tooltip("瞬移的移动速度。")]
    [SerializeField] private float blinkSpeed = 12f;

    /// <summary>一轮最多瞬移几次。</summary>
    [Tooltip("一轮最多瞬移几次。")]
    [SerializeField] private int blinkMaxCount = 3;

    /// <summary>是否打印瞬移日志，调参时打开。</summary>
    [Tooltip("是否打印瞬移日志，调参时打开。")]
    [SerializeField] private bool logBlink;
}
