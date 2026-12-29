using UnityEngine;

/// <summary>近战连招对"持有者"的全部要求。它把 MeleeComboRunner 和具体角色解耦：玩家实现它去读输入缓冲，近战敌人实现它去读距离判定，而连招推进、判定喂窗口、收刀两段式结算那三百行只写一份。 【为什么是接口不是基类】：玩家的状态基类是 PlayerStateBase，敌人的状态机已经退役、只剩一个攻击执行对象，两边没有共同的基类。接口不受继承关系限制，两个 Controller 都实现得下。</summary>
public interface IMeleeComboHost
{
    /// <summary>播动画用的 Animator。为 null 时 runner 会直接放弃本次攻击 （没有动画就没有 normalizedTime，连招无从推进）。</summary>
    Animator Animator { get; }

    /// <summary>刀身判定组件。为 null 时只播动画，不产生判定也不产生收刀伤害，方便先验证"动作接不接得上"再加伤害。</summary>
    WeaponBlade Blade { get; }

    /// <summary>每段的动画状态名，顺序即出招顺序。</summary>
    string[] ComboClips { get; }

    /// <summary>每段的收刀点（归一化时间），与 ComboClips 一一对应。</summary>
    float[] ComboSheathAt { get; }

    /// <summary>最早能接下一段的归一化时间。比它早的请求进缓冲，到点才生效。</summary>
    float ComboNextAt { get; }

    /// <summary>显示/隐藏武器。玩家是"平时收刀、攻击时拔刀"，敌人如果武器常驻，实现成空方法即可。（参数 visible：true 显示，false 隐藏。）</summary>
    void SetWeaponVisible(bool visible);

    /// <summary>播某一段的动画。淡入时长由实现方决定，玩家和敌人可以不同 —— 这也是为什么不让 runner 直接调 CrossFadeInFixedTime。（参数 clip：Animator 里的状态名，必须一字不差；fadeTime：淡入时长（秒）。）</summary>
    void PlayComboClip(string clip, float fadeTime);

    /// <summary>取走一次"攻击请求"，返回 true 表示确实有一次待处理的请求。玩家实现为读 PlayerMove 的攻击缓冲；近战敌人可以在"进了攻击距离"时返回 true。必须实现成"取走"而不是"查询"：只查询的话，一次请求会在连续多帧里被反复读到，一进第一段就立刻跳第二段 —— 这个 bug 排查起来极费时间，因为代码看起来完全正常。</summary>
    bool TakeAttackRequest();

    // [自动转向] 加在接口而不是写在 runner 里：runner 不认识场景，也不认识"敌人"这个概念。
    // 玩家的实现是"找最近的活敌人并瞬间对准"，将来近战敌人的实现可能是"对准当前仇恨目标"。
    /// <summary>这一段攻击结束时有没有"收刀追击"伤害。
    /// <para>以前 runner 里写死"只有最后一段有收刀伤害"，现在改成由持有者的数据决定 ——
    /// 因为收刀伤害是招式设计的一部分（有的招式三段都带、有的只有末尾一刀），不该由代码结构决定。</para>
    /// <para>判定时机仍然统一用 <c>WeaponBlade.FinisherAt</c>（这一段播到百分之几结算），
    /// 这里只回答"要不要结算"。</para>
    /// <param name="segment">段下标，从 0 开始，对应 <see cref="ComboClips"/>。</param>
    /// </summary>
    bool HasFinisher(int segment);

    /// <summary>这一段收刀追击打多少伤害。0 表示不打（开关开着、数值是 0 时以数值为准）。
    /// <para>伤害值跟着招式走而不是跟着刀走：同一把刀换个招式，收刀那一刀该多疼应该由招式决定。</para>
    /// <param name="segment">段下标，从 0 开始，对应 <see cref="ComboClips"/>。</param>
    /// </summary>
    float GetFinisherDamage(int segment);

    /// <summary>把身体转向本次攻击想打的目标。runner 在【每段动画开始播放之前】调用一次，所以实现方只需要关心"此时此刻该朝谁"，不用自己判断时机。
    /// <para>为什么由实现方选目标：runner 不认识场景，也不知道"敌人"是什么概念 —— 玩家要找最近的敌人，将来近战敌人的目标可能是玩家或别的什么。</para>
    /// <para>允许什么都不做（没有目标、目标太远、角度太偏时直接 return）：runner 不依赖它成功，转向只是手感优化。</para>
    /// </summary>
    /// <param name="segment">即将播放的段序号（0 = 第一段）。实现方可以借此只在第一段做"瞬移贴身"。</param>
    void FaceComboTarget(int segment);
}
