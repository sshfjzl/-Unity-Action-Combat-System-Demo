using DefenseMode = CombatDefense.DefenseMode;
using UnityEngine;

public partial class EnemyController
{
    private float reactionStart, reactionDuration, reactionProgress;
    private Vector3 reactionOffset;
    public bool IsDefending => reactionDuration > 0f && Time.time < reactionStart + reactionDuration;

    private CombatDefense plannedCaster;
    private uint plannedCastId;
    private DefenseMode plannedDefense;

    private void OnEnable() => PlayerController.CounterableSkillStarted += OnSkillWindup;

    private void OnDisable()
    {
        PlayerController.CounterableSkillStarted -= OnSkillWindup;
        plannedCaster = null;
        EndPulse(true);
    }

    private void OnSkillWindup(Health player)
    {
        if (player == null || player.IsDead || player.transform != Target || !player.Defense.IsCounterable) return;
        if (IsDefending || IsChannelingPulse || !TryGetComponent(out Health self) ||
            self.IsDead || self.Defense.IsStunned || self.Defense.IsCounterable) return;

        var loadout = AttackLoadout;
        if (loadout == null || orbPrefab == null || !CanPerceive(Target)) return;
        EnemyAttackDefinition basic = null;
        for (int i = 0; i < loadout.Count; i++)
        {
            var attack = loadout.Get(i);
            if (attack == null || attack.style != EnemyAttackStyle.Basic ||
                !loadout.IsInCastRange(i, transform.position, Target) ||
                !loadout.IsInDamageRange(i, transform.position, Target) ||
                attack.damage * attack.damageMultiplier <= 0f) continue;
            basic = attack;
            break;
        }
        if (basic == null) return;

        // 每次起手只抽一次。把未抽中防御的结果也保留，避免首段再次抽取。
        plannedCaster = player.Defense;
        plannedCastId = plannedCaster.CastId;
        plannedDefense = RollDefense(true);
        if (plannedDefense != DefenseMode.Parry) return;

        plannedCaster = null;
        ReactToAttack(DefenseMode.Parry, Target);
        // 瞬发单体法术，走正常伤害管线。只有命中前摇才会触发破招。
        Vector3 from = ResolveMuzzle();
        VfxPool.PlayAt(muzzleFlash, from, muzzle != null ? muzzle.rotation : transform.rotation, basic.muzzleFxPose);
        orbPrefab.CastCounterHit(player, gameObject, basic);
        if (logDefense) Debug.Log($"[{name}] 主动反击 {player.name}，弹反成功 {player.Defense.CastInterrupted}", this);
    }

    internal DefenseMode TakeSkillDefense(CombatDefense caster)
    {
        if (caster != plannedCaster || caster.CastId != plannedCastId) return RollDefense(false);
        plannedCaster = null;
        return plannedDefense;
    }

    internal bool ShouldEnterHit() => Random.value < HitChance;
    internal void MarkDefenseSuccess()
    {
        if (Time.time > defenseDecayUntil) defenseBudgetMultiplier = 1f;
        defenseBudgetMultiplier *= defenseDecayMultiplier;
        defenseDecayUntil = Time.time + defenseDecayDuration;
    }
    internal DefenseMode RollDefense(bool parryable)
    {
        return ChooseDefense(defenseChance * defenseBudgetMultiplier, dodgeWeight, perfectDodgeWeight, parryable ? parryWeight : 0f, Random.value);
    }

    // 单次抽样，三段区间合计占总概率，余下的区间正常受击。
    internal static DefenseMode ChooseDefense(float chance, float dodge, float perfect, float parry, float sample)
    {
        dodge = Mathf.Max(0f, dodge);
        perfect = Mathf.Max(0f, perfect);
        parry = Mathf.Max(0f, parry);
        float total = dodge + perfect + parry;
        float budget = Mathf.Clamp01(chance / 100f);
        if (total <= 0f || budget <= 0f || (budget < 1f && sample >= budget)) return DefenseMode.None;
        float pick = sample / budget * total;
        if (pick < dodge) return DefenseMode.Dodge;
        if (pick < dodge + perfect) return DefenseMode.PerfectDodge;
        if (parry > 0f) return DefenseMode.Parry;
        return perfect > 0f ? DefenseMode.PerfectDodge : DefenseMode.Dodge;
    }

    internal float ReactToAttack(DefenseMode mode, Transform attacker)
    {
        if (attackState != null && attackState.IsAttacking) attackState.Exit();
        StopMove();
        Vector3 facing = HorizontalDirection(attacker);
        if (facing.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(facing);
        bool perfect = mode == DefenseMode.PerfectDodge;
        bool parry = mode == DefenseMode.Parry;
        reactionStart = Time.time;
        reactionDuration = parry ? 0.32f : perfect ? 0.35f : 0.45f;
        reactionProgress = 0f;
        float side = Random.value < 0.5f ? -1f : 1f;
        reactionOffset = parry ? Vector3.zero : transform.right * side *
            (perfect ? perfectDodgeDistance : dodgeDistance);
        string clip = parry ? "Parry" : (perfect ? "PerfectDodge" : "Dodge") + (side < 0f ? "L" : "R");
        locoState = null;
        animLock = clip;
        if (animator != null && animator.isActiveAndEnabled)
            animator.CrossFadeInFixedTime(clip, 0.035f, 0, 0f);
        if (logDefense && !parry) Debug.Log($"[{name}] 防御成功 {mode}，来源 {attacker.name}", this);
        return reactionDuration;
    }

    private bool TickDefense()
    {
        if (reactionDuration <= 0f) return false;
        float t = Mathf.Clamp01((Time.time - reactionStart) / reactionDuration);
        float progress = 1f - (1f - t) * (1f - t);
        if (characterController != null && characterController.enabled)
        {
            moveY = characterController.isGrounded ? -2f : moveY - gravity * Time.deltaTime;
            characterController.Move(reactionOffset * (progress - reactionProgress) + Vector3.up * moveY * Time.deltaTime);
        }
        reactionProgress = progress;
        if (t < 1f) return true;
        reactionDuration = 0f;
        ReleaseAnim();
        return false;
    }
}
