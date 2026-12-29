using UnityEngine;

/// <summary>共享的闪避、弹反、韧性和昏厥结算组件。</summary>
public sealed class CombatDefense : MonoBehaviour
{
    public enum DefenseMode { None, Dodge, PerfectDodge, Parry }

    [Header("韧性")]
    [InspectorName("韧性上限 / Max Poise")]
    [Tooltip("初始韧性和韧性上限。降至 0 时进入昏厥，昏厥结束后回满。")]
    [Min(1f)] [SerializeField] private float maxPoise = 100f;
    [InspectorName("韧性恢复延迟 / Poise Recovery Delay")]
    [Tooltip("最近一次损失韧性后，等待多少秒才开始自动恢复韧性。")]
    [Min(0f)] [SerializeField] private float poiseRecoveryDelay = 1.2f;
    [InspectorName("韧性每秒恢复 / Poise Recovery Per Second")]
    [Tooltip("满足恢复条件后每秒恢复的韧性点数。设为 0 可关闭自然恢复。")]
    [Min(0f)] [SerializeField] private float poiseRecoveryPerSecond = 18f;
    [InspectorName("破韧昏厥时长 / Stagger Duration")]
    [Tooltip("韧性耗尽后的昏厥时长（秒）。也用于计算技能被弹反时的硬直。")]
    [Min(0f)] [SerializeField] private float staggerDuration = 2.5f;
    [InspectorName("昏厥结束前韧性恢复时间 / Stagger Recovery Lead Time")]
    [Tooltip("昏厥结束前多少秒开始恢复韧性。恢复会在昏厥结束的瞬间刚好回满。填 0 表示昏厥结束时瞬间回满。")]
    [Min(0f)] [SerializeField] private float staggerRecoveryLeadTime = 0.8f;
    [InspectorName("弹反韧性伤害 / Parry Poise Damage")]
    [Tooltip("弹反成功时对攻击者造成的韧性伤害，也作为自身被弹反时的最低韧性损失。")]
    [Min(0f)] [SerializeField] private float parryPoiseDamage = 45f;
    [InspectorName("弹反打断概率 / Parry Interrupt Chance")]
    [Tooltip("弹反成功后实际打断施法的概率。韧性扣除不受此概率影响。")][Range(0f,1f)] [SerializeField] private float parryInterruptChance = 0.6f;
    [InspectorName("弹反顿帧时长 / Parry Freeze Duration")][Tooltip("弹反成功后双方停止几秒。使用非缩放时间，不影响冷却计时。")][Min(0f)] [SerializeField] private float parryFreezeDuration = 0.08f;
    [InspectorName("弹反震屏强度 / Parry Shake Strength")][Tooltip("弹反成功时镜头冲击的强度。")][Min(0f)] [SerializeField] private float parryShakeStrength = 0.12f;
    [InspectorName("弹反震屏时长 / Parry Shake Duration")][Tooltip("镜头冲击快速衰减回原轨道的时间。")][Min(0f)] [SerializeField] private float parryShakeDuration = 0.18f;
    [InspectorName("弹反白闪时长 / Parry White Flash Duration")][Tooltip("弹反成功时屏幕白闪持续时间，按秒填写。")][Min(0f)] [SerializeField] private float parryWhiteFlashDuration = 0.04f;
    [InspectorName("弹反白闪亮度 / Parry White Flash Brightness")][Tooltip("暴击弹反白闪的透明度。0 为不可见，1 为完全白色。")][Range(0f, 1f)] [SerializeField] private float parryWhiteFlashBrightness = 0.85f;
    [Tooltip("弹反接触点火花特效预制体，可留空。")][SerializeField] private GameObject parryImpactPrefab;
    [Header("弹反音效")]
    [InspectorName("弹反音效 / Parry Sfx")][Tooltip("成功触发弹反时播放的音效。留空则不播放。")][SerializeField] private AudioClip parrySfx;
    [InspectorName("弹反音效延迟 / Parry Sfx Delay")][Tooltip("弹反音效延迟，从弹反成功这一帧开始计时。")][SerializeField, Min(0f)] private float parrySfxDelay;

    private EnemyController enemyAi;

    private float poise;
    private float lastPoiseHitAt = -999f;
    private float stunnedUntil;
    private float poiseBreakUntil;
    private float staggerRecoveryStart;
    private bool staggerRecoveryPending;
    private bool wasStunned;
    private float defenseUntil;
    private float counterableUntil;
    private bool casting, castInvulnerable, deferredBreak;
    private bool poiseLocked;
    private bool suppressNextPoiseDamage;
    private bool suppressNextHitStun;
    private float releaseAt;
    public uint CastId { get; private set; }
    public bool CastInterrupted { get; private set; }
    public bool CastReleased => casting && !CastInterrupted && Time.time >= releaseAt;

