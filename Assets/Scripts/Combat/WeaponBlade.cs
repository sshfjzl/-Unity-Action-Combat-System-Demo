using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>一刀的判定窗口：这段动画里，刀真正扫过敌人的"那一段"。用归一化时间（0~1）而不是第几秒：clip 长度变了、Animator 里 Speed 调了，秒数会全废，而归一化时间永远指向"动作播到百分之几"。之所以做成一张表、还允许同一段动画填好几行：连着挥三刀的动画就是同一段 clip 里的三个窗口，每个窗口各自记命中，同一个敌人会被三刀各打一次。</summary>
[System.Serializable]
public class HitWindow
{
    /// <summary>动画状态名</summary>
    [Tooltip("动画状态名")]
    public string clip = "Attack1";

    /// <summary>窗口起点（归一化时间 0~1）。</summary>
    [Tooltip("窗口起点（归一化时间 0~1）。")]
    public float start;

    /// <summary>窗口终点（归一化时间 0~1）。</summary>
    [Tooltip("窗口终点（归一化时间 0~1）。")]
    public float end;

    /// <summary>这一刀的基础伤害（还没算暴击和抗性）。连招里每段可以给不同数值。</summary>
    [Tooltip("这一刀的基础伤害（还没算暴击和抗性）。连招里每段可以给不同数值。")]
    public float damage = 10f;

    /// <summary>这一刀是否允许被受击方弹反。普通攻击默认关闭。</summary>
    [Tooltip("这一刀是否允许被受击方弹反。")]
    public bool canBeParried;
    [Tooltip("本段攻击造成的韧性伤害。0 时按伤害的 25% 计算。")]
    [Min(0f)] public float poiseDamage;
    [Tooltip("本次普通攻击命中后恢复的能量。")][Min(0f)] public float energyGain;
    [Tooltip("本段攻击每次对目标实际结算一次伤害时增加的怒气。目标没有 EnemyRage 组件时自动忽略。")][Min(0f)] public float rageGain;
    /// <summary>这一刀风迹的旋转（度），叠在刀的朝向上。0 = 完全跟着刀。</summary>
    [Tooltip("这一刀风迹的旋转（度），叠在刀的朝向上。0 = 完全跟着刀。")]
    public Vector3 slashEuler;

    /// <summary>这一刀风迹相对刀身中点的偏移（米，刀的本地坐标，Y = 沿刀身）。</summary>
    [Tooltip("这一刀风迹相对刀身中点的偏移（米，刀的本地坐标，Y = 沿刀身）。")]
    public Vector3 slashOffset;

    /// <summary>这一刀的缩放倍率，乘在 WeaponBlade 的 Slash Scale 上。必须 > 0 才生效 —— 0 表示"没配"，沿用全局值。不能直接把 0 当倍率，否则旧场景里所有窗口的风迹都会缩成看不见。</summary>
    [Tooltip("这一刀的缩放倍率，乘在 WeaponBlade 的 Slash Scale 上。必须 > 0 才生效 —— 0 表示＂没配＂，沿用全局值。不能直接把 0 当倍率，否则旧场景里所有窗口的风迹都会缩成看不见。")]
    public float slashScaleMul;
    [Tooltip("该段刀光本地 XYZ 缩放，叠加在原有整体倍率上。")]
    public Vector3 slashAxisScale = Vector3.one;
    [Tooltip("本段命中火花的位置、旋转和缩放。原点为接触点，Z 轴沿命中方向。")]
    public FxPose hitFxPose = new FxPose { distance = 0f };
}

/// <summary>刀身判定组件：一根从刀根到刀尖的胶囊，跟着刀的骨骼动。和"角色前方放个球"的区别：刀举过头顶时球还在身前，会误判打到面前的人；胶囊的判定范围就是刀扫过的空间，起手、收刀都不会乱打。为什么不用 OnTriggerEnter： 1. 触发器要求至少一方有 Rigidbody，而玩家是 CharacterController，不算； 2. 物理帧默认 50Hz，一次挥砍的有效区间只有几帧，细胶囊很容易整帧穿过去。所以改成"窗口内每帧查一次 OverlapCapsule" —— 不做物理事件，只在需要时查询。它不认识状态机、也不认攻击第几段：状态类每帧把"现在在播哪个状态 + 播到百分之几" 喂给 Tick，它自己查窗口表决定这一帧要不要扫。加一段新连招只要在 Inspector 里加几行窗口，代码一行都不用动。</summary>
public class WeaponBlade : MonoBehaviour
{

