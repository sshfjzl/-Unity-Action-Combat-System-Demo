using UnityEngine;

/// <summary>近战连招执行器：段推进、判定喂给刀身、最后一段收刀追击的结算。 【不依赖任何具体角色】：所有外部需求都通过 IMeleeComboHost 取。玩家用它读输入缓冲，近战敌人用它读距离判定，这套连招逻辑只此一份。判定窗口【不在这里配】：全部在 WeaponBlade 上填表，一段动画可以填多行（连砍几刀就是几个窗口）。这里只负责告诉它 "现在在播哪一段、播到百分之几"。生命周期由外部状态类驱动：Begin → 每帧 Tick → End。 runner 自己【不切状态】，退出时机由 IsAttacking 变 false 表达，由持有者决定要不要离开攻击状态。 【两段式收刀】一套连招的结束分两步，由两个属性分别表达： ① IsAttacking 在"过了本段收刀点 ComboSheathAt 之后再过 SheathExitSeconds 秒"变 false —— 从这一刻起不能再接下一段、也不再挡受击，攻击【逻辑上】结束了； ② IsSheathing 在收刀动作真正播完时才变 false —— 这期间角色仍然锁在攻击状态里，不被 WASD 打断，保证收刀动作能演完。 为什么拆成两个：以前只有一个 IsAttacking，为了"砍完就走"的手感让它按收刀点结束，结果按一下 WASD 收刀动画就被切掉；改成"逻辑结束早、动作结束晚"，两种需求才能同时满足。 【收刀伤害不作承诺】最后一段的收刀追击只在"还在攻击流程里、并且动画真的播到 FinisherAt"那一帧结算。一旦被受击打断、或收刀阶段结束就离开，这一下直接作废，不会在 End 里补刀 —— 宁可少打一下，也不要在玩家已经走开/倒地之后凭空掉血。 <para>[连招] 搜索这个标记可以定位本文件里与收刀时序相关的段落：IsAttacking / IsSheathing 两个属性、TickSheath、TickSheathing、GetSheathPoint。 配套在 PlayerAttackState（转发属性）和 PlayerController.DecideState（用它们锁人）。</para></summary>
public class MeleeComboRunner
{
    #region 常量

    /// <summary>输入缓冲的时长（秒）。"提前按下的请求最多保留多久"，超时就丢掉。</summary>
    private const float BufferSeconds = 0.1f;

    /// <summary>过了本段收刀点之后再等多久就结束攻击（秒）。留这一小段是为了让"收刀瞬间再点一下"能接上下一段，而不是刚过收刀点就把状态关掉、把这次输入吃掉。</summary>
    private const float SheathExitSeconds = 0.1f;

    /// <summary>收刀阶段的兜底上限（秒）。正常一段收刀动作不到 1 秒，超过这个数说明动画卡住了，强制把 IsSheathing 关掉，避免玩家被永久锁住。</summary>
    private const float SheathingMaxSeconds = 3f;

    /// <summary>起手与切段时动画淡入的时长（秒）。太短会硬切，太长有延迟感。</summary>
    private const float FadeTime = 0.08f;

    #endregion

    #region 依赖与连招表

    /// <summary>持有者。所有外部需求都经它取，runner 自身不认任何具体角色。</summary>
    private readonly IMeleeComboHost host;

    /// <summary>每段的动画状态名，顺序即出招顺序。</summary>
    private string[] Clips => host.ComboClips;

    /// <summary>每段的收刀点，与 Clips 一一对应。超过这个归一化时间就不能再接下一段，也是"开始收刀"的锚点。</summary>
    private float[] SheathAt => host.ComboSheathAt;

    /// <summary>最早能接下一段的归一化时间。</summary>
    private float NextAt => host.ComboNextAt;

    /// <summary>连招表是否可用。空表时直接放弃攻击，避免 Clips[0] 越界 —— 这种情况只在场景里的数组被清空时出现，兜底比崩溃划算。</summary>
    private bool HasTable => Clips != null && Clips.Length > 0;

    #endregion

    #region 运行时状态

    /// <summary>当前在第几段，0 = 第一段，1 = 第二段，以此类推。同时也是 Clips / SheathAt 的下标。</summary>
    private int combo;

