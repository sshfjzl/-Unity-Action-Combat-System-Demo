using System.Collections.Generic;
using UnityEngine;

/// <summary>一套玩家攻击的全部可调数据。做成 ScriptableObject 而不是写在 <see cref="PlayerController"/> 的序列化字段里，
/// 是因为"有几套攻击"是**内容**而不是**代码结构**：以后加第二套（重击、突进斩、技能）只需要新建一个资产、不改任何脚本。
/// <para><b>和敌人侧的对应关系：</b>敌人有 <c>EnemyAttackDefinition</c>（可释放范围 / 冷却 / 真空期 / 动画段），
/// 玩家这边因为连招结构更复杂（多段、每段有自己的收刀点、每段有自己的判定窗口），单列一个类。
/// 两者刻意不合并成一个"万能攻击定义"：敌人招式按"释放—真空—冷却"推进，玩家招式按"接段—收刀"推进，
/// 强行合并会让两边都出现一堆用不上的字段。</para>
/// <para><b>为什么把判定窗口也放进来：</b>窗口（<see cref="HitWindow"/>）本来就是"这一套攻击参数"的一部分 ——
/// 伤害、命中时机、风迹朝向都跟招式绑死。以前它挂在 <see cref="WeaponBlade"/> 上，一把刀只有一张表，
/// 换招式就得改刀上的数据；现在由这边提供，<see cref="WeaponBlade"/> 只负责"按表执行"。</para>
/// <para>搜索标记：<c>[攻击数据]</c>。</para>
/// </summary>
[CreateAssetMenu(menuName = "Player/Attack Definition", fileName = "PlayerAttack_")]
public class PlayerAttackDefinition : ScriptableObject
{
    [System.Serializable]
    public sealed class SegmentAudio
    {
        [Tooltip("这一段普攻开始播放时的挥砍音效。留空则这一段不播放挥砍音效。")]
        public AudioClip swingSfx;
        [Tooltip("挥砍音效延迟，从这一段动画开始播放时计时。")]
        [Min(0f)] public float swingSfxDelay;
        [Tooltip("这一段普攻实际命中目标时的音效。每个目标每个判定窗口播放一次。")]
        public AudioClip hitSfx;
        [Tooltip("命中音效延迟，从实际伤害结算时计时。")]
        [Min(0f)] public float hitSfxDelay;
    }

    [Header("普通攻击逐段音效")]
    [Tooltip("按 Clips 数组的顺序配置每一段普攻的挥砍音效、命中音效和各自延迟。第 0 项对应 Clips[0]，第 1 项对应 Clips[1]。")]
    [SerializeField] private List<SegmentAudio> segmentAudio = new List<SegmentAudio>();