    public void BeginPlayerCast(float windup, bool parryable, bool invulnerable = false)
    {
        ClearDefense();
        CastId++;
        casting = true;
        CastInterrupted = false;
        castInvulnerable = invulnerable;
        suppressNextPoiseDamage = false;
        suppressNextHitStun = false;
        releaseAt = Time.time + Mathf.Max(0f, windup);
        counterableUntil = parryable ? releaseAt : 0f;
    }

    public void EndPlayerCast()
    {
        casting = false;
        CastInterrupted = false;
        counterableUntil = 0f;
        suppressNextPoiseDamage = false;
        suppressNextHitStun = false;
        if (!deferredBreak) return;
        deferredBreak = false;
        StartStagger(staggerDuration, true);
        wasStunned = true;
    }
    private DefenseMode defenseMode;

    public float MaxPoise => maxPoise;
    public float CurrentPoise => poise;
    public bool IsStunned => Time.time < Mathf.Max(stunnedUntil, poiseBreakUntil);
    public bool IsInvulnerable => (CastReleased && castInvulnerable) || Time.time < defenseUntil && (defenseMode == DefenseMode.Dodge || defenseMode == DefenseMode.PerfectDodge);
    public bool IsParrying => defenseMode == DefenseMode.Parry && Time.time < defenseUntil;
    public bool IsPerfectDodge => defenseMode == DefenseMode.PerfectDodge && Time.time < defenseUntil;
    public bool IsCounterable => Time.time < counterableUntil;

    private void Awake() => poise = maxPoise;

    private void Update()
    {
        if (defenseMode != DefenseMode.None && Time.time >= defenseUntil)
            ClearDefense();
        if (counterableUntil > 0f && Time.time >= counterableUntil)
            counterableUntil = 0f;

        bool stunned = IsStunned;
        // 破韧恢复必须等 IsStunned 结束后才能收尾，不能依赖上一帧的 wasStunned，
        // 因为状态机可能在同一帧重新进入受击状态。
        if (!stunned && staggerRecoveryPending && Time.time >= poiseBreakUntil)
        {
            // 恢复阶段已经按时间推进。这里只做最后的浮点误差修正。
            poise = Mathf.Max(poise, maxPoise - 0.01f);
            poise = maxPoise;
            lastPoiseHitAt = Time.time;
            staggerRecoveryPending = false;
        }
        wasStunned = stunned;

        // 破韧昏厥的后段开始恢复，按剩余时间计算速度，保证昏厥结束时刚好回满。
        if (!poiseLocked && staggerRecoveryPending && stunned && poise < maxPoise && Time.time >= staggerRecoveryStart)
        {
            float remaining = Mathf.Max(0.001f, poiseBreakUntil - staggerRecoveryStart);
            poise = Mathf.MoveTowards(poise, maxPoise, maxPoise / remaining * Time.deltaTime);
        }
        // 普通掉韧则按恢复延迟持续恢复。
        if (!poiseLocked && !stunned && !deferredBreak && poise > 0f && poise < maxPoise
            && poiseRecoveryPerSecond > 0f
            && Time.time >= lastPoiseHitAt + poiseRecoveryDelay)
        {
            poise = Mathf.MoveTowards(poise, maxPoise, poiseRecoveryPerSecond * Time.deltaTime);
        }
    }

    public void BeginDodge(float duration, bool perfect)
    {
        defenseMode = perfect ? DefenseMode.PerfectDodge : DefenseMode.Dodge;
        defenseUntil = Time.time + Mathf.Max(0f, duration);
    }

    public void BeginParry(float duration)
    {
        defenseMode = DefenseMode.Parry;
        defenseUntil = Time.time + Mathf.Max(0f, duration);
    }

    public void BeginCounterable(float duration)
    {
        defenseMode = DefenseMode.None;
        defenseUntil = 0f;
        counterableUntil = Time.time + Mathf.Max(0f, duration);
    }

    public void ClearDefense()
    {
        defenseMode = DefenseMode.None;
        defenseUntil = 0f;
        counterableUntil = 0f;
    }

    public void BindEnemy(EnemyController enemy) => enemyAi = enemy;

