using System.Collections.Generic;
using UnityEngine;

public partial class EnemyController
{
    /// <summary>朝向误差的余弦阈值。写成属性而不是 static 常量，是为了在 Inspector 里改 fireAngle 时立刻生效（含 Play 模式）。</summary>
    private float AimDot => Mathf.Cos(fireAngle * Mathf.Deg2Rad);

    /// <summary>放一颗法术弹。朝向没对准、或没配弹预制体时返回 false， runner 会下一帧重试，而不是把这一发跳过。这里的"生成"只是从池里取一颗已经存在的球并激活它 —— 球是开局就建好的（Awake 里预热 3 颗），不是每次 new 出来的。 Get 之后必须紧接着调 Launch 方法：前者只负责激活和清零，不调后者的话球的方向是零向量，会原地悬着等 6 秒超时销毁。（参数 target：攻击目标，调用方保证非 null。它的 position 就是脚底；segment：这一发用的动作下标，用来查 attackModes。）</summary>
    public bool CastSpell(Transform target, int segment)
    {
        if (target == null) return false;

        Vector3 dir = HorizontalDirection(target);
        if (dir != Vector3.zero && Vector3.Dot(transform.forward, dir) < AimDot) return false;

        Vector3 from = ResolveMuzzle();

        EnemyAttackDefinition attack = AttackLoadout != null ? AttackLoadout.ActiveAttack : null;
        EnemyAttackStyle style = attack != null ? attack.style : EnemyAttackStyle.Basic;
        EnemyRage rage = GetComponent<EnemyRage>();
        if (attack != null && attack.isUltimate && rage != null)
        {
            if (!rage.IsReady || !rage.TrySpend(attack.rageCost)) return false;
        }
        if (attack != null)
            CombatAudio.PlayDelayed(attack.castSfx, transform.position, attack.castSfxDelay);
        if (style == EnemyAttackStyle.PulseWave && dir != Vector3.zero)
            transform.rotation = Quaternion.LookRotation(dir);
        float damage = attack != null ? Mathf.Max(0f, attack.damage * attack.damageMultiplier) : 0f;
        if (style != EnemyAttackStyle.Basic)
            Debug.Log($"[{name}] 释放技能 {attack.attackName} / {style}", this);

        GameObject castFx = null;
        if (style != EnemyAttackStyle.Basic && attack != null && attack.effectPrefab != null)
        {
            SkillDefinitionBase.ResolveFxPose(transform, attack.effectPose,
                out Vector3 pos, out Quaternion rot, out Vector3 scale);
            castFx = VfxPool.Play(attack.effectPrefab, pos, rot, scale);
        }
        else if ((style == EnemyAttackStyle.Fan || style == EnemyAttackStyle.PulseWave ||
                  style == EnemyAttackStyle.ArcaneSlam) && missingEffects.Add(attack))
        {
            Debug.LogWarning($"[{name}] {attack.attackName} 未绑定 Effect Prefab，仍执行伤害判定。", attack);
        }

        if (style == EnemyAttackStyle.PulseWave)
        {
            if (attack.lockDuringPulse)
            {
                StopMove();
                IsChannelingPulse = true;
                if (attack.isUltimate && selfHealth != null && selfHealth.Defense != null)
                    selfHealth.Defense.SetPoiseLocked(true);
                logChannel = attack.logPulseHits;
                pulseFx = castFx != null ? castFx.GetComponent<VfxInstance>() : null;
                if (pulseFx != null) pulseFxId = pulseFx.PlaybackId;
            }
            StartCoroutine(CastPulseWave(damage, attack, ++pulseId, attack.lockDuringPulse));
            return true;
        }
        if (style == EnemyAttackStyle.ArcaneSlam)
            return CastArcaneSlam(damage, attack);

        VfxPool.PlayAt(muzzleFlash, from, muzzle != null ? muzzle.rotation : transform.rotation,
            attack != null ? attack.muzzleFxPose : null);

        if (orbPool == null)
        {
            if (!warnedNoOrbPool)
            {
                warnedNoOrbPool = true;
                Debug.LogWarning($"[{name}] 没有法术弹池，检查 Orb Prefab 有没有拖上", this);
            }

            return false;
        }

        if (style == EnemyAttackStyle.DashAttack && characterController != null)
        {
            Vector3 dash = dir * Mathf.Min(2.5f, attackRange * 0.35f);
            characterController.Move(dash);
        }

        if (style == EnemyAttackStyle.Fan)
        {
            Vector3 aim = FanAim(from, target);
            for (int lane = -1; lane <= 1; lane++)
            {
                SpellOrb shot = orbPool.Get(from, Quaternion.identity);
                shot.SetShotDamage(lane == 0 ? damage : damage * 0.65f);
                shot.LaunchFan(from, FanDirection(aim, attack, lane), gameObject,
                    attack.damageRange, attack.fanRadius, attack);
            }
            return true;
        }

        OrbMode mode = GetOrbMode(segment);
        if (mode == OrbMode.Drop)
        {
            SpellOrb drop = orbPool.Get(target.position, Quaternion.identity);
            if (attack != null) drop.SetShotDamage(damage);
            drop.LaunchDrop(target, gameObject, attack);

            return true;
        }

        SpellOrb orb = orbPool.Get(from, Quaternion.identity);
        if (attack != null) orb.SetShotDamage(damage);
        orb.LaunchStraight(from, target.position, gameObject, attack);

        return true;
    }

