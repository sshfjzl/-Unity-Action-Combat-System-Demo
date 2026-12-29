using System.Collections.Generic;
using UnityEngine;

/// <summary>CastWindup 控制受击打断窗口，DamageDelay 独立控制伤害开始时间。
/// <para>冷却用"下次可用时刻"记，不用每帧减 dt —— 和 Health 的 hitsTunUntil 同一个理由：
/// 减法会随帧率漂移，暂停、卡帧之后还要补算。</para>
/// </summary>
public class PlayerSkillState : PlayerStateBase
{
    /// <summary>切技能动画的淡入时长，与连招保持一致。</summary>
    private const float FadeTime = 0.08f;

    /// <summary>防呆：动画名写错或动画卡住时，也要能在几秒后自己退出，不能把玩家永久锁在技能状态里。</summary>
    private const float SafetyTimeout = 6f;

    /// <summary>起手宽限：CrossFade 要到下一帧才开始求值，同帧 IsName、IsInTransition 都是 false。
    /// 这段时间内"没切过去"不算失败，否则刚起手就自我收尾。</summary>
    private const float EnterGrace = 0.5f;

    private readonly PlayerController controller;

    /// <summary>技能 → 下次可用时刻。</summary>
    private readonly Dictionary<SkillDefinition, float> readyAt = new Dictionary<SkillDefinition, float>();

    /// <summary>本次正在演的技能。</summary>
    private SkillDefinition skill;

    /// <summary>已受理、但还没轮到 Enter 的技能（状态机下一帧才会切进来）。</summary>
    private SkillDefinition pending;

    /// <summary>技能是否正在演（Enter 后为真，Exit 后为假）。</summary>
    private bool playing;

    /// <summary>起手时间，用于伤害延迟、动画和超时判断。</summary>
    private float startTime;

    /// <summary>最后一道特效"播完"的时刻（<see cref="Time.time"/> 计）。
    /// <para>动作只有 1.58 秒，冲击波却要飞两三秒：动作演完不等于技能演完，
    /// 这时按时间直接收尾，特效会被硬切在半空中。所以要记住特效的终点。</para></summary>
    private float fxEndAt;

    /// <summary>是否正处于"定格"状态（<see cref="Animator.speed"/> 被临时设成 0）。</summary>
    private bool holding;

    /// <summary>前摇结束音效是否已经播放。</summary>
    private bool releaseSfxPlayed;
    private CombatAudioPlayback windupAudio;
    private CombatAudioPlayback releaseAudio;

    /// <summary>定格结束的时刻。</summary>
    private float holdUntil;

    /// <summary>是否已经定格过。只定格一次，不需要"次数"这个概念。</summary>
    private bool heldOnce;

    /// <summary>当前技能动画的长度（秒）。进入后抓一次，用来判循环型动画什么时候算演完。</summary>
    private float clipLength;

    // 判定用的复用容器，避免每次结算都分配新数组。
    private readonly Collider[] buffer = new Collider[16];
    /// <summary>每个目标"下一次可再被打中"的时刻（<see cref="Time.time"/>）。
    /// <para>技能持续期间共享，跨窗口、跨定格都有效 —— 多次伤害的依据就在这里，不是每窗口一个集合。</para></summary>
    private readonly Dictionary<Health, float> hitCooldown = new Dictionary<Health, float>();

    /// <summary>本次技能已经开出来的每一道特效。被打断时要逐个停掉 —— 否则人已经回到 Idle 了，
    /// 冲击波还在原地继续炸，看起来就像"技能没被真的打断"。正常演完不用管：那时 fxEndAt 已经到了，
    /// 特效自己会放完回收。</summary>
    private readonly List<VfxPlayback> spawnedFx = new List<VfxPlayback>(2);

    public PlayerSkillState(PlayerController controller)
    {
        this.controller = controller;
    }

    /// <summary>是否正在演技能。PlayerController.DecideState 靠它把玩家锁在 Skill 状态里。</summary>
    public bool IsPlaying => playing;

    /// <summary>是否有一个已受理、等待 Enter 的技能。</summary>
    public bool HasPending => pending != null;

    /// <summary>本次正在演的技能，没有则为 null。</summary>
    public SkillDefinition Current => skill;

