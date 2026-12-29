using System.Collections.Generic;
using UnityEngine;

/// <summary>突刺技能状态：向前冲刺 → 播 Ground Burst → 到时间戳引爆，之后按段结算多次伤害。
/// <para>【为什么又是独立状态，而不是塞进 <see cref="PlayerSkillState"/>】两者的"锁"完全不同：
/// 技能状态期间玩家还能自己走（姿态不变），突刺期间位移是技能自己在推，玩家的输入要被压掉。
/// 合在一起就得在每个分支里加 `if (isDash)`，很快会变成一坨 if。</para>
/// <para>【时间轴】全部按"从起手算起的秒数"走，不依赖动画进度：
/// <c>[0, DashTime)</c> 冲刺位移；<c>BurstAt</c> 播地面爆裂；<c>DetonateAt</c> 开始按段结算；
/// 之后每 <c>SegmentInterval</c> 秒结算一段，共 <c>SegmentCount</c> 段。</para>
/// <para>【判定和原地技能共用一套】每段都用基类的 Shape/Radius/Range/HitOffset 走
/// <see cref="SkillHitDetector"/>，所以"盒形突刺""扇形突刺"只是改资产里的一个下拉框。</para>
/// </summary>
public class PlayerDashSkillState : PlayerStateBase
{
    /// <summary>切动画的淡入时长，与技能、连招保持一致。</summary>
    private const float FadeTime = 0.08f;

    /// <summary>防呆：时间配错（比如 SegmentCount 填了几百）也不会把玩家永久锁在这里。</summary>
    private const float SafetyTimeout = 6f;

    /// <summary>最后一段打完后多留这么久，让引爆特效放完再退出状态。</summary>
    private const float TailTime = 0.3f;

    private readonly PlayerController controller;

    /// <summary>突刺技能 → 下次可用时刻。</summary>
    private readonly Dictionary<DashSkillDefinition, float> readyAt = new Dictionary<DashSkillDefinition, float>();

    // 判定用的复用容器，避免每段都分配新数组。
    private readonly Collider[] buffer = new Collider[SkillHitDetector.BufferSize];

    /// <summary>同一段内已经打到过的目标。防止一个角色多个 Collider 时同一段吃好几下。</summary>
    private readonly HashSet<Health> segHit = new HashSet<Health>();

    /// <summary>本次技能开出来的特效（拖影、爆裂）。被打断时要一个个收回去。</summary>
    private readonly List<VfxPlayback> spawnedFx = new List<VfxPlayback>(2);

    /// <summary>冲刺拖影的实例。它挂着角色作为子物体，冲刺一结束就要停，不能留到状态收尾。</summary>
    private VfxPlayback trailInstance;

    /// <summary>冲刺期间是否已经关掉了「玩家层 × Enemy 层」的碰撞。用它防止重复开/关。</summary>
    private bool ignoringEnemyCollision;

    /// <summary>开/关碰撞矩阵时用的两个层（关的时候必须用同一对，所以存下来）。</summary>
    private int ignoreLayerA;
    private int ignoreLayerB;



    private DashSkillDefinition skill;
    private DashSkillDefinition pending;
    private bool playing;
    private bool releaseSfxPlayed;
    private CombatAudioPlayback windupAudio;
    private CombatAudioPlayback releaseAudio;

    private float startTime;

    /// <summary>本次冲刺的方向，在 Enter 里定死。
    /// <para>为什么不每帧读 transform.forward：冲刺途中如果有任何东西（受击转身、其他脚本）改了朝向，
    /// 路径会拐弯；定死之后"朝哪冲"只有起手那一刻决定，可预期。</para></summary>
    private Vector3 dashDir = Vector3.forward;

    /// <summary>这一次冲刺已经走过的距离（米）。冲刺按"距离"推进而不是按时间，见 <see cref="DashStep"/>。
    /// <para>按时间推的问题：速度 × Time.deltaTime 在卡帧时一帧就能走掉 2~7 米，
    /// 表现在画面上就是"人没了、下一帧出现在远处" —— 也就是瞬移感。按距离推 + 单帧上限就永远不会跳。</para></summary>
    private float travelled;

    /// <summary>冲刺每帧最多走多少米。用来兜住卡帧：正常 60 帧时一帧约 0.33 米，远到不了上限；
    /// 卡到 0.3 秒一帧时，若不加限制就会一帧走 6 米（瞬移），加了就是 0.5 米。调小=更卡但绝不跳帧。</summary>
    [Tooltip("冲刺每帧最多移动的距离（米）。用于防止掉帧时出现瞬移感。")]
    [SerializeField] private float maxStepPerFrame = 0.5f;