    /// <summary>判定窗口表。【一行 = 一次挥砍】，同一段动画可以填多行。调法：选中刀 → 播动画 → 看 Scene 里胶囊什么时候变亮红，红早了把 start 调大，红晚了调小。</summary>
    [Header("窗口表：一段动画可以填多行，一行 = 一次挥砍")]
    [Tooltip("判定窗口表。一行 = 一次挥砍，同一段动画可以填多行。调法：选中刀 → 播动画 → 看 Scene 里胶囊什么时候变亮红；红早了把 start 调大，红晚了调小。")]
    [SerializeField]
    private List<HitWindow> windows = new List<HitWindow>
    {
        new HitWindow { clip = "Attack1", start = 0.08f, end = 0.33f, damage = 10f },
        new HitWindow { clip = "Attack2", start = 0.28f, end = 0.55f, damage = 12f },
        new HitWindow { clip = "Attack3", start = 0.20f, end = 0.60f, damage = 18f },
    };

    // [攻击数据] 外部提供的窗口表（来自 PlayerAttackDefinition）。有就用它，没有就回退到上面 Inspector 里那张。
    // 之所以不直接把 Inspector 那张表清空覆盖掉：没配资产的旧场景、以及只想临时看某个招式的人，
    // 都还能靠刀上这张表工作 —— 资产是"可选升级"，不是"必须存在"。
    private List<HitWindow> overrideWindows;

    /// <summary>当前生效的窗口表：外部提供优先，否则用 Inspector 里这张。
    /// <para>注意这里判的是"非空且非空表"：<see cref="PlayerAttackDefinition"/> 的 Windows 默认是空列表，
    /// 传进来一张空表应该理解为"这套招式没有判定"，还是"回退"？选定后者 —— 因为空表更常见的成因是
    /// 新建资产还没填，这时候回退到刀上的表至少还能打出伤害，比静默无伤更好排查。</para>
    /// </summary>
    public List<HitWindow> ActiveWindows =>
        overrideWindows != null && overrideWindows.Count > 0 ? overrideWindows : windows;

    /// <summary>开战前准备判定缓冲和首刀特效。
    /// <param name="table">新的窗口表；传 null 或空表都表示回退到 Inspector 里那张。</param>
    /// </summary>
    internal void PrepareCombat(List<HitWindow> table)
    {
        SetWindows(table);
        ResetSwing(null);
        VfxPool.Prewarm(slashFx, 1);
        VfxPool.Prewarm(hitFx, 1);
        VfxPool.QueueWarmup(hitFx, 3);
    }

    public void SetWindows(List<HitWindow> table) => overrideWindows = table;

    /// <summary>清除外部窗口表，回到 Inspector 里那张。换回普通攻击以外的流程（比如技能）时调用。</summary>
    public void ClearWindows() => overrideWindows = null;

    /// <summary>物理查询的结果容器，长度 16 表示一次最多接住 16 个碰撞体。复用同一个数组是因为攻击是高频路径，每帧 new 会持续给 GC 添活。用 NonAlloc 版本的 API 就是为了能塞进这个固定数组。</summary>
    private readonly Collider[] buffer = new Collider[16];

    /// <summary>收刀追击用的临时集合。一段动画可能填好几个窗口，同一个敌人被两个窗口都打过时收刀只该补一下，所以先把命中记录并进来去重再结算。提成字段而不是每次 new，是因为它只在收刀那一帧用一次。</summary>
    private readonly HashSet<Health> finisherBuffer = new HashSet<Health>();
    private readonly HashSet<Health> finisherParryableBuffer = new HashSet<Health>();

    /// <summary>每个窗口一份"这一刀已经打到谁"的表。窗口一换（下一刀）就清空，于是"同一窗口不重复扣血"和"下一刀能再打一次"共用同一套机制，不用两个计时器。</summary>
    private HashSet<Health>[] hitSets;   // 处于受击的状态

    /// <summary>每个窗口是否已经扫过（越过 end 就置 true）。用来保证一个窗口只结算一次，也用来在关闭时打一次诊断日志。</summary>
    private bool[] windowDone;

    /// <summary>玩家能量池（普攻命中回能用）。刀挂在玩家子物体下，<c>transform.root</c> 就是玩家。</summary>
    private PlayerEnergy playerEnergy;

    /// <summary>是否已经找过 <see cref="playerEnergy"/>：只找一次，之后命中结算不再 GetComponent。</summary>
    private bool energySearched;

    /// <summary>上一次喂进来的动画状态名，用来认出"换动作了"。与当前 clip 不同就重开命中表。</summary>
    private string lastClip;

    /// <summary>上一帧的归一化时间（0~1）。用"上一帧 → 这一帧"的区间与窗口求交，而不是只判断当前值在不在窗口里，这样即使掉帧也不会跳过短窗口。</summary>
    private float lastT = -1f;

    /// <summary>上一帧刀的旋转，用于跨帧插值扫掠。只查当前位置会漏刀：刀尖一帧能移动 0.3m 左右，而胶囊半径只有 0.1，中间那 0.2m 根本没人查，敌人正好卡在两帧之间就整段穿过去了。</summary>
    private Quaternion lastRot = Quaternion.identity;

    /// <summary>上一帧刀的位置，与 lastRot 一起构成"上一帧姿态"。</summary>
    private Vector3 lastPos;

