using UnityEngine;

public partial class PlayerController
{
    #region 技能输入

    private void DispatchSkill(State current)
    {
        // 不允许重复提交给仍未退出的同一状态。
        switch (combatInput.Take(Time.time))
        {
            case KeyCode.Q:
                if (current != State.Ultimate && ultimateSlot != null) ultimateState.RequestCast(ultimateSlot);
                break;
            case KeyCode.R:
                if (current != State.DashSkill && dashSkillSlot != null) dashSkillState.RequestCast(dashSkillSlot);
                break;
            case KeyCode.E:
                if (current != State.Skill && skillSlot != null) skillState.RequestCast(skillSlot);
                break;
        }
        if (IsCastingSkill())
        {
            combatInput.Clear();
            playerMove.ConsumeAttack();
        }
    }

    /// <summary>包括已受理但尚未进入状态的 E、R、Q。</summary>
    private bool IsCastingSkill()
    {
        bool castingSkill = skillState != null && (skillState.HasPending || skillState.IsPlaying);
        bool castingDash = dashSkillState != null && (dashSkillState.HasPending || dashSkillState.IsPlaying);
        bool castingUltimate = ultimateState != null && (ultimateState.HasPending || ultimateState.IsPlaying);
        return castingSkill || castingDash || castingUltimate;
    }

    #endregion

    #region DecideState：判断"现在该是哪个状态"

    /// <summary>只回答一个问题 —— 现在环境是什么，该是哪个状态。所有判断集中在这一个方法里，从上往下命中即返回。不要把它拆回状态类里，否则每加一个状态就要在所有状态里复制一遍判断。</summary>
    public State DecideState()
    {
        if (health.IsDead) return State.Dead;
        bool castInterrupted = health.Defense.CastInterrupted;
        bool playerCastWasInterrupted = castInterrupted &&
            ((skillState != null && skillState.WasInterrupted) ||
             (dashSkillState != null && dashSkillState.WasInterrupted));
        if (castInterrupted && TryDodgeFromHit(true))
        {
            if (skillState.WasInterrupted) skillState.InterruptByHit();
            if (dashSkillState.WasInterrupted) dashSkillState.InterruptByHit();
            return hitDodgeState;
        }
        if (castInterrupted)
        {
            if (skillState.WasInterrupted) skillState.InterruptByHit();
            if (dashSkillState.WasInterrupted) dashSkillState.InterruptByHit();
            if (playerCastWasInterrupted) return State.Hit;
        }

        // 受击动画或僵直期间，闪避优先级高于 Hit。这样可以用闪避主动取消受击，
        // 也不会因为技能前摇被打断后残留的 Hit 状态而锁住输入。
        if (TryDodgeFromHit()) return hitDodgeState;
        if (hitState != null && hitState.IsActive) return State.Hit;
        if (health.Defense.IsStunned && !health.Defense.CastReleased) return State.Hit;

        // 出手后一直执行到技能收尾，追击不能抢占技能。
        if (ultimateState.HasPending || ultimateState.IsPlaying) return State.Ultimate;
        if (skillState.HasPending || skillState.IsPlaying) return State.Skill;
        if (dashSkillState.HasPending || dashSkillState.IsPlaying) return State.DashSkill;

        if (playerStateMachine.Current == State.Plunge && !PlungeState.Finished) return State.Plunge;
        if (playerMove.IsGrounded && TryStartCounterAttack()) return State.DashAttack;

        // 地面判定读 PlayerMove.IsGrounded（含下坡贴地补判），不直接读 CharacterController.isGrounded：
        // 后者在斜坡/台阶边缘会闪 false，跑下坡会被判成坠落去播 Fall。
        if (!playerMove.IsGrounded)
        {
            if (playerMove.AttackPressed && !playerMove.IsDodging)
            {
                playerMove.ConsumeAttack();
                if (normalAttack != null && playerMove.TryBeginPlunge(normalAttack.plungeSpeed))
                    return State.Plunge;
            }
            return playerMove.IsJumping && playerMove.MoveY > 0f ? State.Jump : State.Fall;
        }

        if (playerMove.IsDodging) return State.Dodge;
        bool bufferedDodge = combatInput.TakeDodge(Time.time, out bool bufferedShift);
        if (playerMove.DodgePressed || bufferedDodge)
        {
            combatInput.Clear();
            counterUntil = 0f;
            bool useShift = playerMove.DodgePressed ? playerMove.ShiftPressed : bufferedShift;
            bool perfect = useShift && IsPerfectDodgeThreat(out counterTarget);
            if (perfect && playerMove.CanDodge(true))
                return State.Roll;
            if (playerMove.CanDodge()) return State.Dodge;
        }

        // 跳跃可以在普攻任意阶段主动打断普攻。
        if (playerMove.IsJumping) return State.Jump;

        // [连招] 挥砍中（IsAttacking）和收刀中（IsSheathing）都不许被移动打断 —— 动作要演完。
        // 但挥砍中【打不断】（受击也要等这一刀甩完），收刀中【打得断】（那一刀已过收刀点，
        // 收刀伤害会被 End() 作废，这正是"挨打就吞掉这一下"的效果）。
        bool swinging = attackState.IsAttacking;
        bool sheathing = attackState.IsSheathing;

        // [受击] 只有【不在挥砍】时才允许进受击：攻击的前半段打不断（这是需求，不是漏判）。
        // 收刀段 swinging 已经是 false，所以收刀时挨打会立刻进 Hit，那一刀的收刀伤害随之作废。
        //
        if (!swinging && health.HitsTun) return State.Hit;

        if (swinging || sheathing) return State.Attack;

        if (playerMove.AttackBuffered) return State.Attack;

        if (playerMove.HasMoveInput)
        {
            return State.Move;
        }

        if (playerMove.IsLanding) return State.Land;

        return State.Idle;
    }

