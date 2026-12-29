using System.Collections.Generic;
using UnityEngine;

public sealed class PlayerPlungeState : PlayerStateBase
{
    private readonly PlayerController owner;
    private readonly PlayerAttackDefinition attack;
    private readonly HashSet<Health> hit = new HashSet<Health>();
    // Attack_Air_to_Floor_03_Start 长 0.25 秒，起手期间保持高度。
    private const float Windup = 0.25f;
    private float diveAt;
    private bool diving;
    private bool landed;
    private float recoverAt;

    public bool Finished => landed && Time.time >= recoverAt;

    public PlayerPlungeState(PlayerController owner, PlayerAttackDefinition attack)
    {
        this.owner = owner;
        this.attack = attack;
    }

    public override void Enter()
    {
        CombatAudio.PlayDelayed(attack.PlungeSfx, owner.transform.position, attack.PlungeSfxDelay);
        landed = false;
        owner.SetWeaponVisible(true);
        diving = false;
        diveAt = Time.time + Windup;
        Play("AttackFallStart");
    }

    public override void Tick()
    {
        owner.PlayerMove.StopMove();
        if (landed) return;
        if (!owner.PlayerMove.IsGrounded)
        {
            if (!diving && Time.time >= diveAt)
            {
                diving = true;
                Play("AttackFall");
                owner.PlayerMove.ReleasePlunge();
            }
            return;
        }
        landed = true;
        recoverAt = Time.time + attack.plungeRecovery;
        Play("AttackLand");

        Vector3 point = owner.transform.position;
        if (attack.plungeFx != null)
            VfxPool.Play(attack.plungeFx, point + owner.transform.rotation * attack.plungeFxOffset,
                owner.transform.rotation * Quaternion.Euler(attack.plungeFxEuler), attack.plungeFxScale);

        hit.Clear();
        foreach (Collider col in Physics.OverlapSphere(point, attack.plungeRadius,
                     owner.EnemyMask, QueryTriggerInteraction.Ignore))
        {
            Health hp = col.GetComponentInParent<Health>();
            if (hp == null || hp == owner.Health || hp.IsDead || !hit.Add(hp)) continue;
            float damage = attack.plungeDamage;
            float before = hp.CurrentHp;
            bool applied = hp.TryTakeDamage(new DamageInfo(damage, 0f, 1f, DamageType.Physical,
                owner.gameObject, attack.PlungePoiseDamage > 0f ? attack.PlungePoiseDamage : damage * 0.25f, false, attack.enemyRageGainPerHit));
            if (applied)
            {
                CombatAudio.PlayDelayed(attack.PlungeHitSfx, hp.transform.position, attack.PlungeHitSfxDelay);
                if (owner.Energy != null) owner.Energy.Add(attack.PlungeEnergyGain);
            }
            if (attack.logPlungeHits)
            {
                string result = applied ? $"扣血 {before - hp.CurrentHp:F1}，剩余 {hp.CurrentHp:F1}" :
                    "未扣血（防御、无敌或伤害为零）";
                Debug.Log($"[下落攻击] {hp.name} {result}", owner);
            }
        }
        if (attack.logPlungeHits && hit.Count == 0)
            Debug.Log("[下落攻击] 范围内无有效目标", owner);
    }

    private void Play(string clip)
    {
        Animator anim = owner.GetAnimator;
        if (anim != null) anim.CrossFadeInFixedTime(clip, 0.045f, 0, 0f);
    }

    public override void Exit()
    {
        owner.PlayerMove.EndPlunge();
        owner.SetWeaponVisible(false);
        hit.Clear();
    }
}