    [Tooltip("下落攻击起跳/下落开始时的音效。")][SerializeField] private AudioClip plungeSfx;
    [Tooltip("下落攻击音效延迟，从进入下落攻击状态时计时。")][SerializeField, Min(0f)] private float plungeSfxDelay;
    [Tooltip("下落攻击实际命中目标时的音效。")][SerializeField] private AudioClip plungeHitSfx;
    [Tooltip("下落攻击命中音效延迟，从实际伤害结算时计时。")][SerializeField, Min(0f)] private float plungeHitSfxDelay;
    [Tooltip("完美闪避或弹反追击释放时的音效。")][SerializeField] private AudioClip counterSfx;
    [Tooltip("追击音效延迟，从进入追击状态时计时。")][SerializeField, Min(0f)] private float counterSfxDelay;
    [Tooltip("收刀追击实际命中目标时的音效。")][SerializeField] private AudioClip finisherSfx;
    [Tooltip("收刀追击命中音效延迟，从实际伤害结算时计时。")][SerializeField, Min(0f)] private float finisherSfxDelay;
    [Tooltip("完美闪避或弹反追击实际命中目标时的音效。")][SerializeField] private AudioClip counterHitSfx;
    [Tooltip("追击命中音效延迟，从实际伤害结算时计时。")][SerializeField, Min(0f)] private float counterHitSfxDelay;
    [Header("敌人怒气增长")]
    [Tooltip("下落攻击每次对目标实际结算一次伤害时增加的怒气。目标没有 EnemyRage 组件时自动忽略。")][Min(0f)] public float enemyRageGainPerHit;
    [Header("下落攻击（空中左键）")]
    [Tooltip("下劈时的垂直速度（米/秒），触地时结束。")]
    [Min(0.1f)] public float plungeSpeed = 14f;
    [Tooltip("在 Console 记录下落攻击的实际扣血、抵御或未命中情况。")]
    public bool logPlungeHits;
    [Tooltip("落地时对每个目标造成一次的基础伤害。")]
    [Min(0f)] public float plungeDamage = 30f;
    [Tooltip("下落攻击每命中一个目标恢复的能量。")][Min(0f)] public float plungeEnergyGain = 0f;
    [Tooltip("下落攻击命中造成的韧性伤害。0 时按伤害的 25% 计算。")][Min(0f)] public float plungePoiseDamage;
    [Tooltip("以落地脚下为球心的伤害半径（米），独立于特效大小。")]
    [Min(0.1f)] public float plungeRadius = 2.5f;
    [Tooltip("落地后保持 AttackLand 动画、不能移动或出招的秒数。")]
    [Min(0f)] public float plungeRecovery = 0.35f;
    [Tooltip("落地冲击特效预制体，留空仍然结算伤害。")]
    public GameObject plungeFx;
    [Tooltip("从实际落地点按玩家朝向偏移（米），X 向右、Y 向上、Z 向前。只移动特效。")]
    public Vector3 plungeFxOffset;
    [Tooltip("下落攻击特效相对玩家朝向的旋转（度）。")]
    public Vector3 plungeFxEuler;
    [Tooltip("落地特效的本地 X、Y、Z 缩放。")]
    public Vector3 plungeFxScale = Vector3.one;
    [Tooltip("选中玩家时在 Scene 中预览下落攻击半径。")]
    public bool showPlungePreview = true;

    [Header("完美闪避追击")]
    [Tooltip("翻滚后左键追击的定点特效。")]
    [SerializeField] private GameObject counterRune;
    [Tooltip("追击符文以目标脚下为原点，按玩家朝向偏移。旋转从世界坐标的零角度开始。")]
    public FxPose counterRunePose = new FxPose { distance = 0f };
    [Tooltip("完美闪避或弹反成功后，左键追击引爆符文时对范围内每个目标造成的基础伤害。")]
    [Min(0f)] [SerializeField] private float counterDamage = 35f;
    [Tooltip("完美闪避或弹反追击每命中一个目标恢复的能量。")][Min(0f)] [SerializeField] private float counterEnergyGain = 0f;
    public float PlungeEnergyGain => plungeEnergyGain;
    public float CounterEnergyGain => counterEnergyGain;
    [Tooltip("完美闪避或弹反追击造成的韧性伤害。0 时按伤害的 25% 计算。")][Min(0f)] [SerializeField] private float counterPoiseDamage;
    public float PlungePoiseDamage => plungePoiseDamage;
    public float CounterPoiseDamage => counterPoiseDamage;
    public float CounterDamage => counterDamage;
    public GameObject CounterRune => counterRune;

    // [攻击数据] 招式名。只用于 Inspector 里辨认和日志，不参与任何逻辑。
    [Header("基本信息")]
    [Tooltip("招式名，只用于辨认和日志，不参与逻辑。")]
    [SerializeField] private string attackName = "普通攻击";

    // [攻击数据] 连招段名，必须和 Animator Controller 里的状态名一字不差。
    [Header("连招：段名与节奏")]
    [Tooltip("每段的动画状态名，顺序即出招顺序，必须和 Animator 里的 state 名完全一致。")]
    [SerializeField] private string[] clips = { "Attack1", "Attack2", "Attack3" };

    // [攻击数据] 最早能接下一段的进度。比它早按的点击进缓冲，到点再生效。
    [Tooltip("最早能接下一段的归一化时间（0~1）。比它早按下的点击不会被丢弃，而是进缓冲，到点再生效。")]
    [Range(0f, 1f)]
    [SerializeField] private float comboNextAt = 0.33f;