    private Vector3 FanAim(Vector3 from, Transform victim)
    {
        if (victim == null) return transform.forward;
        Vector3 aimPoint = victim.TryGetComponent<CharacterController>(out var body)
            ? body.bounds.center : victim.position + Vector3.up * 0.9f;
        Vector3 aim = aimPoint - from;
        return aim.sqrMagnitude > 0.0001f ? aim.normalized : transform.forward;
    }

    private static Vector3 FanDirection(Vector3 aim, EnemyAttackDefinition attack, int lane)
        => Quaternion.AngleAxis(lane * attack.fanHalfAngle, Vector3.up) * aim;

    private Vector3 SlamOrigin => transform.position + Vector3.up * 0.8f;

    // 特效在世界空间播放，施放后判定也固定在出手位置。
    private void GetPulseBox(EnemyAttackDefinition attack, out Vector3 center,
        out Quaternion rotation, out Vector3 size)
    {
        rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        size = new Vector3(Mathf.Max(0.1f, attack.pulseWidth),
            Mathf.Max(0.1f, attack.pulseHeight), Mathf.Max(0.1f, attack.damageRange));
        center = transform.position + rotation * new Vector3(0f, size.y * 0.5f, size.z * 0.5f);
    }

    public bool IsChannelingPulse { get; private set; }
    private uint pulseId, pulseFxId;
    private VfxInstance pulseFx;
    private bool logChannel;
    private readonly HashSet<Health> areaHits = new HashSet<Health>();

    private void EndPulse(bool interrupted)
    {
        if (!IsChannelingPulse) return;
        if (interrupted && logChannel)
            Debug.Log($"[真空脉冲 #{pulseId}] 施法中断（昏厥、死亡或禁用）", this);
        IsChannelingPulse = false;
        if (selfHealth != null && selfHealth.Defense != null)
            selfHealth.Defense.SetPoiseLocked(false);
        if (!interrupted && AttackLoadout != null) AttackLoadout.BeginRecovery();
        ++pulseId;
        // 特效可能已经回池并被另一名施法者复用。
        if (interrupted && pulseFx != null && pulseFx.PlaybackId == pulseFxId)
            pulseFx.StopAndRelease();
        pulseFx = null;
        SetWeaponVisible(false);
        locoState = null;
    }