    /// <summary>请求缓冲剩余时间。> 0 表示缓冲里还有一次没被消费的请求，到了连招窗口就会用来接下一段。</summary>
    private float bufferTimer;

    /// <summary>过了本段收刀点之后累计的时间（秒）。到了 SheathExitSeconds 就把 IsAttacking 关掉。任何一次接段、重开、Begin 都会清零，保证它是"这一段收刀之后"的计时，而不是跨段累计。</summary>
    private float sheathTimer;

    /// <summary>最后一段的收刀伤害是否已经结算过。防止同一段打第二下，也防止重开一套时残留 true 导致下一套的追击静默失效。</summary>
    private bool finisherDone;

    /// <summary>本段的刀身判定是否已经收过口。只用于"动画已经离开这一段"的分支，避免每帧重复 EndSwing。</summary>
    private bool bladeClosed;

    /// <summary>收刀阶段已经播了多久。 只用于兜底：万一动画因为某些原因永远到不了 1.0（被别的逻辑切走又切回来、clip 长度异常），不能让玩家永久锁在攻击状态里。超过 SheathingMaxSeconds 就强制放人。</summary>
    private float sheathPhaseTimer;

    #endregion

    #region 只读属性

    /// <summary>是否仍处于攻击流程中（从起手到本段收刀点之后 SheathExitSeconds 秒为止）。 PlayerController.DecideState 之类的调用方靠它把角色锁在攻击状态里。注意它【早于动画结束】就会变 false：收刀动作的后半段不再算"攻击"。要和 IsSheathing 一起看：IsAttacking 管"还能不能出手/能不能被打断"，IsSheathing 管"人还锁不锁在攻击动作里"。</summary>
    // [连招] 攻击逻辑是否还在进行：收刀点 + SheathExitSeconds 之后变 false。
    public bool IsAttacking { get; private set; }

    /// <summary>是否正在播收刀动作（收刀点之后、动画还没结束）。 这个阶段 IsAttacking 已经是 false（可以受击、可以接下一段），但角色【不允许被移动打断】—— 收刀动作必须演完，否则按一下 WASD 人就直接滑走了，那一刀看起来像没甩完。 由 DecideState 用来把角色继续锁在攻击状态里，等动画播完这里自动变 false。</summary>
    // [连招] 收刀动作是否还在播：IsAttacking 已 false 但动画没演完，这期间锁住移动。
    public bool IsSheathing { get; private set; }

    // 收刀可接技能，保留最后一刀尚未结算的追击。
    public bool CanChainSkill => !IsAttacking && (!IsSheathing || finisherDone ||
        !host.HasFinisher(combo) || host.GetFinisherDamage(combo) <= 0f || host.Blade == null);

    /// <summary>当前在第几段（0 起）。调试和动画事件里可能要用。</summary>
    public int ComboIndex => combo;

    /// <summary>当前正在播的段名。表为空时返回 null。</summary>
    public string CurrentClip => HasTable ? Clips[combo] : null;

    #endregion

    /// <summary>绑定持有者。此时不取任何组件，全部在使用时经 host 现取 —— 这样 Inspector 里的改动在运行时也能立刻生效。（参数 host：提供动画、武器与连招表的持有者。）</summary>
    public MeleeComboRunner(IMeleeComboHost host)
    {
        this.host = host;
    }

    #region Begin：拔刀、清账、播第一段

    /// <summary>开始一套连招：显示武器、把上一套的记账全部清零、消费掉这次请求、播第一段。这里的清零是必须的 —— 状态机保证"退出会调 End"，但 End 里也可能因为被打断而跳过某些字段，重复清一遍比漏清安全。</summary>
    public void Begin()
    {
        host.SetWeaponVisible(true);

        if (host.Animator == null || !HasTable) return;

        IsAttacking = true;
        bufferTimer = 0f;
        sheathTimer = 0f;
        combo = 0;
        finisherDone = false;
        bladeClosed = false;
        IsSheathing = false;

        host.TakeAttackRequest();

        PlaySegment();
    }

    #endregion

    #region PlaySegment：转向 + 播第 combo 段