    // [攻击数据] 每段的收刀点，与 clips 一一对应、长度必须相同。
    [Tooltip("每段的收刀点（归一化时间 0~1）：超过这个时刻就不能再往后接下一段。与动画名一一对应，长度必须一致。最后一段填 1.1 表示永不追加。")]
    [SerializeField] private float[] comboSheathAt = { 0.66f, 0.65f, 1.1f };

    // [攻击数据] 最后一段的收刀伤害触发点（归一化时间）。0 = 关掉收刀伤害。
    [Tooltip("收刀追击伤害的触发点（归一化时间 0~1）：这一段播到这个进度时结算。0 表示不产生收刀伤害。")]
    [Range(0f, 1f)]
    [SerializeField] private float finisherAt = 0.8f;

    // [攻击数据] 每一段是否带收刀追击伤害，与 clips 一一对应。
    [Header("收刀：逐段开关与伤害")]
    [Tooltip("每一段结束时是否产生收刀追击伤害。与动画名一一对应，长度必须一致。默认只有最后一段开。")]
    [SerializeField] private bool[] hasFinisher = { false, false, true };

    // [攻击数据] 每一段的收刀追击伤害值，与 clips 一一对应。0 = 这一段不结算（双保险：开关关了、或数填 0 都不打）。
    [Tooltip("每一段的收刀追击伤害值。与动画名一一对应，长度必须一致。0 表示这一段不结算。")]
    [SerializeField] private float[] finisherDamage = { 0f, 0f, 25f };

    // [攻击数据] 判定窗口表。一行 = 一次挥砍，同一段动画可以填多行。
    [Header("判定窗口：一行 = 一次挥砍")]
    [Tooltip("判定窗口表。同一段动画可以填多行（连着挥三刀的动画就是三个窗口）。由 WeaponBlade 按表执行，这边只提供数据。")]
    [SerializeField] private List<HitWindow> windows = new List<HitWindow>();

    /// <summary>招式名，仅用于辨认与日志。</summary>
    public string AttackName => string.IsNullOrEmpty(attackName) ? name : attackName;
    public SegmentAudio GetSegmentAudio(int segment)
    {
        if (segmentAudio == null || segment < 0 || segment >= segmentAudio.Count) return null;
        return segmentAudio[segment];
    }

    public SegmentAudio GetSegmentAudio(string clip)
    {
        if (clips == null || string.IsNullOrEmpty(clip)) return null;
        for (int i = 0; i < clips.Length; i++)
            if (clips[i] == clip) return GetSegmentAudio(i);
        return null;
    }

    public AudioClip PlungeSfx => plungeSfx;
    public float PlungeSfxDelay => Mathf.Max(0f, plungeSfxDelay);
    public AudioClip PlungeHitSfx => plungeHitSfx;
    public float PlungeHitSfxDelay => Mathf.Max(0f, plungeHitSfxDelay);
    public AudioClip CounterSfx => counterSfx;
    public float CounterSfxDelay => Mathf.Max(0f, counterSfxDelay);
    public AudioClip FinisherSfx => finisherSfx;
    public float FinisherSfxDelay => Mathf.Max(0f, finisherSfxDelay);
    public AudioClip CounterHitSfx => counterHitSfx;
    public float CounterHitSfxDelay => Mathf.Max(0f, counterHitSfxDelay);

    /// <summary>连招各段的 Animator 状态名。</summary>
    public string[] Clips => clips;

    /// <summary>最早能接下一段的归一化时间。</summary>
    public float ComboNextAt => comboNextAt;

    /// <summary>各段的收刀点（归一化时间）。</summary>
    public float[] ComboSheathAt => comboSheathAt;

    /// <summary>最后一段收刀伤害的触发点（归一化时间）。0 = 关闭。</summary>
    public float FinisherAt => finisherAt;

    /// <summary>逐段的"是否带收刀追击伤害"开关，与 <see cref="Clips"/> 一一对应。</summary>
    public bool[] HasFinisherFlags => hasFinisher;