    private State hitDodgeState;

    private bool TryDodgeFromHit(bool force = false)
    {
        if (!force && !health.Defense.IsStunned && !health.HitsTun &&
            playerStateMachine.Current != State.Hit) return false;

        bool bufferedDodge = combatInput.TakeDodge(Time.time, out bool bufferedShift);
        if (!playerMove.DodgePressed && !bufferedDodge) return false;

        combatInput.Clear();
        counterUntil = 0f;
        bool useShift = playerMove.DodgePressed ? playerMove.ShiftPressed : bufferedShift;
        bool perfect = useShift && IsPerfectDodgeThreat(out counterTarget);

        if (perfect && playerMove.CanDodge(true))
        {
            health.Defense.ClearHitStun();
            health.StopHitsTun();
            hitDodgeState = State.Roll;
            return true;
        }
        if (playerMove.CanDodge())
        {
            health.Defense.ClearHitStun();
            health.StopHitsTun();
            hitDodgeState = State.Dodge;
            return true;
        }

        return false;
    }

    private bool IsPerfectDodgeThreat(out Health source)
    {
        source = null;
        if (perfectDodgeWindow <= 0f) return false;

        // 法球即将命中时沿用原有预测。没有法球时，敌人正处于可弹反前摇，
        // 也视为当前存在可判断的攻击威胁，允许 Shift 进入完美闪避。
        if (SpellOrb.TryPredictHit(health, perfectDodgeWindow, out source)) return true;

        // 技能前摇阶段不一定会生成 SpellOrb。敌人会在 BeginCastWindup 中把自己的
        // CombatDefense 标记为 IsCounterable，因此直接检查正在锁定本玩家的敌人。
        // 这个查询只在按下闪避的瞬间执行，不放在 Update 热路径中。
        EnemyController[] enemies = FindObjectsByType<EnemyController>(FindObjectsInactive.Exclude);
        for (int i = 0; i < enemies.Length; i++)
        {
            EnemyController enemy = enemies[i];
            if (enemy == null || !enemy.isActiveAndEnabled) continue;
            Transform target = enemy.Target;
            if (target == null || (target != transform && !target.IsChildOf(transform) && !transform.IsChildOf(target))) continue;

            Health enemyHealth = enemy.GetComponent<Health>();
            if (enemyHealth != null && enemyHealth.Defense != null && enemyHealth.Defense.IsCounterable)
            {
                source = enemyHealth;
                return true;
            }
        }

        return false;
    }


    #endregion
}