    /// <summary>冲刺段的物理是否已经还回去了。见 Tick 里 ① 分支：只有冲刺那段占着位移所有权。</summary>
    private bool physicsReleased;

    private bool burstPlayed;
    private bool detonated;

    /// <summary>已经结算到第几段（0 表示还没打）。</summary>
    private int segmentIndex;

    public PlayerDashSkillState(PlayerController controller)
    {
        this.controller = controller;
    }

    #region 对外状态：给 PlayerController.DecideState 用

    /// <summary>是否正在演突刺。</summary>
    public bool IsPlaying => playing;

    /// <summary>是否有一个已受理、等待 Enter 的突刺。</summary>
    public bool HasPending => pending != null;

    /// <summary>本次正在演的突刺数据，没有则为 null。</summary>
    public DashSkillDefinition Current => skill;

    /// <summary>这个技能现在能不能放（冷却好了、数据完整）。</summary>
    public bool IsReady(DashSkillDefinition s)
    {
        if (s == null || !s.IsValid) return false;
        return Time.time >= ReadyAt(s);
    }

    /// <summary>还剩多少秒冷却，UI 直接拿它画径向填充。</summary>
    public float Remaining(DashSkillDefinition s)
    {
        if (s == null) return 0f;
        return Mathf.Max(0f, ReadyAt(s) - Time.time);
    }

    private float ReadyAt(DashSkillDefinition s)
    {
        return s != null && readyAt.TryGetValue(s, out float t) ? t : 0f;
    }

    /// <summary>登记一次释放请求。只登记不播动画 —— 真正的进入由状态机调 <see cref="Enter"/> 完成。</summary>
    /// <para>两道门必须都有：正在演 / 已经有一个排队 → 直接丢弃这次按键。
    /// 少了这一句，冷却被受击返还之后（<see cref="InterruptByHit"/> 里 readyAt 会被拉回现在），
    /// 按几次 R 就会排几次队，等当前这次演完再一个个兑现 —— 表现就是"dash 动画按按下的次数重复播放"。</para>
    public void RequestCast(DashSkillDefinition s)
    {
        if (s == null) return;
        if (playing || pending != null) return;   // 已受理的请求不会被后来的按键顶掉
        if (!IsReady(s)) return;

        pending = s;
    }

    /// <summary>前摇期间是否已被命中打断。</summary>
    public bool WasInterrupted => playing && skill != null && controller.Health.Defense.CastInterrupted;

    #endregion

    #region 状态机接口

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


        // 冷却从起手算起，不是从结束算起（和普通技能保持一致，玩家更容易预期）。
        readyAt[skill] = Time.time + skill.Cooldown;

        burstPlayed = false;
        detonated = false;
        segmentIndex = 0;
        travelled = 0f;            // 每次冲刺都重新计距离
        physicsReleased = false;   // 每次起手都重新"占用"一次位移所有权
        ReleaseFx();

        // 冲刺期间玩家的输入不能推人：位移全部由本状态用 CharacterController 施加。
        if (controller.PlayerMove != null) controller.PlayerMove.StopMove();

        // 冲刺期间把 PlayerMove 的物理整段冻掉（含重力与它那次 Move）。
        // 为什么：TickPhysics 每帧也会调一次 CharacterController.Move，冲刺时就是"两股力同时推同一个人"，
        // 撞到坡面/台阶时两边互相把胶囊顶来顶去，看起来就是抽搐。位移所有权只留本状态。
        if (controller.PlayerMove != null) controller.PlayerMove.SetFrozen(true);

        // [自动索敌] 范围内有敌人 -> 先转向最近的那个，再朝它冲；没有 -> 保持当前朝向。
        // 转向必须在定 dashDir 之前，否则会冲在旧朝向那条线上。
        Health autoTarget = FindAutoTarget();
        if (autoTarget != null) FaceTowards(autoTarget.transform.position);

        dashDir = controller.transform.forward;

        Animator anim = controller.GetAnimator;
        if (anim != null)
        {
            anim.speed = 1f;      // 上一次技能可能把速度定住了，进状态先还回去
            anim.CrossFadeInFixedTime(skill.AnimatorStateName, FadeTime);
        }