    /// <summary>这个技能现在能不能放（冷却好了、且不正在演别的）。</summary>
    public bool IsReady(SkillDefinition s)
    {
        if (s == null || !s.IsValid) return false;
        return Time.time >= ReadyAt(s);
    }

    /// <summary>还剩多少秒冷却，UI 直接拿它画径向填充。</summary>
    public float Remaining(SkillDefinition s)
    {
        if (s == null) return 0f;
        return Mathf.Max(0f, ReadyAt(s) - Time.time);
    }

    private float ReadyAt(SkillDefinition s)
    {
        return readyAt.TryGetValue(s, out float t) ? t : 0f;
    }

    /// <summary>受理一次施法请求。只登记，不播动画 —— 真正的进入由状态机调 Enter，保证"状态切换只有一个入口"。
    /// <para>冷却在 Enter 里就开始算（起手即进 CD），前摇被打断时按资产配置返还冷却。</para>
    /// <param name="s">要放的技能数据。null 或未配好会被直接拒绝。</param>
    /// <returns>是否受理成功。false 时调用方不必做任何事。</returns>
    /// </summary>
    public bool RequestCast(SkillDefinition s)
    {
        if (s == null) return false;

        // 数据不完整时【明确报错】而不是静默拒绝：IsValid 依赖"有动画状态名"，
        // 没填就会让按技能键毫无反应，而 Console 里一个字的提示都没有 —— 那是最难查的一类问题。
        if (!s.IsValid)
        {
            Debug.LogWarning(
                $"[{s.name}] 技能数据不完整：Animator State Name 是空的，按技能键不会有任何反应。",
                s);
            return false;
        }

        if (playing || pending != null) return false;

        // 冷却中按键：直接拒绝，不打断演出、也不进队。
        if (!IsReady(s)) return false;
        pending = s;
        return true;
    }

    /// <summary>进入技能状态：正式开演。播动画、起 CD、清结算记录。
    /// <para>注意这里【不检查蓝量】—— 蓝是角色属性，应该在调用 RequestCast 之前判，
    /// 否则会出现"技能放出去了、蓝没扣"或"扣了蓝却被拒"两种不一致。</para>
    /// </summary>
    public override void Enter()
    {
        if (pending == null)
        {
            playing = false;
            return;
        }

        skill = pending;
        pending = null;
        playing = true;
        startTime = Time.time;
        controller.Health.Defense.BeginPlayerCast(skill.CastWindup, skill.CanBeParried);
        windupAudio = CombatAudio.PlayDelayed(skill.WindupSfx, controller.transform.position, skill.WindupSfxDelay);
        releaseAudio = null;
        releaseSfxPlayed = false;
        hitCooldown.Clear();
        spawnedFx.Clear();
        readyAt[skill] = Time.time + skill.Cooldown;

        // [定格] 每次进入都要重置：否则第二发技能会因为上一发留下的标记直接跳过定格。
        heldOnce = false;
        clipLength = 0f;
        fxEndAt = 0f;
        holding = false;
        holdUntil = 0f;
        if (controller.GetAnimator != null) controller.GetAnimator.speed = 1f;

        // [技能移动] 演出期间玩家照样能走：只用 walk 速度，Shift 不再触发奔跑/闪避。
        if (controller.PlayerMove != null) controller.PlayerMove.SetWalkOnly(true);

        Animator anim = controller.GetAnimator;
        if (anim != null) anim.CrossFadeInFixedTime(skill.AnimatorStateName, FadeTime);

        // 特效跟着动作一起出（起手那一帧），不跟着伤害延迟出。
        // 伤害晚一点只影响结算，视觉上应该是"杖一抬光波就出现"，而不是"抬手 → 半秒后凭空冒光"。
        SpawnFx();
        controller.NotifySkillWindup();
    }