    /// <summary>是否有一份可信的上一帧姿态。false = 刚重开一套，此时 lastPos/lastRot 还是上次残留，不能拿来插值。</summary>
    private bool hasLastPose;

    // [风迹] 当前挂在半空的那一道风迹。下一次 PlaySlash 之前先把它停掉，否则连招每 0.3 秒一刀、而一道风迹能活一秒多，会同时看到两道朝向不同的弧。
    private VfxPlayback slashInstance;

    #region Tick：每帧由状态类喂入"当前状态 + 进度"

    /// <summary>每帧由 PlayerAttackState 调用，推进判定：认出换动作、检查窗口、在窗口内做扫掠检测，最后记下这一帧的刀姿态供下一帧插值。（参数 clip：当前正在播放的 Animator 状态名，必须与窗口表里的 clip 一致；t：该状态的归一化时间 0~1（来自 AnimatorStateInfo.normalizedTime）。注意要传"当前这一段"的时间，不能是过渡中上一段残留的时间。）</summary>
    public void Tick(string clip, float t)
    {
        if (ActiveWindows.Count == 0) return;

        // 首次采样已进入窗口时仍要播风迹。跳过整个窗口时不补播过期特效。
        if (clip != lastClip || t < lastT - 0.01f) ResetSwing(clip);

        for (int i = 0; i < ActiveWindows.Count; i++)
        {
            HitWindow w = ActiveWindows[i];
            if (w.clip != clip) continue;       // 不是这一段的窗口
            if (windowDone[i]) continue;        // 这个窗口已经扫过了

            bool crossed = (lastT >= 0f || t <= w.end) && lastT <= w.end && t >= w.start;

            // [风迹] 只在"从窗口起点之前跨进窗口"这一帧播一次，且要求本帧仍落在窗口内（t <= end）：帧率波动或时间回退时，
            // 单看"过了起点"会在窗口结束之后还满足条件，就会在收刀段补一道错位的弧。
            if (lastT < w.start && t >= w.start && t <= w.end)
            {
                PlaySlash(w);
            }

            if (crossed) SweepDetect(w, hitSets[i]);

            if (t > w.end)
            {
                windowDone[i] = true;

                if (logHits && hitSets[i].Count == 0) LogHit($"[刀] {clip} 窗口结束，未接触目标", this);
            }
        }

        lastPos = transform.position;
        lastRot = transform.rotation;
        hasLastPose = true;

        lastT = t;
    }

    #endregion

    #region EndSwing：攻击结束或被打断时关掉整套窗口

    /// <summary>攻击结束 / 被打断（翻滚、掉落）时调用，把这一整套窗口关掉。不关的话，刀收回刀鞘后残留的 lastT 会让下一套攻击的第一帧就误判。这里不设"停判标志"，而是把 lastClip 清空 —— 下次 Tick 进来时 clip 一定不等于 null，自然走 ResetSwing 重新开表。</summary>
    public void EndSwing()
    {
        lastClip = null;
        lastT = -1f;
        hasLastPose = false;
        ClearHitSets();
    }

    #endregion

    #region ResetSwing：开始新的一套攻击

    /// <summary>重开一套判定：按需重建命中表结构、清空记录、把时间从 -1 起步。（参数 clip：新开始的动画状态名，会被记为 lastClip。）</summary>
    private void ResetSwing(string clip)
    {
        int n = ActiveWindows.Count;
        if (hitSets == null || hitSets.Length != n)
        {
            hitSets = new HashSet<Health>[n];
            windowDone = new bool[n];
            for (int i = 0; i < n; i++) hitSets[i] = new HashSet<Health>();
        }
        ClearHitSets();

        lastClip = clip;
        lastT = -1f;
        hasLastPose = false;
    }

    #endregion

    #region ClearHitSets：清空所有窗口的命中记录与完成标记

    /// <summary>把每个窗口的"已打到谁"清空，并把"是否已完成"重置为 false。相当于把整把刀的判定状态恢复到"这一刀还没挥"。</summary>
    private void ClearHitSets()
    {
        if (hitSets == null) return;
        for (int i = 0; i < hitSets.Length; i++)
        {
            hitSets[i].Clear();   // 清空该 health 的受伤记录
            if (windowDone != null && i < windowDone.Length) windowDone[i] = false;
        }
    }

    #endregion

    #region PlaySlash：在刀身中点播一发挥砍风迹

    /// <summary>在刀身中点播一发挥砍风迹，只在某个窗口刚开始的那一帧被调用。位置取"刀根到刀尖的中点"而不是刀根：风迹粒子会向四周扩散，贴着刀根放会有一半糊在手和手臂上。（参数 w：触发它的窗口。它决定用哪一套微调，也决定日志里的段名。）</summary>
    private void PlaySlash(HitWindow w)
    {
        if (slashFx == null) return;

        ResolveSlashPose(w, out Vector3 pos, out Quaternion rot, out Vector3 scale);

        // [风迹] 新的一道顶掉旧的一道：同一时刻刀上只挂一道弧，连招时不会出现两道不同朝向的风迹并列。
        slashInstance.Stop();

        slashInstance = new VfxPlayback(VfxPool.Play(slashFx, pos, rot, scale));

    }