        // [拖影] 冲刺期间一直留在角色身上：挂成子物体，角色冲多远它就跟多远。
        // 之前这里漏了生成，表现就是"冲刺完全没特效"。
        SpawnTrail();

        // [穿敌] 冲刺期间不跟 Enemy 层的碰撞盒发生阻挡。
        BeginIgnoreEnemyCollision();
        controller.NotifySkillWindup();
    }

    public override void Tick()
    {
        if (!playing || skill == null || WasInterrupted) return;

        float elapsed = Time.time - startTime;

        if (!releaseSfxPlayed && elapsed >= skill.CastWindup)
        {
            releaseSfxPlayed = true;
            windupAudio?.Stop();
            windupAudio = null;
            releaseAudio = CombatAudio.PlayDelayed(skill.ReleaseSfx, controller.transform.position, skill.ReleaseSfxDelay);
        }


        // ① 冲刺段：自己推位移。判定用"走够距离没有"，不用"过了多少秒"——
        // 卡帧时按时间会在少数几帧里把整段距离走完，看上去就是瞬移。
        if (travelled < skill.DashDistance - 0.001f) DashStep();
        else
        {
            // 冲刺一结束就把物理还回去：只有冲刺那 0.35 秒归本状态管，
            // 后面引爆/分段结算期间人应该正常受重力（不然冲出平台会悬在空中）。
            if (!physicsReleased && controller.PlayerMove != null)
            {
                physicsReleased = true;
                controller.PlayerMove.SetFrozen(false);
            }

            StopTrail();
        }

        // ② 地面爆裂：到点只放一次。
        if (!burstPlayed && elapsed >= skill.BurstAt)
        {
            burstPlayed = true;

            // 位置/朝向/缩放来自资产里的「爆裂位姿」，基准点就是角色【此刻的位置】。
            // 不按"预定落点"算：突刺中途被墙截住时，实际只走了一半，
            // 特效该出现在角色真正停下的地方，而不是墙里面。
            Transform self = controller.transform;
            SkillDefinitionBase.ResolveFxPose(self, skill.BurstPose, out Vector3 pos, out Quaternion rot, out Vector3 scale);
            SpawnFx(skill.BurstFx, pos, rot, scale);
        }

        // ③ 引爆 + 分段结算。
        if (elapsed >= skill.DetonateAt)
        {
            detonated = true;
            SettleSegments(elapsed);
        }

        // ④ 收尾：最后一段打完之后再留 TailTime 给特效。
        if (elapsed >= skill.EndTime + TailTime || elapsed >= SafetyTimeout) Finish();
    }

    public override void Exit()
    {
        if (controller.Health != null) controller.Health.Defense.EndPlayerCast();
        // 兜底还原碰撞矩阵：Finish 正常走时会还原，这里防"被别的状态强行切走"。
        EndIgnoreEnemyCollision();

        // 解冻物理：冲刺期间位移归本状态，离开时一定要还回去，否则人会永久失去重力。
        if (controller.PlayerMove != null) controller.PlayerMove.SetFrozen(false);

        // 正常演完时特效已经自己放完，这里只兜底"被打断/被强制切走"的情况。
        if (detonated)
        {
            StopTrail();
            spawnedFx.Clear(); // 已释放的爆裂特效自然播完，下一次 R 不再回收它。
        }
        else ReleaseFx();

        StopSkillAudio();

        playing = false;
        skill = null;
        releaseSfxPlayed = false;
    }

    #endregion

    #region 自动索敌

    /// <summary>在自动索敌半径里找最近的、还活着的敌人。找不到返回 null（= 按当前朝向突刺）。
    /// <para>规则细节：不要求视线（隔墙也算找到），因为需求是"范围内有敌人就转向"；
    /// 距离只比水平距离，避免敌人站在斜坡上被算得更远。</para></summary>
    private Health FindAutoTarget()
    {
        float radius = skill.AutoLockRadius;
        if (radius <= 0f) return null;

        Vector3 center = controller.transform.position;
        int count = Physics.OverlapSphereNonAlloc(center, radius, buffer, skill.AutoLockMask, QueryTriggerInteraction.Ignore);

        Health best = null;
        float bestSqr = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider c = buffer[i];
            if (c == null) continue;

            Health hp = c.GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            Vector3 delta = hp.transform.position - center;
            delta.y = 0f;

            float sqr = delta.sqrMagnitude;
            if (sqr >= bestSqr) continue;

            bestSqr = sqr;
            best = hp;
        }

        return best;
    }

    /// <summary>把朝向瞬间转到目标方向（只转水平）。用瞬间而不是插值：
    /// 突刺第一帧就开始位移，插值会让前几帧的冲刺方向偏掉。</summary>
    private void FaceTowards(Vector3 worldPoint)
    {
        Transform self = controller.transform;
        Vector3 dir = worldPoint - self.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;

        self.rotation = Quaternion.LookRotation(dir.normalized);
    }

    #endregion

    #region 冲刺

    /// <summary>推一帧位移。</summary>
    private void DashStep()
    {
        CharacterController cc = controller.CharacterController;
        Transform self = controller.transform;
        if (cc == null || self == null) return;

        // 本帧要走的距离 = 速度 × 帧时间，但被两个上限夹住：
        //   · 剩余距离：走够 DashDistance 就停，不会冲过头
        //   · 单帧上限 maxStepPerFrame：卡帧时也不会一步跨出去一大截（这就是瞬移感的来源）
        float step = Mathf.Min(skill.DashSpeed * Time.deltaTime, maxStepPerFrame, skill.DashDistance - travelled);

        // 用 CharacterController.Move 而不是直接改 position：
        // 撞墙时会被挡住、贴地时会顺着坡度走，直接改 position 会穿进墙里。
        // 【撞敌人不停】突刺要能穿过敌人（需求），所以这里不做任何"前方有敌人就收"的探测。
        cc.Move(dashDir * step);
        travelled += step;               // 撞墙被挡住也算走过：冲刺时长不被墙无限拉长
    }

    #endregion

    #region 分段伤害

    /// <summary>按"到点就结算"的方式推进段数。用 while 而不是 if：卡帧时可能一次性到点好几段，
    /// 这样每段照样各打一次，不会因为掉帧把中间几段吞掉。</summary>
    private void SettleSegments(float elapsed)
    {
        while (segmentIndex < skill.SegmentCount)
        {
            float due = skill.DetonateAt + segmentIndex * skill.SegmentInterval;
            if (elapsed < due) break;

            ApplySegment(segmentIndex);
            segmentIndex++;
        }
    }

    /// <summary>结算一段伤害：以"角色位置 + 判定偏移"为原点，按资产里的形状查一次范围。
    /// 同一段内同一个目标只吃一下。
    /// (参数 index：第几段，用来取这一段的伤害值)</summary>
    private void ApplySegment(int index)
    {
        float damage = skill.GetSegmentDamage(index);
        if (damage <= 0f) return;

        // 每段都要清空去重集合：segHit 只在"同一段内"去重。
        // 不清的话第二段之后所有人都会被当成"这段已经打过了"，表现就是"只掉一次血"。
        segHit.Clear();

        Transform self = controller.transform;
        SkillHitShape shape = skill.Shape;
        Vector3 origin = SkillHitDetector.OriginOf(self, skill.HitOffset);
        Vector3 forward = self.forward;

        int count = SkillHitDetector.Collect(shape, origin, forward, self.rotation,
                                            skill.Radius, skill.Range, skill.TargetMask, buffer);

        for (int i = 0; i < count; i++)
        {
            Collider c = buffer[i];
            if (c == null) continue;

            Health hp = c.GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            // 扇形要按角度再筛一次：半径内但身后的目标不该被打到。其它形状这里恒为 true。
            if (!SkillHitDetector.PassesAngle(shape, origin, forward, hp.transform.position)) continue;

            // 一个角色可能有多个 Collider，靠这个集合保证"一段只吃一下"。
            if (!segHit.Add(hp)) continue;

            if (!hp.TryTakeDamage(new DamageInfo(damage, skill.CritRate, skill.CritMultiplier, skill.DamageType,
                controller.gameObject, skill.PoiseDamage > 0f ? skill.PoiseDamage : damage * 0.25f, false, skill.EnemyRageGain), controller.Health.Defense)) continue;
            CombatAudio.PlayDelayed(skill.HitSfx, hp.transform.position, skill.HitSfxDelay);
            if (controller.Energy != null) controller.Energy.Add(skill.EnergyGainOnHit);
        }
    }

    #endregion

    #region 特效与收尾

    /// <summary>放一个池化特效并登记。留空 prefab 时什么也不做，判定照常进行。</summary>
    private void SpawnFx(GameObject prefab, Vector3 pos, Quaternion rot, Vector3 scale)
    {
        if (prefab == null) return;

        GameObject fx = VfxPool.Play(prefab, pos, rot, scale);
        if (fx != null) spawnedFx.Add(new VfxPlayback(fx));
    }

    /// <summary>冲刺拖影：挂成角色的子物体，跟着位移与转向一起走。
    /// <para>为什么不按帧 spawn 一堆：拖影要的是"人一直在拖出一道"，跟着角色走的那一发就够；
    /// 每帧生成会把池子打爆，而且收不干净。</para>
    /// <para>留空 prefab 时什么也不做。</para></summary>
    private void SpawnTrail()
    {
        if (skill == null || skill.TrailFx == null) return;

        // 位置/朝向/缩放来自资产里的「拖影位姿」，和爆裂、技能特效共用同一个解算方法
        Transform self = controller.transform;
        SkillDefinitionBase.ResolveFxPose(self, skill.TrailPose, out Vector3 pos, out Quaternion rot, out Vector3 scale);

        GameObject fx = VfxPool.Play(skill.TrailFx, pos, rot, scale);
        if (fx == null) return;

        // worldPositionStays = true：保持生成时的世界位姿，换父子不会被挪一下
        fx.transform.SetParent(self, true);

        trailInstance = new VfxPlayback(fx);
    }

    /// <summary>停掉拖影。幂等：已经停过就直接返回，不会重复回收同一个实例。</summary>
    private void StopTrail()
    {
        trailInstance.Stop();
        trailInstance = default;
    }

    /// <summary>冲刺期间让「玩家层 × Enemy 层」互不碰撞 —— 这就是"突刺穿过敌人"的实现方式。
    /// <para>为什么不直接改角色的 Layer：改 Layer 会连带影响索敌、伤害遮罩、相机遮挡等一堆东西；
    /// 这里只动 Physics 的层碰撞矩阵，冲刺一结束立刻还原，其它系统看到的东西完全不变。</para>
    /// <para>为什么不逐个 Collider 调 Physics.IgnoreCollision：敌人身上的碰撞体是运行时变的
    /// （CharacterController、被换掉的武器、池化出来的身体），逐个体登记既抓不全也容易漏关。</para>
    /// <para>注意它是全局状态：同一时刻只应该有一次突刺在跑（玩家只有一个，这里够用）。</para></summary>
    private void BeginIgnoreEnemyCollision()
    {
        if (ignoringEnemyCollision) return;

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        int selfLayer = controller.gameObject.layer;
        if (enemyLayer < 0 || selfLayer < 0 || selfLayer == enemyLayer) return;

        ignoreLayerA = selfLayer;
        ignoreLayerB = enemyLayer;
        Physics.IgnoreLayerCollision(selfLayer, enemyLayer, true);
        ignoringEnemyCollision = true;
    }

    /// <summary>还原碰撞矩阵。幂等：没开过就直接返回。</summary>
    private void EndIgnoreEnemyCollision()
    {
        if (!ignoringEnemyCollision) return;

        Physics.IgnoreLayerCollision(ignoreLayerA, ignoreLayerB, false);
        ignoringEnemyCollision = false;
    }

    /// <summary>把本次开出来的特效全部停掉并回收（池化实例，不 Destroy）。</summary>
    private void ReleaseFx()
    {
        StopTrail();

        for (int i = 0; i < spawnedFx.Count; i++)
        {
            spawnedFx[i].Stop();
        }

        spawnedFx.Clear();
    }

    /// <summary>收尾：只清状态。播什么动画交给下一个进入的状态决定，避免两处同时抢 Animator。</summary>
    private void Finish()
    {
        controller.Health.Defense.EndPlayerCast();
        EndIgnoreEnemyCollision();

        Animator anim = controller.GetAnimator;
        if (anim != null) anim.speed = 1f;
        StopSkillAudio();

        playing = false;
        skill = null;

        // 收尾连"排队中的请求"一起清：否则冷却被返还后攒下的那几次按键，会在下一次进入时被逐个兑现。
        pending = null;
    }

    private void StopSkillAudio()
    {
        windupAudio?.Stop();
        releaseAudio?.Stop();
        windupAudio = null;
        releaseAudio = null;
    }

    /// <summary>被受击打断：收回特效、按比例返还冷却，然后收尾。</summary>
    public void InterruptByHit()
    {
        if (!WasInterrupted) return;

        // 先取出来再 Finish：Finish 会把 skill 清空。
        DashSkillDefinition s = skill;
        readyAt[s] = Time.time + s.Cooldown * (1f - s.InterruptCdReturn);

        ReleaseFx();
        Finish();
    }

    #endregion
}