    /// <summary>每帧推进：先按鼠标定朝向并走位（walk 速度）→ 算归一化时间 → 定格 → 结算窗口 → 判结束。</summary>
    public override void Tick()
    {
        if (!playing || skill == null || WasInterrupted) return;

        if (!releaseSfxPlayed && Time.time - startTime >= skill.CastWindup)
        {
            releaseSfxPlayed = true;
            windupAudio?.Stop();
            windupAudio = null;
            releaseAudio = CombatAudio.PlayDelayed(skill.ReleaseSfx, controller.transform.position, skill.ReleaseSfxDelay);
        }

        // [技能移动] 技能期间：朝向由鼠标（相机）决定，位移只平移、绝不改朝向。
        // TickMoveNoTurn 只算水平速度（walk 速度），位移仍由 PlayerMove.TickPhysics 统一施加 ——
        // 和普通移动同一条路径，所以不会出现"两个地方同时推角色"。
        // 动画不受影响：本状态从不让 PlayerMove 去切 Move。
        if (controller.PlayerMove != null)
        {
            controller.PlayerMove.FaceCameraYaw();     // 先定朝向，再按朝向算位移
            controller.PlayerMove.TickMoveNoTurn();
        }

        Animator anim = controller.GetAnimator;
        if (anim == null) { Finish(); return; }

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(0);

        // 动画还没切到技能状态：过渡期间什么都不做（此时读到的 t 是上一段动画的，会误判）。
        if (!st.IsName(skill.AnimatorStateName))
        {
            if (anim.IsInTransition(0)) return;

            // 【宽限期】关键：CrossFadeInFixedTime 只登记意图，同帧还没开始求值 ——
            // 刚进入的那一帧 IsName 是 false（还在上一个状态）、IsInTransition 也常常是 false
            // （过渡要到下一帧才开始），于是"刚起手就自我收尾"，表现就是按了技能键毫无反应。
            // 状态机又是 Enter() 后立刻 Tick()，这个竞态每发必现，所以必须给一段宽限。
            if (Time.time - startTime < EnterGrace) return;

            // 切过去之后就再也没见过这个状态：动画名写错或被打断，直接收尾。
            Finish();
            return;
        }

        // 循环型动画的 normalizedTime 会一圈圈累加（1.01、2.01…），取小数部分才能稳定地跟阈值比。
        float t = st.loop ? Mathf.Repeat(st.normalizedTime, 1f) : Mathf.Clamp01(st.normalizedTime);
        if (clipLength <= 0f) clipLength = st.length;    // 记下动画长度，循环型动画收尾要用

        // ① 生效段：起手后 DamageDelay 秒开始结算伤害，一直到技能结束都算生效。
        // 【为什么用真实秒数、不用动画进度】动画进度是"剪辑走了多少"，它会被三样东西扭曲：
        //   ① Animator.speed（定格时会变 0，进度就冻住了）；
        //   ② 状态过渡（切进技能的 0.08 秒里进度还在上一个状态上）；
        //   ③ 剪辑长度（换一个动作，同样的百分比对应的时间完全不同）。
        // 而"每 0.5 秒打一下"的 hitInterval 按真实时间算 —— 两把尺子混用，手感永远调不准。
        // 所以出伤时机也用秒：和 hitInterval、和冷却、和霸体窗口都是同一把尺子。
        // 【特效不在这儿出】特效在 Enter() 里就跟着动作一起播了，这里只负责伤害。
        // 【为什么排在定格之前】定格期间 t 冻结，若把结算放在"定格就 return"之后，
        // 整个定格期间一次都不结算 —— 表现为一次技能只掉一次血。
        if (Time.time - startTime >= skill.DamageDelay)
        {
            DealDamage();
        }

        // ② 定格：播到 LoopEnd 就把 Animator.speed 设成 0，停 LoopHold 秒再继续。
        // 它不是循环 —— 不重复动作，只把当前姿势多停一会儿，所以不会有拽播放头那种抽搐。
        // 要真正重复同一段只能拆 clip（Humanoid 的曲线在 muscle clip 里，拆不出来）。
        // 注意：定格只是"画面停住"，伤害在上面 ① 里照样按 hitInterval 继续结算。
        if (holding)
        {
            if (Time.time < holdUntil) return;      // 定格中：动画停住，等时间到
            holding = false;
            anim.speed = 1f;                        // 定格结束，恢复正常播放速度
            heldOnce = true;
            if (skill.HitEachLoop) SpawnFx();    // 勾了 Hit Each Loop：定格结束后剩下的动作再打一次（特效也再来一道）
        }

        if (!heldOnce && t >= skill.LoopEnd && skill.LoopHold > 0f)
        {
            holding = true;
            holdUntil = Time.time + skill.LoopHold;
            anim.speed = 0f;
            return;
        }

        // ③ 结束：动作播完【并且】最后一道特效也放完；防呆超时兜底。
        // 只判动作的话，冲击波会在半空被下一个状态切掉 —— 看起来就是"技能没放完就断了"。
        bool played = t >= 1f && !anim.IsInTransition(0);

        // 循环型动画（状态勾了 Loop Time）的 t 永远绕在 0~1 之间，等不到 t >= 1，
        // 这种只能按"动画长度 + 定格时长"算它演完，否则会一直卡到 6 秒防呆退出。
        bool animDone = st.loop
            ? (clipLength > 0f && Time.time - startTime >= clipLength + skill.LoopHold)
            : played;

        bool fxDone = Time.time >= fxEndAt;
        bool timeout = Time.time - startTime > SafetyTimeout;
        if ((animDone && fxDone) || timeout) Finish();
    }