    public bool TryDefendIncoming(DamageInfo info, CombatDefense sourceCast = null)
    {
        if (IsStunned) return false;
        if (IsInvulnerable) return true;
        // 按命中时刻锁存结果，避免下一帧刚好越过出手时间而漏掉打断。
        if (casting && !CastReleased && !CastInterrupted && info.baseDamage > 0f)
        {
            bool interrupted = !IsCounterable || info.attacker == null ||
                ResolveCounter(info.attacker, info, applyStun: false, applyPoiseDamage: false);
            if (interrupted)
            {
                CastInterrupted = true;
                suppressNextPoiseDamage = true;
                suppressNextHitStun = true;
            }
            return false;
        }
        if (info.attacker == null) return false;
        // 前摇是否可打断由施法者决定，普攻也可以打断前摇。
        if (!casting && IsCounterable)
        {
            // 施法者被打断，来袭攻击仍然命中。交给 Health 扣血并广播一次伤害数字。
            ResolveCounter(info.attacker, info);
            return false;
        }
        if (IsParrying && info.canBeParried)
        {
            ParryAttacker(info.attacker, info);
            return true;
        }
        if (enemyAi == null || !enemyAi.isActiveAndEnabled) return false;
        if (enemyAi.IsDefending || enemyAi.IsChannelingPulse) return false;
        DefenseMode mode = sourceCast != null
            ? enemyAi.TakeSkillDefense(sourceCast)
            : enemyAi.RollDefense(info.canBeParried);
        if (mode == DefenseMode.None)
        {
            return enemyAi.ShouldEnterHit();
        }
        // 先退出旧连招，避免 EndCastWindup 清掉刚设置的无敌时间。
        float duration = enemyAi.ReactToAttack(mode, info.attacker.transform);
        enemyAi.MarkDefenseSuccess();
        if (mode == DefenseMode.Parry)
        {
            BeginParry(duration);
            ParryAttacker(info.attacker, info);
        }
        else BeginDodge(duration, mode == DefenseMode.PerfectDodge);
        return true;
    }

    public void ReceivePoiseDamage(float amount, bool parry, float multiplier = 1f,
                                   bool causeStagger = true)
    {
        if (amount <= 0f || (IsStunned && staggerRecoveryPending) || poiseLocked) return;
        lastPoiseHitAt = Time.time;
        float finalAmount = amount * Mathf.Max(1f, multiplier);
        poise = Mathf.Max(0f, poise - (parry ? Mathf.Max(finalAmount, parryPoiseDamage * Mathf.Max(1f, multiplier)) : finalAmount));
        if (poise <= 0f && causeStagger)
        {
            // 出手后仍扣韧性，破韧昏厥推迟到技能结束。
            if (CastReleased)
            {
                deferredBreak = true;
                return;
            }
            StartStagger(staggerDuration, true);
            wasStunned = true;
            ClearDefense();
        }
    }

    private void ParryAttacker(GameObject attacker, DamageInfo info)
    {
        TriggerParryFeedback(info.critResolved && info.wasCritical, attacker);
        if (attacker == null) return;
        CombatDefense other = attacker.GetComponentInParent<CombatDefense>();
        if (other == null) return;
        bool wasInCastWindup = other.casting && !other.CastReleased;
        bool castInterrupted = other.TryInterruptCastFromParry(parryInterruptChance);
        // 弹反命中施法前摇时，只按概率打断施法。不要再额外施加半段昏厥时长，
        // 否则 Hit 动画结束后玩家还会被锁在原地一到两秒。
        if (parryImpactPrefab != null)
        {
            Vector3 point = (transform.position + other.transform.position) * 0.5f + Vector3.up;
            VfxPool.Play(parryImpactPrefab, point, Quaternion.identity, Vector3.one);
        }
        if (other.CastReleased) return;
        other.ClearDefense();
        float criticalMultiplier = info.critResolved && info.wasCritical ? Mathf.Max(1f, info.critMultiplier) : 1f;
        other.ReceivePoiseDamage(parryPoiseDamage, true, criticalMultiplier,
            causeStagger: !wasInCastWindup);
        if (wasInCastWindup && castInterrupted)
            other.ClearHitStun();
        // 普通攻击被弹反仍播放 Hit。技能前摇只有实际抽中打断概率时才播放 Hit，
        // 概率未触发时继续施法，不额外抢占状态机。
        if (!wasInCastWindup || castInterrupted)
        {
            PlayerController player = other.GetComponent<PlayerController>();
            if (player != null)
                player.PlayParriedHit();

            EnemyController enemy = other.GetComponent<EnemyController>();
            if (enemy != null)
                enemy.PlayParriedHit();
        }
    }