    // [自动转向] 三处播动画的地方（Begin / 接段 / RestartCombo）统一走这里，
    // 保证"转完再播"这个顺序只有一份实现 —— 少一处就有一段会空挥。
    /// <summary>播放当前这一段：先让持有者把身体转向目标，再切动画。
    /// <para><b>为什么转向要放在播动画之前：</b>每一段的判定窗口都从动画的 8%~10% 开始，
    /// 而挥砍是一次性的前方扇形判定；如果身体还朝着上一次的方向，这一刀会打空。
    /// 先转再播，判定窗口开始时朝向已经对了。</para>
    /// <para><b>为什么由持有者决定朝谁：</b>runner 不认识场景，也不知道"敌人"是什么概念
    /// （玩家的目标是最近的敌人，将来近战敌人的目标可能是玩家）。所以这里只发一个信号，
    /// 选目标、算角度、改 transform 全部交给 <see cref="IMeleeComboHost.FaceComboTarget"/> 的实现。</para>
    /// </summary>
    private void PlaySegment()
    {
        host.FaceComboTarget(combo);
        host.PlayComboClip(Clips[combo], FadeTime);
    }

    #endregion

    #region End：清账、收武器（不再补结算收刀伤害）

    /// <summary>结束一套连招：清空记账、让刀身判定收尾、收起武器。 【这里故意不再补结算收刀伤害】。旧版本会在"已经过了承诺点"的情况下补一刀，理由是收刀甩出去了就该掉血；但那会造成角色已经走开、已经倒地、或者动画早就淡出之后还凭空掉一次血。现在的规则是：收刀伤害只在 Tick 里、动画真的播到 FinisherAt 的那一帧结算，错过就是错过。</summary>
    public void End()
    {
        IsAttacking = false;
        IsSheathing = false;      // 必须一起清：受击打断收刀时走进这里，留着 true 会让 DecideState 永远返回 Attack
        sheathPhaseTimer = 0f;
        combo = 0;
        sheathTimer = 0f;
        finisherDone = false;
        bladeClosed = false;

        host.Blade?.EndSwing();
        host.SetWeaponVisible(false);
    }

    #endregion

    #region Tick：缓冲请求 → 喂判定 → 接段 / 收刀结束

    /// <summary>攻击期间的每帧主循环，按固定顺序做四件事： ① 从持有者那里取走本帧的攻击请求； ② 如果已经收刀结束，但这一刻还有请求，就直接重开一套（见下方注释，不能等状态机重进）； ③ 确认当前动画确实是"这一段"，把进度喂给刀身判定； ④ 判断接下一段，或者走到收刀点后开始计时、到点结束攻击。</summary>
    public void Tick()
    {
        if (host.TakeAttackRequest())
        {
            bufferTimer = BufferSeconds;
        }
        else if (bufferTimer > 0f)
        {
            bufferTimer -= Time.deltaTime;
        }

        Animator anim = host.Animator;
        if (anim == null || !HasTable) return;

        // 已经收刀结束（IsAttacking 已被 TickSheath 关掉），但这一帧还有请求：
        // 不能交给状态机去"退出再进来" —— DecideState 看到还有缓冲会继续返回 Attack，
        // 状态不会重进，Begin 也就不会被调用，结果就是人站着不动、请求还挂着。
        // 所以这里就地重开一套，和状态机是否重进无关。
        if (!IsAttacking)
        {
            if (bufferTimer > 0f) RestartCombo();
            else TickSheathing(anim);
            return;
        }

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);

        // 淡入时读取目标动作，短判定窗口也能从第一帧开始推进。
        if (anim.IsInTransition(0))
        {
            var next = anim.GetNextAnimatorStateInfo(0);
            if (next.IsName(Clips[combo])) st = next;
        }

        // 动画已经不在"这一段"上了 —— 说明它被切走了。最典型的是 Attack3 播完自动转进 Attack3_end 这类尾巴状态。
        // 旧写法在这里直接 return：收刀计时永远不推进，IsAttacking 就永久卡在 true，
        // 表现正是"收刀动画在播，但按 WASD 拉不回来、人还锁在攻击状态里"。
        // 现在按"这一段的攻击动作已经演完"处理：停止喂判定，按 t = 1 走收刀计时，到点把状态放出来。
        if (!st.IsName(Clips[combo]))
        {
            if (anim.IsInTransition(0)) return;   // 还在从上一个状态淡入本段，等它到位再说

            if (!bladeClosed)
            {
                host.Blade?.EndSwing();
                bladeClosed = true;
            }

            TickSheath(1f);
            return;
        }