    /// <summary>离开技能状态：清掉所有标记。冷却【不退还】—— 已经起手就算放过。</summary>
    public override void Exit()
    {
        if (controller.Health != null) controller.Health.Defense.EndPlayerCast();
        // 无论从哪条路离开技能状态，都必须把播放速度还回去，否则角色会永远定在定格帧上。
        if (controller.GetAnimator != null) controller.GetAnimator.speed = 1f;

        // 解除"只能走路"并清掉残余速度：不清的话，退出技能那一帧 moveVector 还留着上一次的值，
        // 而 Idle 状态不会去改它，TickPhysics 会继续按旧速度推着人滑一段。
        if (controller.PlayerMove != null)
        {
            controller.PlayerMove.SetWalkOnly(false);
            controller.PlayerMove.StopMove();
        }

        // 防呆：无论谁把我拽出技能状态（死亡、超时、外部强制切状态），都不能留下一道自己还在炸的特效。
        // 正常演完时这里已经没有活着的实例了，这个调用等于空转。
        StopSpawnedFx();
        StopSkillAudio();

        playing = false;
        skill = null;
        releaseSfxPlayed = false;
    }

    /// <summary>前摇期间是否已被命中打断。</summary>
    public bool WasInterrupted => playing && skill != null && controller.Health.Defense.CastInterrupted;

    /// <summary>被受击打断：收尾，并<b>按数据里的比例返还冷却</b>。
    /// <para>返还的是"绝对值"而不是"剩余量"：冷却从起手就开始算，直接写成
    /// <c>now + cooldown * (1 - 返还比例)</c>，这样返还多少与打断时刻无关 —— 0.8 永远只吃 20% 的 CD。</para>
    /// <para>蓝量不返还：技能已经放出去了，消耗就是消耗。</para></summary>
    public void InterruptByHit()
    {
        if (!WasInterrupted) return;

        // 先算好再 Finish：Finish 会把 skill 清空。
        SkillDefinition s = skill;
        readyAt[s] = Time.time + s.Cooldown * (1f - s.InterruptCdReturn);

        // [打断收尾] 被打断就不再等特效自然放完，当场全部停掉。
        // 只有这一条路径需要收：正常演完时 fxEndAt 已经到了，特效本来就该结束了。
        StopSpawnedFx();

        Finish();
    }

    /// <summary>把本次技能开出来的特效全部停掉并回收。
    /// <para>用 <see cref="VfxPool.Stop"/> 而不是 Destroy：它们是池化实例，停掉就是清粒子 + 还回池子，
    /// 下次放技能直接复用，不用重新 Instantiate。</para>
    /// <para>已经自己放完的实例再调一次 Stop 是无害的（<see cref="VfxInstance"/> 里有防重入）。</para></summary>
    private void StopSpawnedFx()
    {
        for (int i = 0; i < spawnedFx.Count; i++)
        {
            spawnedFx[i].Stop();
        }

        spawnedFx.Clear();
    }

    private void StopSkillAudio()
    {
        windupAudio?.Stop();
        releaseAudio?.Stop();
        windupAudio = null;
        releaseAudio = null;
    }

    /// <summary>收尾：统一出口。这里只清状态，播什么动画交给下一个进入的状态去决定
    /// （移动状态会在 Enter 里播 Move，空闲状态会播 Idle），避免两个地方同时抢动画。</summary>
    private void Finish()
    {
        controller.Health.Defense.EndPlayerCast();
        // 定格中途被打断时，speed 还停在 0 —— 不在这里还回去，角色会永远定在那一帧。
        Animator anim = controller.GetAnimator;
        if (anim != null) anim.speed = 1f;
        StopSkillAudio();

        playing = false;
        holding = false;
        skill = null;
    }