    /// <summary>算出风迹的世界位置、朝向和缩放。预览和实跑共用这一份公式。分开写是这类问题最常见的返工原因 —— 预览里调对了，跑起来又是另一个朝向，然后就再也对不上了。位置和旋转直接取窗口里的值，没有全局基准：每一刀的挥砍平面都不同，强行共用一份基准只会让其中一段对、其余全歪。缩放是"全局基准 × 窗口倍率"，因为整套连招通常一起偏大，那种情况调一处就够。（参数 w：这一刀对应的窗口。传 null 表示没有窗口可用，落到默认姿态。）</summary>
    private void ResolveSlashPose(HitWindow w, out Vector3 pos, out Quaternion rot, out Vector3 scale)
    {
        Vector3 offset = w != null ? w.slashOffset : Vector3.zero;
        Vector3 euler = w != null ? w.slashEuler : Vector3.zero;

        scale = (w != null ? w.slashAxisScale : Vector3.one) * Mathf.Max(0.01f, slashScale);
        if (w != null && w.slashScaleMul > 0f) scale *= w.slashScaleMul;

        Vector3 mid = transform.position
                    + transform.TransformDirection(bladeAxis.normalized) * (bladeLength * 0.5f);

        pos = mid + transform.TransformDirection(offset);

        rot = transform.rotation * Quaternion.Euler(euler);
    }

    /// <summary>取预览/Gizmos 要用的那一行窗口。索引越界时夹回有效范围，免得你删了窗口、索引还停在旧值上，预览直接报越界。</summary>
    private HitWindow GetPreviewWindow()
    {
        if (ActiveWindows == null || ActiveWindows.Count == 0) return null;
        int i = Mathf.Clamp(previewWindowIndex, 0, ActiveWindows.Count - 1);
        return ActiveWindows[i];
    }

#if UNITY_EDITOR
    /// <summary>上一次预览生成的临时对象。再点一次时先删掉它，场景里最多留一个。</summary>
    private static GameObject slashPreview;

    /// <summary>预览定格在第几秒。风迹在这一刻弧面最完整，最适合对位置和朝向。觉得太早/太晚可以改这个数。</summary>
    private const float PreviewTime = 0.12f;

    /// <summary>在编辑器里预览一发挥砍风迹，不用进 Play。 Edit 模式下粒子不会自己播，所以这里手动 Simulate 到固定时刻，得到的是一个静态定格 —— 它对得上位置和朝向，看不出来的是节奏和手感。用法：Inspector 里右键 WeaponBlade 组件标题 → "预览挥砍风迹"。改完 Slash Offset / Euler / Scale 再点一次，旧的那发会被自动替换。</summary>
    [ContextMenu("预览挥砍风迹")]
    private void PreviewSlash()
    {
        if (slashFx == null)
        {
            Debug.LogWarning("[刀] 还没配 Slash Fx", this);
            return;
        }

        if (slashPreview != null)
        {
            if (Application.isPlaying) Destroy(slashPreview);
            else DestroyImmediate(slashPreview);
        }

        HitWindow w = GetPreviewWindow();
        ResolveSlashPose(w, out Vector3 pos, out Quaternion rot, out Vector3 scale);

        slashPreview = Instantiate(slashFx);
        slashPreview.name = "~风迹预览（临时）";

        slashPreview.hideFlags = HideFlags.DontSave;

        slashPreview.transform.SetPositionAndRotation(pos, rot);
        slashPreview.transform.localScale = scale;

        foreach (ParticleSystem ps in slashPreview.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Simulate(PreviewTime, true, true);
        }

        Selection.activeGameObject = slashPreview;
    }
#endif

    /// <summary>选中刀时画出风迹的锚点和朝向。青色 = 风迹的正前方，黄色 = 风迹的上方。这两个轴跟着 Slash Euler 一起转，调到"青色大致顺着挥砍方向"就基本对位了，不用反复预览。</summary>
    private void OnDrawGizmosSelected()
    {
        HitWindow w = GetPreviewWindow();
        ResolveSlashPose(w, out Vector3 pos, out Quaternion rot, out Vector3 scale);

        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
        Gizmos.DrawWireSphere(pos, 0.08f * Mathf.Max(0.2f, scale.z));

        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(pos, rot * Vector3.forward * 0.6f * Mathf.Max(0.2f, scale.z));

        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(pos, rot * Vector3.up * 0.4f * Mathf.Max(0.2f, scale.z));
    }

    #endregion

    #region SweepDetect：在上一帧姿态与这一帧姿态之间补采样点

