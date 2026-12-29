using UnityEngine;

/// <summary>突刺类技能的数据资产：按 R 向前高速冲刺，到一个时间点引爆，之后按段结算多次伤害。
/// <para>动画状态名、音效、冷却、霸体窗口、<b>判定形状（Sphere/Capsule/Box/Cone）</b>、目标层、伤害类型
/// 这些"所有技能都一样"的部分在 <see cref="SkillDefinitionBase"/> 里；
/// 这里只放突刺特有的东西：位移、引爆时间轴、每段伤害值。</para>
/// <para>【时间单位是秒，不是归一化进度】技能那边的窗口用 0~1 的归一化时间，因为要跟动画长度对齐；
/// 突刺这边要配的是"什么时候放 Ground Burst""什么时候引爆""每段伤害间隔多久"，
/// 这些是独立于动画长度的节奏参数 —— 换成归一化反而要多算一次除法，改动画长度时还得重调。</para>
/// <para>【判定和原地技能共用一套】每段伤害都用基类的 Shape/Radius/Range/HitOffset 走
/// <see cref="SkillHitDetector"/>，所以"盒形突刺""扇形突刺"都只是改资产里的一个下拉框。</para>
/// </summary>
[CreateAssetMenu(menuName = "Player/Dash Skill Definition", fileName = "DashSkill_")]
public class DashSkillDefinition : SkillDefinitionBase
{
    [Header("动画")]
    [Tooltip("冲刺时播放的 Animator 状态名，必须和 Controller 里的 state 一字不差")]
    [SerializeField] private string animatorStateName = "Attack2";

    [Header("冲刺")]
    [Tooltip("冲刺持续多少秒")]
    [SerializeField] private float dashTime = 0.35f;

    [Tooltip("冲刺总的水平距离（米）。速度 = 距离 / 时长，会自动算出来")]
    [SerializeField] private float dashDistance = 7f;


    [Tooltip("冲刺拖影特效，可留空")]
    [SerializeField] private GameObject trailFx;

    [Tooltip("拖影的摆放：往前推多远、再往哪偏、转多少度、多大")]
    [SerializeField] private FxPose trailPose;

    [Header("自动索敌")]
    [Tooltip("自动索敌半径（米）。范围内有敌人时，起手先转向最近的那个，再朝它突刺；范围内没有敌人就按当前朝向突刺")]
    [SerializeField] private float autoLockRadius = 8f;

    [Tooltip("自动索敌认哪些层。默认只认 Enemy 层")]
    [SerializeField] private LayerMask autoLockMask = 1 << 6;

    [Header("引爆")]
    [Tooltip("引爆前播的地面爆裂特效（ARPG_White_Ground_Burst）")]
    [SerializeField] private GameObject burstFx;

    [Tooltip("爆裂的摆放：往前推多远、再往哪偏、转多少度、多大")]
    [SerializeField] private FxPose burstPose;

    [Tooltip("从起手到播放 Ground Burst 的秒数")]
    [SerializeField] private float burstAt = 0.45f;

    [Tooltip("从起手到第一段引爆伤害的秒数。独立于前摇时间。")]
    [SerializeField] private float detonateAt = 1f;

    [Tooltip("伤害段数。每段单独算一次伤害，各自的数值在下面填")]
    [SerializeField] private int segmentCount = 4;

    [Tooltip("两段伤害之间的间隔（秒）")]
    [SerializeField] private float segmentInterval = 0.12f;

    [Tooltip("整招基础伤害，按下方各段的相对权重分配，暴击与抗性逐段计算。")]
    [Min(0f)] [SerializeField] private float damage = 57f;
    [Tooltip("每段命中造成的韧性伤害。0 时按该段伤害的 25% 计算。")][Min(0f)] [SerializeField] private float poiseDamage;
    [InspectorName("Segment Weights")]
    [Tooltip("各段的相对权重，总和为 0 时平均分配。")]
    [SerializeField] private float[] segmentDamage = { 10f, 12f, 15f, 20f };

    [Range(0f, 1f)]
    [Tooltip("暴击率，0 = 不暴击")]
    [SerializeField] private float critRate = 0.2f;

    [Tooltip("暴击倍率，只在触发暴击时生效")]
    [SerializeField] private float critMultiplier = 2f;

    #region 只读访问器：状态类只读这些，不直接碰序列化字段

    /// <summary>要播的 Animator 状态名。突刺的时间轴是绝对秒数、没有判定窗口，所以只能自己填。</summary>
    public override string AnimatorStateName => animatorStateName;

    public float DashTime => Mathf.Max(0.01f, dashTime);
    public float DashDistance => Mathf.Max(0f, dashDistance);
    public float PoiseDamage => poiseDamage;


    /// <summary>冲刺速度（米/秒）= 距离 ÷ 时长。</summary>
    public float DashSpeed => DashDistance / DashTime;

    public GameObject TrailFx => trailFx;

    /// <summary>拖影的摆放参数（位置偏移 / 旋转 / 大小）。</summary>
    public FxPose TrailPose => trailPose;

    /// <summary>自动索敌半径（米）。0 表示从不自动转向，永远按当前朝向突刺。</summary>
    public float AutoLockRadius => Mathf.Max(0f, autoLockRadius);

    /// <summary>自动索敌要检查的层。</summary>
    public LayerMask AutoLockMask => autoLockMask;

    public GameObject BurstFx => burstFx;

    /// <summary>地面爆裂的摆放参数（位置偏移 / 旋转 / 大小）。</summary>
    public FxPose BurstPose => burstPose;

    public float BurstAt => Mathf.Max(0f, burstAt);
    public float DetonateAt => Mathf.Max(0f, detonateAt);
    public int SegmentCount => Mathf.Max(1, segmentCount);
    public float SegmentInterval => Mathf.Max(0f, segmentInterval);
    public float CritRate => Mathf.Clamp01(critRate);
    public float CritMultiplier => critMultiplier <= 0f ? 1f : critMultiplier;

    /// <summary>整段演出的理论结尾时刻（最后一段伤害交完之后的时刻，不含特效尾巴）。</summary>
    public float EndTime => DetonateAt + SegmentCount * SegmentInterval;

    /// <summary>取第 index 段的伤害值。索引越界时夹到合法范围，避免数组长度和段数不一致时报错。</summary>
    public float GetSegmentDamage(int index)
    {
        float total = 0f;
        if (segmentDamage != null)
            foreach (float weight in segmentDamage) total += Mathf.Max(0f, weight);
        if (total <= 0f) return damage / SegmentCount;
        return damage * Mathf.Max(0f, segmentDamage[Mathf.Clamp(index, 0, segmentDamage.Length - 1)]) / total;
    }

    #endregion

    /// <summary>Inspector 里改段数时，把伤害数组对齐到同样长度：短了补 0，长了截断。
    /// 为什么要对齐：段数是"打几下"的唯一来源，数组长度不一致会让后几段静默取到上一段的值。</summary>
    private void OnValidate()
    {
        if (segmentCount < 1) segmentCount = 1;

        if (segmentDamage == null || segmentDamage.Length != segmentCount)
        {
            float[] resized = new float[segmentCount];
            if (segmentDamage != null)
            {
                int n = Mathf.Min(segmentDamage.Length, segmentCount);
                for (int i = 0; i < n; i++) resized[i] = segmentDamage[i];
            }
            segmentDamage = resized;
        }
    }
}