    /// <summary>生成技能特效。起手那一帧必出一次；勾了 Hit Each Loop 时，定格结束再多出一道。
    /// <para>用 <see cref="VfxPool"/> 而不是 Instantiate：技能可以连发，池化能省掉重复的实例化与销毁开销。
    /// 特效寿命（prefab 里的 duration / startLifetime）应与单圈时长对齐，否则会出现"动作停了特效还在"。</para>
    /// <para>【位姿统一由基类给】位置/角度/缩放全部来自 <see cref="SkillDefinitionBase"/> 的『特效位姿』
    /// （Fx Distance / Fx Offset / Fx Euler / Fx Scale），和突刺那条线用的是同一套公式，
    /// 所以调技能特效和调突刺特效是同一个操作。</para>
    /// </summary>
    private void SpawnFx()
    {
        if (skill.FxPrefab == null) return;

        Transform self = controller.transform;

        // 世界位姿由数据资产算，状态类不掺和偏移/旋转/缩放的具体公式
        SkillDefinitionBase.ResolveFxPose(self, skill.FxPose, out Vector3 pos, out Quaternion rot, out Vector3 scale);

        GameObject fx = VfxPool.Play(skill.FxPrefab, pos, rot, scale);

        // [技能移动] 挂到角色身上：之后角色怎么走、怎么转，光波都保持"相对角色"的偏移与朝向。
        // 已经在飞的粒子会留在原地（粒子系统的固有行为），新粒子跟着父级走。
        if (fx != null)
        {
            fx.transform.SetParent(self, true);
            spawnedFx.Add(new VfxPlayback(fx));      // 登记，打断时要能一个个收回来
        }

        // 记下这套特效的终点：技能要等它放完才收尾（见 Tick 里的 fxDone）。
        if (fx != null && fx.TryGetComponent(out VfxInstance inst))
            fxEndAt = Mathf.Max(fxEndAt, Time.time + inst.RemainingLife);
    }

    /// <summary>按 <see cref="SkillDefinition.Shape"/> 做一次范围查询，对每个 Health 结算一次伤害。
    /// <para>用 NonAlloc 版本：技能每帧可能被窗口触发多次，每次 new 数组会喂 GC。</para>
    /// </summary>
    private void DealDamage()
    {
        Transform self = controller.transform;
        int mask = skill.TargetMask;
        // [判定偏移] 原点 = 角色位置 + 按朝向旋转过的偏移，默认 (0,1,0) 就是"脚下往上 1 米"。
        Vector3 origin = self.position + self.TransformDirection(skill.HitOffset);
        Vector3 forward = self.forward;
        SkillHitShape shape = skill.Shape;
        int hitCount = SkillHitDetector.Collect(shape, origin, forward, self.rotation, skill.Radius, skill.Range, mask, buffer);

        for (int i = 0; i < hitCount; i++)
        {
            Collider c = buffer[i];
            if (c == null) continue;

            Health hp = c.GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            // 扇形要按角度再筛一次：半径内但身后的目标不该被打到。其它形状这里恒为 true。
            if (!SkillHitDetector.PassesAngle(shape, origin, forward, hp.transform.position)) continue;

            // [多次伤害] 每个目标各自计时：距上次命中不足 hitInterval 就跳过。
            // 这个判断顺便解决了"一个角色多个 Collider"的去重 —— 第一个 Collider 就会把时间写进去，
            // 同帧后面的 Collider 全部落在冷却里被跳过。
            if (hitCooldown.TryGetValue(hp, out float next) && Time.time < next) continue;
            hitCooldown[hp] = Time.time + skill.HitInterval;

            // 没有目标数量上限：查询到什么就打什么，结果只受 hitInterval 限制。
            if (!hp.TryTakeDamage(new DamageInfo(skill.Damage, 0f, 1f, skill.DamageType, controller.gameObject,
                skill.PoiseDamage, false, skill.EnemyRageGain), controller.Health.Defense)) continue;
            CombatAudio.PlayDelayed(skill.HitSfx, hp.transform.position, skill.HitSfxDelay);
            if (controller.Energy != null) controller.Energy.Add(skill.EnergyGainOnHit);
        }
    }
} 