    /// <summary>跨帧扫掠判定，解决漏刀。只在"这一帧落在某个窗口里"时被调用。为什么不能只查当前位置：一刀挥出去，刀的旋转不是连续的 —— 游戏按帧跑，这一帧刀在 A 点，下一帧已经到 B 点，A 和 B 之间那几十厘米是"谁也看不见"的真空。敌人正好站在这段里就永远打不到，表现是"明明砍过去了却没掉血"，而且换个站位又能打到，极难复现。做法：按"这一帧转了多少度"在上一帧姿态和这一帧姿态之间插值补采样点。每次采样都往同一个 hitSet 里加，重复命中的去重交给 HashSet，不需要额外判断。（参数 w：当前正在生效的判定窗口，提供伤害数值与日志用的名字；hitSet：这个窗口的命中记录，用于去重（同一目标只扣一次血）。）</summary>
    private void SweepDetect(HitWindow w, HashSet<Health> hitSet)
    {
        Vector3 axis = bladeAxis.normalized;

        if (!hasLastPose)
        {
            QueryCapsule(transform.position, transform.rotation, axis, w, hitSet);
            return;
        }

        float angle = Quaternion.Angle(lastRot, transform.rotation);   // 两帧之间转过的角度（度）
        int steps = Mathf.Clamp(Mathf.CeilToInt(angle / 8f), 1, 6);    // 至少 1 步、最多 6 步

        for (int s = 1; s <= steps; s++)
        {
            float k = (float)s / steps;                                 // 0~1 的插值进度
            Vector3 pos = Vector3.Lerp(lastPos, transform.position, k);
            Quaternion rot = Quaternion.Slerp(lastRot, transform.rotation, k);
            QueryCapsule(pos, rot, axis, w, hitSet);
        }
    }

    #endregion

    #region QueryCapsule：在指定姿态下查一次胶囊并结算伤害

    /// <summary>在指定姿态下查一次胶囊，把扫到的 Health 结算掉。单独抽出来是因为扫掠要按不同姿态调用它好几次，而结算逻辑只该有一份。（参数 pos：胶囊起点（刀根）的世界坐标；rot：刀在这一采样时刻的世界旋转，用来把 axis 转到世界方向；axis：已经归一化的刀身本地朝向；w：当前窗口，提供伤害数值；hitSet：本窗口的命中记录，已存在则跳过（去重）。）</summary>
    private void QueryCapsule(Vector3 pos, Quaternion rot, Vector3 axis, HitWindow w, HashSet<Health> hitSet)
    {
        Vector3 p0 = pos;                                   // 胶囊球心 1：刀根
        Vector3 p1 = p0 + (rot * axis) * bladeLength;       // 胶囊球心 2：刀尖

        int count = Physics.OverlapCapsuleNonAlloc(p0, p1, radius, buffer, enemyMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Health hp = buffer[i].GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            if (!hitSet.Add(hp)) continue;

            DamageInfo info = new DamageInfo(w.damage, critRate, critMultiplier, damageType,
                transform.root.gameObject, w.poiseDamage, w.canBeParried, w.rageGain);
            if (!hp.TryTakeDamage(info)) continue;
            GainEnergyOnHit(w);
            PlayerController owner = transform.root.GetComponent<PlayerController>();
            PlayerAttackDefinition.SegmentAudio audio = owner != null && owner.NormalAttackDefinition != null
                ? owner.NormalAttackDefinition.GetSegmentAudio(w.clip) : null;
            if (audio != null)
                CombatAudio.PlayDelayed(audio.hitSfx, (p0 + p1) * 0.5f, audio.hitSfxDelay);

            PlayHit(buffer[i], (p0 + p1) * 0.5f, w);

            if (logHits) LogHit($"[刀] {w.clip} {w.start:F2}~{w.end:F2} 命中 {hp.name}", hp);
        }
    }

    #endregion

    #region PlayHit：在命中表面生成火花

    /// <summary>在"碰撞体上离刀身最近的点"生成一发命中火花。为什么不用敌人 transform.position：那是身体中心，火花会从体内爆出来，看着像"没砍到却在原地炸了"。而 OverlapCapsule 只给碰撞体、不给命中点，所以要用 ClosestPoint 反算一个贴面点。（参数 col：被打中的碰撞体。同一个敌人可能有身体、头、武器好几个；bladeMid：刀身中点的世界坐标，作为"离刀最近"的参考点。）</summary>
    private void PlayHit(Collider col, Vector3 bladeMid, HitWindow w)
    {
        if (hitFx == null || col == null) return;

        Vector3 surface = col.ClosestPoint(bladeMid);
        Vector3 dir = surface - bladeMid;

        if (dir.sqrMagnitude < 1e-4f) dir = transform.forward;

        VfxPool.PlayAt(hitFx, surface, Quaternion.LookRotation(dir), w.hitFxPose);
    }

    #endregion

    #region GetWindowEnd：告诉状态类"这一段什么时候打完"

