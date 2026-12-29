using UnityEngine;

/// <summary>原地施法类技能的数据资产：播一段动作，从起手后的某个时刻开始对一片区域反复结算伤害。
/// <para>技能名、音效、冷却、霸体窗口、判定形状、目标层、伤害类型这些"所有技能都一样"的部分在
/// <see cref="SkillDefinitionBase"/> 里；这里只放"原地施法"特有的东西：动画名、出伤时间、定格、特效、蓝耗、伤害。</para>
/// </summary>
[CreateAssetMenu(menuName = "Player/Skill Definition", fileName = "Skill_")]
public class SkillDefinition : SkillDefinitionBase
{
    [Header("动画与生效")]
    [Tooltip("施法时播放的 Animator 状态名，必须和 Controller 里的 state 一字不差")]
    [SerializeField] private string animatorStateName = "Skill1";

    [Tooltip("从起手到开始判定伤害的秒数。独立于前摇时间。")]
    [Min(0f)] [SerializeField] private float damageDelay = 0.3f;

    [Header("定格（归一化时间 0~1）")]
    [Tooltip("定格点：动作播到这个进度就把 Animator.speed 设成 0 停住（归一化时间 0~1）")]
    [Range(0f, 1f)] [SerializeField] private float loopEnd = 0.6f;

    [Tooltip("定格时长（秒）。整段只定格这一次：播到 loopEnd 时把 Animator.speed 设成 0，停这么久再恢复。\n" +
             "这是把动作拉长的做法：不拽播放头，所以不会抽搐；但它不重复循环段，只是把这一个姿势多停一会儿。\n" +
             "0 = 不定格")]
    [Min(0f)] [SerializeField] private float loopHold = 0.25f;

    [Tooltip("循环时是否每圈都重新结算伤害窗口。\n" +
             "关（默认）：循环只用来把动作拉长，伤害与特效只在第一遍出一次。\n" +
             "开：定格结束后，剩下的动作会再结算一遍窗口。")]
    [SerializeField] private bool hitEachLoop;

    [Header("特效")]
    [Tooltip("每一次伤害窗口生效时播的特效（可空）。默认循环不重播，勾了 Hit Each Loop 才会每圈一次")]
    [SerializeField] private GameObject fxPrefab;

    [Tooltip("上面那个特效的摆放：往前推多远、再往哪偏、转多少度、多大")]
    [SerializeField] private FxPose fxPose;

    [Header("代价")]
    [Tooltip("蓝耗，0 = 不消耗")]
    [SerializeField] private float manaCost;

    [Header("伤害")]
    [Tooltip("每次有效命中的基础伤害。持续命中的频率由 Hit Interval 控制。")]
    [SerializeField] private float damage = 30f;
    [Tooltip("每次命中造成的韧性伤害。0 时按伤害的 25% 计算。")]
    [SerializeField, Min(0f)] private float poiseDamage;

    [Tooltip("同一目标两次伤害的最小间隔（秒）。技能生效期间每帧都会尝试结算，靠这个间隔控制频率")]
    [SerializeField] private float hitInterval = 0.5f;

    #region 只读访问器

    public float LoopEnd => loopEnd;

    /// <summary>每一圈在循环段终点定格多久（秒）。用 speed = 0 停住，不拽播放头。</summary>
    public float LoopHold => Mathf.Max(0f, loopHold);

    /// <summary>循环时是否每圈都重新结算伤害窗口。false = 循环只拉长动作，伤害/特效只出一次。</summary>
    public bool HitEachLoop => hitEachLoop;
    public GameObject FxPrefab => fxPrefab;

    /// <summary>技能特效的摆放参数（位置偏移 / 旋转 / 大小）。</summary>
    public FxPose FxPose => fxPose;
    public float ManaCost => manaCost;
    public float Damage => damage;
    public float PoiseDamage => poiseDamage;

    /// <summary>同一目标两次命中的最小间隔（秒）。防止每帧结算把同一只怪打成筛子。</summary>
    public float HitInterval => Mathf.Max(0.01f, hitInterval);

    /// <summary>起手后多少秒开始造成伤害（真实秒数）。</summary>
    public float DamageDelay => Mathf.Max(0f, damageDelay);

    /// <summary>要播的 Animator 状态名。</summary>
    public override string AnimatorStateName => animatorStateName;

    #endregion

    /// <summary>Inspector 里改值时夹到合法范围（写反了时间线会乱）。</summary>
    private void OnValidate()
    {
        loopEnd = Mathf.Clamp01(loopEnd);
    }
}
