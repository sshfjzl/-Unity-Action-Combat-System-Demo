using UnityEngine;

/// <summary>玩家的攻击状态 —— 现在只是一层薄壳。连招推进、判定喂窗口、收刀两段式结算全部搬到了 MeleeComboRunner，这里只负责一件事：把玩家的输入接进连招。近战敌人要做同样的事，只需要一个结构完全一样的 EnemyMeleeAttackState，把"取攻击请求"那一步换成距离判定，runner 一行都不用改。</summary>
public class PlayerAttackState : PlayerStateBase
{
    /// <summary>连招执行器。连招逻辑的唯一实现，玩家和敌人共用同一份代码。</summary>
    private readonly MeleeComboRunner runner;

    /// <summary>是否仍处于攻击流程中（从起手到完全退出）。 PlayerController.DecideState 靠它把玩家锁在攻击状态里，直到 runner 判定"彻底打完"才变 false。</summary>
    // [连招] 攻击逻辑是否还在进行（收刀点之后 0.1 秒变 false，此时已可受击、可接下一段）。
    public bool IsAttacking => runner.IsAttacking;

    /// <summary>是否正在播收刀动作（收刀点之后、动画还没播完）。 IsAttacking 此时已经是 false（能受击、能接下一段），但人还锁在攻击动作里 —— 收刀必须演完，不能被移动打断。 PlayerController.DecideState 靠它决定"这一帧要不要放人走"。</summary>
    // [连招] 收刀动作是否还在播（IsAttacking 已 false，但仍锁住移动，等动画演完）。
    public bool IsSheathing => runner.IsSheathing;
    public bool CanChainSkill => runner.CanChainSkill;

    /// <summary>构造攻击状态。 runner 需要的动画、刀身、连招表全部通过 PlayerController 实现 IMeleeComboHost 提供，这个类自己不持有任何组件引用 —— 这是它能被换成"敌人的攻击状态"而不改 runner 的原因。（参数 controller：玩家总控，同时充当连招的持有者。）</summary>
    public PlayerAttackState(PlayerController controller)
    {
        runner = new MeleeComboRunner(controller);
    }

    /// <summary>进入攻击：runner 负责拔刀、清账、消费掉发起攻击的那次点击、播第一段。</summary>
    public override void Enter()
    {
        runner.Begin();
    }

    /// <summary>离开攻击：runner 负责兑现收刀伤害、收掉刀身判定、收起武器。</summary>
    public override void Exit()
    {
        runner.End();
    }

    /// <summary>每帧交给 runner 推进连招。</summary>
    public override void Tick()
    {
        runner.Tick();
    }
}