    /// <summary>返回指定动画段所有窗口里最晚的结束时刻，供状态类判断"判定是否已经结束"。窗口表只在这个文件里配，所以"这一段什么时候打完"也必须由这里回答 —— 状态类不许自己复制一份数字，两边各写一个 0.38 迟早会对不上。（参数 clip：要查询的动画状态名。）</summary>
    public float GetWindowEnd(string clip)
    {
        float end = -1f;
        for (int i = 0; i < ActiveWindows.Count; i++)
        {
            if (ActiveWindows[i].clip == clip && ActiveWindows[i].end > end) end = ActiveWindows[i].end;
        }
        return end >= 0f ? end : 1f;
    }

    #endregion

    #region 只读属性：收刀追击的时间锚点

    /// <summary>收刀伤害的承诺延迟（秒）。0.1 表示判定结束后还有 0.1 秒可以反悔（被打断则取消）。</summary>
    public float FinisherDelay => finisherDelay;

    /// <summary>收刀动作落到几成时才真正掉血。这是视觉锚点，和上面的"承诺点"是两回事。
    /// <para>有外部覆盖（<see cref="SetFinisherAt"/>）时返回覆盖值 —— 攻击数据资产里也有一份同名数据，
    /// 那样"这套招式什么时候收刀"就跟招式走，而不是跟刀走。</para>
    /// </summary>
    public float FinisherAt => overrideFinisherAt > 0f ? overrideFinisherAt : finisherAt;

    /// <summary>刀上配置的收刀追击伤害（Inspector 里那份）。没有攻击数据资产时由它兜底。</summary>
    public float FinisherDamage => finisherDamage;

    /// <summary>用攻击数据资产里的值临时覆盖 <see cref="FinisherAt"/>。
    /// <param name="value">新的收刀锚点（归一化时间 0~1）；传 0 或负数表示撤销覆盖、回到 Inspector 里的值。</param>
    /// </summary>
    public void SetFinisherAt(float value) => overrideFinisherAt = value > 0f ? value : 0f;

    /// <summary>外部覆盖的收刀锚点，0 表示没有覆盖。</summary>
    private float overrideFinisherAt;

    #endregion

    #region ApplyFinisher：对这一段已命中的目标补一次伤害

    /// <summary>用刀上 Inspector 里那份 <c>finisherDamage</c> 结算收刀追击。没有攻击数据资产时的老路径。
    /// <para>由连招执行器在"这一段该结算收刀伤害"的那一帧调用一次，对本段已经打中过的目标再补一次伤害。
    /// 为什么按 clip 汇总、而不是记一个"上一刀打到谁"：一段动画可能填了好几个窗口（同一段里连挥两刀），
    /// 每个窗口各有一份 hitSet。收刀时要把这段的所有窗口并起来，同一个敌人被两个窗口都扫过也只补一下。</para>
    /// <para>为什么不在这里判断"是不是第三段"："哪一段算收尾"是连招规则，属于持有者的数据；刀只回答"这一段我打中过谁"。</para>
    /// <param name="clip">要结算的动画状态名。</param>
    /// </summary>
    public int ApplyFinisher(string clip) => ApplyFinisher(clip, finisherDamage);

    /// <summary>同上，但伤害值由外部传入（攻击数据资产按段给值）。
    /// <para>为什么用重载而不是把 <c>finisherDamage</c> 改成 public 让人外面去改：改字段是"有状态"的写法，
    /// 谁先谁后就影响结果；传参是"无状态"的，结算这一下用多少伤害清清楚楚。</para>
    /// <param name="clip">要结算的动画状态名。</param>
    /// <param name="damage">这一次收刀追击的伤害值；&lt;= 0 表示不结算。</param>
    /// </summary>
    public int ApplyFinisher(string clip, float damage)
    {
        if (damage <= 0f) return 0;        // 数值填 0 = 关掉这个功能
        if (hitSets == null || hitSets.Length == 0) return 0;

        finisherBuffer.Clear();
        finisherParryableBuffer.Clear();
        for (int i = 0; i < ActiveWindows.Count; i++)
        {
            if (ActiveWindows[i].clip != clip) continue;
            foreach (Health hp in hitSets[i])
            {
                finisherBuffer.Add(hp);
                if (ActiveWindows[i].canBeParried) finisherParryableBuffer.Add(hp);
            }
        }

        int dealt = 0;
        foreach (Health hp in finisherBuffer)
        {
            if (hp == null || hp.IsDead) continue;

            if (!hp.TryTakeDamage(new DamageInfo(damage, critRate, critMultiplier, damageType,
                transform.root.gameObject, 0f, finisherParryableBuffer.Contains(hp)))) continue;
            PlayerController owner = transform.root.GetComponent<PlayerController>();
            if (owner != null && owner.NormalAttackDefinition != null)
                CombatAudio.PlayDelayed(owner.NormalAttackDefinition.FinisherSfx, hp.transform.position,
                    owner.NormalAttackDefinition.FinisherSfxDelay);
            if (playerEnergy != null) playerEnergy.Add(0f);
            dealt++;
        }

        finisherBuffer.Clear();
        finisherParryableBuffer.Clear();

        if (logHits && dealt > 0)
            LogHit($"[刀] {clip} 收刀追击：{dealt} 个目标 × {damage}", this);

        return dealt;
    }