    private bool ResolveCounter(GameObject attacker, DamageInfo info,
                                bool applyStun = true, bool applyPoiseDamage = true)
    {
        counterableUntil = 0f;
        // 施法者被攻击时只是“施法被打断”，不能把这次受击表现成玩家成功弹反。
        // 只有玩家作为攻击者打断敌人前摇时，才触发顿帧、震屏和暴击白闪。
        PlayerController attackerPlayer = attacker != null
            ? attacker.GetComponentInParent<PlayerController>() : null;
        if (attackerPlayer != null)
            TriggerParryFeedback(info.critResolved && info.wasCritical, attacker);
        if (applyPoiseDamage)
            ReceivePoiseDamage(parryPoiseDamage, true);
        bool interrupted = UnityEngine.Random.value <= parryInterruptChance;
        if (interrupted && applyStun) Stun(staggerDuration);

        bool wasCasting = casting && !CastReleased;
        PlayerController player = GetComponent<PlayerController>();
        if (player != null && (!wasCasting || interrupted))
            player.PlayParriedHit();

        EnemyController enemy = GetComponent<EnemyController>();
        if (enemy != null && (!wasCasting || interrupted))
            enemy.PlayParriedHit();

        if (attackerPlayer != null)
            attackerPlayer.OpenCounterWindow(GetComponentInParent<Health>());
        return interrupted;
    }

    /// <summary>弹反命中施法者时，按弹反方设置的概率打断前摇，不附加额外硬直。</summary>
    private bool TryInterruptCastFromParry(float chance)
    {
        if (!casting || CastReleased || CastInterrupted) return false;
        if (Random.value > Mathf.Clamp01(chance)) return false;
        CastInterrupted = true;
        return true;
    }

    private void TriggerParryFeedback(bool critical, GameObject attacker = null)
    {
        AudioClip clip = parrySfx;
        if (clip == null && attacker != null)
        {
            CombatDefense attackerDefense = attacker.GetComponentInParent<CombatDefense>();
            if (attackerDefense != null) clip = attackerDefense.parrySfx;
        }
        if (clip != null)
            CombatAudio.PlayDelayed(clip, transform.position, parrySfxDelay);
        EnemyController.FreezeAllForSeconds(parryFreezeDuration);
        CombatFreeze.FreezeForSeconds(parryFreezeDuration);
        CameraController camera = Camera.main != null ? Camera.main.GetComponent<CameraController>() : null;
        if (camera == null) camera = FindFirstObjectByType<CameraController>();
        if (camera != null)
            camera.PlayParryFeedback(parryShakeStrength, parryShakeDuration,
                critical ? parryWhiteFlashDuration : 0f, parryWhiteFlashBrightness);
    }

    public void Stun(float duration) => StartStagger(duration, false);

    /// <summary>取消普通受击硬直，供闪避抢占 Hit 状态使用。破韧恢复截止时间不改，避免闪避把破韧恢复流程提前结束。</summary>
    public void ClearHitStun() => stunnedUntil = 0f;

    /// <summary>读取并清除一次“前摇被打断”产生的韧性结算抑制标记。</summary>
    public bool ConsumeSuppressedPoiseDamage()
    {
        bool value = suppressNextPoiseDamage;
        suppressNextPoiseDamage = false;
        return value;
    }

    /// <summary>读取并清除一次前摇被打断产生的普通受击硬直抑制标记。</summary>
    public bool ConsumeSuppressedHitStun()
    {
        bool value = suppressNextHitStun;
        suppressNextHitStun = false;
        return value;
    }

    private void StartStagger(float duration, bool poiseBreak)
    {
        if (poiseBreak) poise = 0f;
        float end = Time.time + Mathf.Max(0f, duration);
        if (poiseBreak) poiseBreakUntil = Mathf.Max(poiseBreakUntil, end);
        stunnedUntil = Mathf.Max(stunnedUntil, end);
        float lead = Mathf.Clamp(staggerRecoveryLeadTime, 0f, Mathf.Max(0f, duration));
        if (poiseBreak) staggerRecoveryStart = poiseBreakUntil - lead;
        // 破韧后的普通硬直叠加不能覆盖破韧恢复状态。
        staggerRecoveryPending = staggerRecoveryPending || poiseBreak;
    }

    /// <summary>锁定韧性数值。敌人大招持续期间使用，结束后恢复正常扣除与恢复。</summary>
    public void SetPoiseLocked(bool locked) => poiseLocked = locked;
    public bool IsPoiseLocked => poiseLocked;

    public void ResetPoise() { poise = maxPoise; stunnedUntil = 0f; poiseBreakUntil = 0f; staggerRecoveryStart = 0f; staggerRecoveryPending = false; wasStunned = false; deferredBreak = false; counterableUntil = 0f; poiseLocked = false; suppressNextPoiseDamage = false; suppressNextHitStun = false; }
}