    private System.Collections.IEnumerator CastPulseWave(float damage, EnemyAttackDefinition attack,
        uint id, bool channeling)
    {
        GetPulseBox(attack, out Vector3 center, out Quaternion rotation, out Vector3 size);
        int pulses = Mathf.Max(1, attack.pulseCount);
        float interval = Mathf.Max(0.01f, attack.pulseInterval);
        bool log = attack.logPulseHits;
        float start = Time.time;
        Health caster = selfHealth;
        var hit = areaHits;
        for (int pulse = 0; pulse < pulses; pulse++)
        {
            while (Time.time < start + pulse * interval)
            {
                if (EnemyController.AreEnemiesFrozen || CombatFreeze.IsFrozen) { yield return null; continue; }
                if (channeling && id != pulseId) yield break;
                yield return null;
            }
            while (EnemyController.AreEnemiesFrozen || CombatFreeze.IsFrozen) yield return null;
            if (channeling && id != pulseId) yield break;
            if (!isActiveAndEnabled || (caster != null && caster.IsDead) || (channeling && IsStunned))
            {
                if (channeling) EndPulse(true);
                yield break;
            }

            hit.Clear();
            int count = Physics.OverlapBoxNonAlloc(center, size * 0.5f, buffers, rotation,
                layer, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Health hp = buffers[i] != null ? buffers[i].GetComponentInParent<Health>() : null;
                if (hp == null || hp == caster || hp.IsDead || !hit.Add(hp)) continue;
                float before = hp.CurrentHp;
                bool applied = hp.TryTakeDamage(new DamageInfo(damage, 0f, 1f, DamageType.Yingyang,
                    gameObject, attack.poiseDamage > 0f ? attack.poiseDamage : damage * 0.65f, true));
                if (applied) CombatAudio.PlayDelayed(attack.hitSfx, hp.transform.position, attack.hitSfxDelay);
                if (log)
                {
                    string result = applied ? $"扣血 {before - hp.CurrentHp:F1}，剩余 {hp.CurrentHp:F1}" :
                        "未扣血（无敌、防御或伤害为零）";
                    Debug.Log($"[{attack.attackName} #{id}] 第 {pulse + 1}/{pulses} 震，{hp.name} {result}", this);
                }
            }
            if (log && hit.Count == 0)
                Debug.Log($"[{attack.attackName} #{id}] 第 {pulse + 1}/{pulses} 震，范围内无有效目标", this);
        }
        if (channeling && id == pulseId) EndPulse(false);
    }

    private bool CastArcaneSlam(float damage, EnemyAttackDefinition attack)
    {
        Vector3 origin = SlamOrigin;
        float range = Mathf.Max(0.1f, attack != null ? attack.damageRange : 3.2f);
        int count = Physics.OverlapSphereNonAlloc(origin, range, buffers, layer, QueryTriggerInteraction.Ignore);
        var hit = areaHits;
        hit.Clear();
        for (int i = 0; i < count; i++)
        {
            Health hp = buffers[i] != null ? buffers[i].GetComponentInParent<Health>() : null;
            if (hp == null || hp.IsDead || !hit.Add(hp)) continue;
            if (hp.TryTakeDamage(new DamageInfo(damage, 0f, 1f, DamageType.Yingyang, gameObject,
                (attack.poiseDamage > 0f ? attack.poiseDamage : damage * 0.8f), true)))
                CombatAudio.PlayDelayed(attack.hitSfx, hp.transform.position, attack.hitSfxDelay);
        }
        return true;
    }

    /// <summary>查这一发该用哪种弹道。数组为空（旧场景没这个字段）时退化成直线弹；比动作表短时循环取，所以只配一项也能正常工作。用取模而不是越界返回默认值，是为了让"4 段动作 + 2 项配置"表现为"前两段直线、后两段下坠、再循环"。（参数 segment：动作下标，可能大于等于数组长度。）</summary>
    private OrbMode ResolveMode(int segment)
    {
        if (attackModes == null || attackModes.Length == 0) return OrbMode.Straight;

        int i = segment < 0 ? 0 : segment % attackModes.Length;
        return attackModes[i];
    }

    /// <summary>找出弹的出生点。三级兜底：法杖尖端 → 武器物件 → 自身中心。不配 muzzle 也能跑，但球会从身体中间冒出来，视觉上不对。缺的那一级不算错误，所以不打日志。</summary>
    private Vector3 ResolveMuzzle()
    {
        if (muzzle != null) return muzzle.position;
        if (weapon != null) return weapon.transform.position;
        return transform.position;
    }
}
