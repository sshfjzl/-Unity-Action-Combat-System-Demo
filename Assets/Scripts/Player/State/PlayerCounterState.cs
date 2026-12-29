using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>翻滚追击。动画由状态机驱动，已释放的符文独立于动画结算。</summary>
public sealed class PlayerCounterState : PlayerStateBase
{
    private readonly PlayerController owner;
    private AnimatorCullingMode previousCulling;
    private Vector3 center;
    private bool active;

    public PlayerCounterState(PlayerController owner) => this.owner = owner;

    public void AimAt(Vector3 feet) => center = feet;

    public override void Enter()
    {
        if (owner.NormalAttackDefinition != null)
            CombatAudio.PlayDelayed(owner.NormalAttackDefinition.CounterSfx, owner.transform.position,
                owner.NormalAttackDefinition.CounterSfxDelay);
        active = true;
        owner.PlayerMove.ConsumeAttack();
        owner.PlayerMove.StopMove();
        Animator anim = owner.GetAnimator;
        previousCulling = anim.cullingMode;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        anim.CrossFadeInFixedTime("Dash_Attack", 0.06f, 0, 0f);
        FxPose pose = owner.CounterRunePose;
        if (pose != null)
            VfxPool.Play(owner.CounterRune, pose.Position(center, owner.transform.rotation),
                Quaternion.Euler(pose.euler), pose.scale, owner.CounterRuneSpeed);
        owner.StartCoroutine(Detonate(center, owner.CounterDelay, owner.CounterRadius, owner.CounterDamage));
    }

    // 按值传递世界坐标。延迟结束后才查询当前站在范围内的敌人。
    private IEnumerator Detonate(Vector3 position, float delay, float radius, float damage)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);
        var hit = new HashSet<Health>();
        foreach (Collider col in Physics.OverlapSphere(position, radius, owner.EnemyMask, QueryTriggerInteraction.Ignore))
        {
            Health hp = col.GetComponentInParent<Health>();
            if (hp == null || hp == owner.Health || hp.IsDead || !hit.Add(hp)) continue;
            if (!hp.TryTakeDamage(new DamageInfo(damage, 0f, 1f, DamageType.Yingyang, owner.gameObject,
                owner.CounterPoiseDamage > 0f ? owner.CounterPoiseDamage : damage * 0.25f, false, owner.CounterEnemyRageGain)))
                continue;
            if (owner.NormalAttackDefinition != null)
                CombatAudio.PlayDelayed(owner.NormalAttackDefinition.CounterHitSfx, hp.transform.position,
                    owner.NormalAttackDefinition.CounterHitSfxDelay);
        }
    }

    public override void Tick() { }

    public override void Exit()
    {
        if (!active) return;
        active = false;
        if (owner.GetAnimator != null) owner.GetAnimator.cullingMode = previousCulling;
    }
}