    /// <summary>问"这一段有没有收刀追击伤害"。
    /// <para>三种情况要分开处理，否则会打出莫名其妙的伤害或漏掉伤害：</para>
    /// <para>① 没配开关（数组为空）：按老规则回退成"只有最后一段有"；</para>
    /// <para>② 下标越界（开关数组比 clips 短）：返回 false，宁可没伤害也不要越界异常；</para>
    /// <para>③ 正常：读数组。</para>
    /// <param name="segment">段下标，从 0 开始，对应 <see cref="Clips"/>。</param>
    /// </summary>
    public bool HasFinisher(int segment)
    {
        if (hasFinisher == null || hasFinisher.Length == 0) return segment == SegmentCount - 1;
        if (segment < 0 || segment >= hasFinisher.Length) return false;
        return hasFinisher[segment];
    }

    /// <summary>问"这一段收刀追击打多少伤害"。0 表示不打 —— 开关开着但数值填 0 时，以数值为准（不结算）。
    /// <para>同样的三种情况：数组为空按老规则给最后一段、越界返回 0、正常读表。</para>
    /// <param name="segment">段下标，从 0 开始，对应 <see cref="Clips"/>。</param>
    /// </summary>
    public float GetFinisherDamage(int segment)
    {
        if (finisherDamage == null || finisherDamage.Length == 0) return 0f;
        if (segment < 0 || segment >= finisherDamage.Length) return 0f;
        return finisherDamage[segment];
    }

    /// <summary>判定窗口表。可能为空列表 —— 表示这套招式只播动画、不产生伤害（用来先验证动作接不接得上）。</summary>
    public List<HitWindow> Windows => windows;

    /// <summary>这份数据能不能直接用：至少有一段动画名。空资产的 Clips 为 null，直接索引会炸。</summary>
    public bool IsValid => clips != null && clips.Length > 0;

    /// <summary>段数。连招推进用 <c>combo &lt; 段数 - 1</c> 判断还能不能接下一段。</summary>
    public int SegmentCount => clips == null ? 0 : clips.Length;

    /// <summary>编辑器里改动时立即把两个数组的长度对齐，避免运行时 <c>ComboSheathAt[combo]</c> 越界。
    /// <para>为什么在资产上校验而不是在 <see cref="PlayerController"/> 上：数据在资产里，校验就该跟着数据走。
    /// 长度不一致是"只在打到那一段时才炸"的错误，等到运行时才发现极难定位。</para>
    /// </summary>
    private void OnValidate()
    {
        if (clips == null || clips.Length == 0)
        {
            clips = new[] { "Attack1" };
        }

        // 两个陪跑数组都以 clips 为准对齐：
        // comboSheathAt 短了补 1f（永不收刀），hasFinisher 短了补"只有最后一段开"（和旧行为一致）。
        // 这里不用"长度一致就提前 return"的写法：两个数组各自都可能不一致，分开判断反而更容易漏。
        float[] padded = new float[clips.Length];
        bool[] flags = new bool[clips.Length];
        float[] damages = new float[clips.Length];
        bool sheathChanged = comboSheathAt == null || comboSheathAt.Length != clips.Length;
        bool flagsChanged = hasFinisher == null || hasFinisher.Length != clips.Length;
        bool damageChanged = finisherDamage == null || finisherDamage.Length != clips.Length;

        for (int i = 0; i < clips.Length; i++)
        {
            padded[i] = comboSheathAt != null && i < comboSheathAt.Length ? comboSheathAt[i] : 1f;
            flags[i] = hasFinisher != null && i < hasFinisher.Length ? hasFinisher[i] : i == clips.Length - 1;
            // 补位规则：最后一段补 25（旧行为），其余补 0（不打）。
            damages[i] = finisherDamage != null && i < finisherDamage.Length ? finisherDamage[i] : (i == clips.Length - 1 ? 25f : 0f);
        }

        // 只在真的不一致时才赋值，避免每次 OnValidate 都产生新数组、把 Inspector 的展开状态刷掉。
        if (sheathChanged) comboSheathAt = padded;
        if (flagsChanged) hasFinisher = flags;
        if (damageChanged) finisherDamage = damages;

        if (segmentAudio == null) segmentAudio = new List<SegmentAudio>();
        while (segmentAudio.Count < clips.Length) segmentAudio.Add(new SegmentAudio());
        while (segmentAudio.Count > clips.Length) segmentAudio.RemoveAt(segmentAudio.Count - 1);
    }
}