        bladeClosed = false;

        float t = st.normalizedTime;   // 当前段的进度 0~1

        host.Blade?.Tick(Clips[combo], t);

        TickFinisher(t);

        if (combo < Clips.Length - 1          // 已经是最后一段就不接了
        && t >= NextAt
        && t <= SheathAt[combo]               // 用当前段的收刀点当窗口终点
        && bufferTimer > 0f)
        {
            combo++;
            finisherDone = false;
            bufferTimer = 0f;                 // 请求已消费
            sheathTimer = 0f;                 // 换段了，收刀计时重新开始
            bladeClosed = false;
            host.Blade?.EndSwing();
            PlaySegment();
            return;                           // 本帧到此为止，别用新 combo 继续判断
        }

        TickSheath(t);
    }

    #endregion

    #region TickSheath：收刀点之后的收尾计时

    /// <summary>过了本段的收刀点就开始计时，满 SheathExitSeconds 就把 IsAttacking 关掉、转进收刀阶段（IsSheathing = true）。 为什么用"收刀点"而不是"动画播完"当 IsAttacking 的终点：收刀点（ComboSheathAt）的语义就是"这一段的有效动作结束了"，从这里开始不应该再接下一段、也不应该再挡受击 —— 所以攻击逻辑在这一刻结束。 但动作还没播完，所以不能同一时刻把人放走：那正是"按一下 WASD 收刀动画就没了"的原因。因此这里只关 IsAttacking，锁交给 IsSheathing，等动画播完再放人。 具体锚点由 GetSheathPoint 决定。（参数 t：当前段的归一化时间 0~1。）</summary>
    // [连招] 收刀点之后的 0.1 秒缓冲：让"收刀瞬间再点一下"仍能接上，然后把 IsAttacking 关掉。
    private void TickSheath(float t)
    {
        float sheathPoint = GetSheathPoint();

        if (t < sheathPoint)
        {
            sheathTimer = 0f;                 // 还没到收刀点，计时作废
            return;
        }

        sheathTimer += Time.deltaTime;

        if (sheathTimer < SheathExitSeconds) return;

        // 收刀点已过：攻击逻辑结束（可以受击、可以接招），但动作还在收 —— 进收刀阶段，等动画播完。
        IsAttacking = false;
        IsSheathing = true;
        sheathPhaseTimer = 0f;                // 收刀阶段自己的计时，从头开始
    }

    #endregion

    #region TickSheathing：收刀阶段的收尾（只等动画播完，不接受任何打断）

    /// <summary>收刀阶段的每帧逻辑：等这一段动画真正播完，就把 IsSheathing 关掉，把角色放出来。 为什么单独一段：收刀点之后 IsAttacking 已经是 false，攻击逻辑不再推进（不接段、不算收刀伤害的承诺），但动作还在播。如果这时候也把状态放出来，按一下 WASD 就会立刻切到 Move，收刀动作只播了个头 —— 视觉上是"刚把刀抬起来人就滑走了"。 这里【不处理移动输入、不处理接招】：接招在 Tick 里已经先判过了（重开一套），移动由 DecideState 看 IsSheathing 决定锁不锁。 （参数 anim：持有者的 Animator。）</summary>
    // [连招] 收刀动作阶段：只等动画播完（带 3 秒兜底），不接受移动打断。
    private void TickSheathing(Animator anim)
    {
        if (!IsSheathing || !HasTable) return;

        sheathPhaseTimer += Time.deltaTime;

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);

        if (st.IsName(Clips[combo]))
        {
            // 收刀段自己的动画还在播：把它播到最后。顺带补一次收刀伤害判定 ——
            // 如果表里给最后一段配了比收刀伤害更早的收刀点，这一下还得在这里补上。
            TickFinisher(st.normalizedTime);

            if (st.normalizedTime < 1f && sheathPhaseTimer < SheathingMaxSeconds) return;
        }
        else if (anim.IsInTransition(0))
        {
            return;   // 正在从收刀动画淡出，等它切完再判断
        }

        // 播完了（或者动画已经被别的东西切走）：收刀阶段结束，放人。
        IsSheathing = false;
        host.Blade?.EndSwing();
    }

    #endregion

    #region GetSheathPoint：这一段的"收刀点"到底是几成

    /// <summary>算出当前这一段从几成开始算"已经在收刀"。三条规则，从具体到兜底： ① 中间段：表里填多少就用多少（那是"不能再接下一段"的时间点，也是收刀点）。 ② 最后一段但表里填了小于 1 的收刀点：听表的。 ③ 最后一段、表里填的是惯例值 1.1（等于"没有提前收刀点"）：改用【收刀伤害落地那一刻】（max(FinisherAt, 该段判定窗口结束)）。 为什么 ③ 不直接按"动画播完"算：收刀伤害落地之后，这一段真正该做的事就全做完了 —— 从这一刻起就该允许受击打断、允许接下一套，剩下的收刀动作只是摆样子（仍然锁着移动，见 IsSheathing）。 注意：这里只决定 IsAttacking 什么时候关，不影响收刀动画本身播多久。</summary>
    // [连招] 这一段从几成开始算"已经在收刀"（决定 IsAttacking 何时结束，不影响动画播多久）。
    private float GetSheathPoint()
    {
        float configured = Mathf.Clamp01(SheathAt[combo]);

        if (combo != Clips.Length - 1) return configured;   // ① 中间段
        if (configured < 1f) return configured;             // ② 最后一段但显式配了收刀点

        WeaponBlade blade = host.Blade;                     // ③ 最后一段按"收刀伤害落地"算
        if (blade == null) return 1f;

        return Mathf.Clamp01(Mathf.Max(blade.FinisherAt, blade.GetWindowEnd(Clips[combo])));
    }

    #endregion

    #region RestartCombo：收刀之后又有请求，就地重开一套

    /// <summary>没有离开攻击状态、但已经收刀结束的情况下，又收到了一次攻击请求：把记账重置回第一段直接再砍一套。 之所以不调用 Begin：Begin 会再消费一次请求（这一帧已经消费过了），也会重复显示武器，语义不对。这里只做"重置 + 播第一段"。</summary>
    private void RestartCombo()
    {
        bufferTimer = 0f;
        sheathTimer = 0f;
        combo = 0;
        finisherDone = false;
        bladeClosed = false;
        IsSheathing = false;
        sheathPhaseTimer = 0f;

        host.Blade?.EndSwing();
        PlaySegment();

        IsAttacking = true;
    }

    #endregion

    #region TickFinisher：最后一段收刀伤害

    /// <summary>结算最后一段的收刀追击：动画播到 FinisherAt 那一帧，对这一段已经命中的目标补一次伤害。 为什么落地看 t 不看时间：动画速度、CrossFade 都会影响真实秒数，只有"播到第几成"才是和收刀动作锁死的锚点。 为什么不再做"承诺点"：旧版本会在有效判定扫完之后记一个承诺时间，之后即使被打断也在 End 里补刀；那样会出现"人已经走了、已经倒地了还在掉血"。现在只有一条规则 —— 还在攻击流程里、并且播到了那一帧，才掉血。（参数 t：当前段的归一化时间 0~1，来自 AnimatorStateInfo.normalizedTime。）</summary>
    private void TickFinisher(float t)
    {
        WeaponBlade blade = host.Blade;
        if (blade == null || finisherDone) return;       // 没有刀或已经结算过
        if (!host.HasFinisher(combo)) return;             // 这一段有没有收刀伤害，由数据决定（不再写死"只有最后一段"）

        float damage = host.GetFinisherDamage(combo);     // 伤害值也由数据决定，0 表示这一段不结算
        if (damage <= 0f) return;

        float windowEnd = blade.GetWindowEnd(Clips[combo]);
        float landT = Mathf.Max(blade.FinisherAt, windowEnd);

        if (t >= landT)
        {
            finisherDone = true;
            blade.ApplyFinisher(Clips[combo], damage);    // 真正结算这一下
        }
    }

    #endregion
}