    /// <summary>普通攻击命中回能：每结算一次伤害给玩家加一次能量。
    /// <para>为什么挂在刀上而不是在 <see cref="Health"/> 里统一发：只有"刀砍中"才算普攻回能，
    /// 技能、法球、大招的伤害都不该回能；结算点放在刀上，语义才分得清。</para></summary>
    private static void LogHit(string message, UnityEngine.Object context)
    {
        Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, context, "{0}", message);
    }

    private void GainEnergyOnHit(HitWindow window)
    {
        if (!energySearched)
        {
            energySearched = true;
            playerEnergy = transform.root.GetComponent<PlayerEnergy>();
        }

        if (playerEnergy != null && window != null) playerEnergy.Add(window.energyGain);
    }

    #endregion

    #region OnDisable：刀被收起时清掉残留状态

    /// <summary>刀被 SetActive(false) 收起时清空状态。不清的话，残留的 lastT 和命中记录会在下次显示的瞬间触发一次莫名其妙的判定。</summary>
    private void OnDisable()
    {
        lastClip = null;
        lastT = -1f;
        hasLastPose = false;
        ClearHitSets();

        // [攻击数据] 顺带把外部窗口表也放掉：下一套招式如果没配窗口，
        // 会继续沿用上一套的表 —— 那种"打到了但伤害不对"极难查。
        ClearWindows();
    }

    #endregion

    #region OnDrawGizmos：把判定胶囊画成红线

    /// <summary>在 Scene 视图里画出判定胶囊，方便对着动画调窗口。不选中这把刀时也会画，因为调窗口时是"播着动画盯 Scene"。淡红 = 当前不在判定窗口内；亮红 = 这一帧正在判定，能打到人。</summary>
    private void OnDrawGizmos()
    {
        Vector3 p0 = transform.position;
        Vector3 p1 = p0 + transform.TransformDirection(bladeAxis.normalized) * bladeLength;

        bool active = Application.isPlaying && IsActiveAt(lastClip, lastT);
        Gizmos.color = active ? Color.red : new Color(1f, 0f, 0f, 0.25f);

        Gizmos.DrawWireSphere(p0, radius);
        Gizmos.DrawWireSphere(p1, radius);

        Vector3 dir = p1 - p0;
        if (dir.sqrMagnitude < 1e-6f) return;   // 长度为 0 时没法算方向，直接不画

        Vector3 norm = dir.normalized;
        Vector3 side = Vector3.Cross(norm, Vector3.up);
        if (side.sqrMagnitude < 1e-6f) side = Vector3.right;   // 刀正好竖直时 up 平行，换一个基准
        side = side.normalized * radius;
        Vector3 up = Vector3.Cross(norm, side.normalized).normalized * radius;

        Gizmos.DrawLine(p0 + side, p1 + side);
        Gizmos.DrawLine(p0 - side, p1 - side);
        Gizmos.DrawLine(p0 + up, p1 + up);
        Gizmos.DrawLine(p0 - up, p1 - up);
    }

    #endregion

    #region IsActiveAt：查询某个动画段在某个时刻是否处于判定中

    /// <summary>判断"某段动画播到某个归一化时间时，是否落在该段的某个窗口内"。运行时只用于 Gizmos 变色，不参与真正的判定。（参数 clip：要查询的动画状态名，为 null 时直接返回 false；t：该状态的归一化时间 0~1。）</summary>
    private bool IsActiveAt(string clip, float t)
    {
        if (clip == null) return false;
        for (int i = 0; i < ActiveWindows.Count; i++)
        {
            HitWindow w = ActiveWindows[i];
            if (w.clip == clip && t >= w.start && t <= w.end) return true;
        }
        return false;
    }

    #endregion

    /// <summary>刀身朝向哪个本地轴（在刀的本地坐标系下）。 方向不对（胶囊横着插在刀身上）就换成 Vector3.forward ： 选中刀看 Scene 里的红线，一条线要顺着刀身从刀镡到刀尖。</summary>
    [Header("判定形状")]
    [Tooltip("刀身朝向哪个本地轴（在刀的本地坐标系下）。 方向不对（胶囊横着插在刀身上）就换成 Vector3.forward ： 选中刀看 Scene 里的红线，一条线要顺着刀身从刀镡到刀尖。")]
    [SerializeField] private Vector3 bladeAxis;
    /// <summary>刀根到刀尖的长度（米）。胶囊的两个球心就撑开这么远。</summary>
    [Tooltip("刀根到刀尖的长度（米）。胶囊的两个球心就撑开这么远。")]
    [SerializeField] private float bladeLength = 0.9f;   // 刀根到刀尖
    /// <summary>暴击倍率，透传到。2 表示暴击时伤害翻倍。</summary>
    [Tooltip("暴击倍率，透传到 。2 表示暴击时伤害翻倍。")]
    [SerializeField] private float critMultiplier = 2f;               // 暴击伤害
    /// <summary>暴击率 0~1，透传到。 整把刀共用，不按段位区分。</summary>
    [Header("数值（整把刀共用）")]
    [Tooltip("暴击率 0~1，透传到 。 整把刀共用，不按段位区分。")]
    [Range(0f, 1f)] [SerializeField] private float critRate = 0.2f;   // 暴击率
    /// <summary>这把刀造成的伤害类型，透传到， 受击方据此查找抗性表。</summary>
    [Tooltip("这把刀造成的伤害类型，透传到 ， 受击方据此查找抗性表。")]
    [SerializeField] private DamageType damageType = DamageType.Physical;
    /// <summary>哪些层会被这把刀打到。只勾 Enemy 层。 默认值 ~0 （全部层）会把 Player 自己的 CharacterController 和地面一起扫进来。</summary>
    [Header("谁会被打到")]
    [Tooltip("哪些层会被这把刀打到。只勾 Enemy 层。 默认值 ~0 （全部层）会把 Player 自己的 CharacterController 和地面一起扫进来。")]
    [SerializeField] private LayerMask enemyMask;
    /// <summary>收刀动作播到几成时，伤害才真正落地（视觉锚点）。 太早 = 刀还没甩出去就掉血；太晚 = 收完才掉。对着 Scene 里播的动画调。</summary>
    [Tooltip("第三段收刀动作播到几成时，伤害才真正落地。太早 = 刀还没甩出去就掉血；太晚 = 收完才掉。对着 Scene 里播的动画调")]
    [Range(0f, 1f)]
    [SerializeField] private float finisherAt = 0.7f;
    /// <summary>收刀追击的伤害。只在"最后一段收刀"那一帧结算，且只打这一段已经命中过的目标 —— 空挥不补伤害，所以它更像"补刀"而不是"再放一个 AOE"。填 0 就是关掉。</summary>
    [Header("收刀追击：只有最后一段收刀时才结算")]
    [Tooltip("0 = 关闭。只打已命中过的目标，挥空不补")]
    [SerializeField] private float finisherDamage = 25f;
    /// <summary>有效判定结束后多久，收刀伤害的"承诺"生效。 这段时间内被打断 = 取消（伤害不发）；超过之后再被打断 = 伤害已经脱手，照常结算。</summary>
    [Tooltip("有效判定结束后多久，收刀伤害的承诺生效。这段时间内被打断 = 取消；超过之后再被打断 = 伤害已经脱手，照常结算")]
    [SerializeField] private float finisherDelay = 0.1f;
    /// <summary>命中火花。每打中一个目标生成一发，位置取碰撞体上离刀身最近的表面点。</summary>
    [Tooltip("命中火花。每命中一个目标生成一发")]
    [SerializeField] private GameObject hitFx;
    /// <summary>是否输出命中日志。关掉它不会影响判定，只是不再往 Console 打 [刀] ... 那几行。</summary>
    [Header("调试")]
    [Tooltip("是否输出命中日志。关掉它不会影响判定，只是不再往 Console 打 [刀] ... 那几行。")]
    [SerializeField] private bool logHits = true;
    /// <summary>编辑器预览 / Gizmos 使用窗口表里的第几行。 风迹微调是每行窗口各自一份，预览时必须指明"我在对哪一刀"， 否则预览的永远是第 0 行，你把第 2 行调好了却看不出效果。</summary>
    [Tooltip("预览/Gizmos 用窗口表第几行（0 起）。调哪一段就填哪一段")]
    [SerializeField] private int previewWindowIndex;
    /// <summary>胶囊半径（米），相当于刀身的"粗细"。太细会漏，太粗会隔空打到人。</summary>
    [Tooltip("胶囊半径（米），相当于刀身的＂粗细＂。太细会漏，太粗会隔空打到人。")]
    [SerializeField] private float radius = 0.1f;       // 胶囊粗细
    /// <summary>挥砍风迹的特效预制体。每个判定窗口开始的那一帧播一次。 留空 = 不播，不影响判定。</summary>
    [Header("特效")]
    [Tooltip("挥砍风迹。每个判定窗口开始的那一帧播一次")]
    [SerializeField] private GameObject slashFx;
    /// <summary>风迹缩放的基准值，1 = 预制体原尺寸。 这里只留缩放。位置和旋转是"这一刀"的属性，配在窗口表里 （见 / ）； 缩放则相反 —— 整套连招的风迹通常一起偏大，给一个共同基准、每段再乘倍率更省事。</summary>
    [Tooltip("风迹缩放的基准值。1 = 原尺寸，整套连招一起偏大就调这里")]
    [SerializeField] private float slashScale = 1f;

}
