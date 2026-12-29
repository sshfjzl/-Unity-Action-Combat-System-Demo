using UnityEngine;
using UnityEngine.Serialization;

/// <summary>一种攻击方式的数据。策划改数值只动这个资产，代码一行不用碰。现有四段连招（Attack1~4）算「一种」攻击方式，不是四种：它们共用这个资产的 CD 和真空倍率，一次必须四段全打出去才算一次攻击结束。以后要加「冲锋」「火球」「瞬移」，就是再建一个这样的资产，填不同的 castRange / cooldown / clips，然后拖进 Loadout。行为树那边什么都不用改。法球打多大、飞多快、打多少血，仍然在法球预制体上调（不属于"这一招"）。</summary>
public enum EnemyAttackStyle
{
    Basic,
    Fan,
    Rain,
    DashAttack,
    PulseWave,
    ArcaneSlam,
}

[CreateAssetMenu(menuName = "Enemy/Attack Definition", fileName = "Attack_")]
public class EnemyAttackDefinition : ScriptableObject
{
    [Header("攻击音效")]
    [Tooltip("敌人开始释放本招时播放的音效。")][SerializeField] public AudioClip castSfx;
    [Tooltip("敌人释放音效延迟，从该段动作开始播放时计时。")][SerializeField, Min(0f)] public float castSfxDelay;
    [Tooltip("敌人本招实际命中目标时播放的音效。多段技能每次命中都可播放。")][SerializeField] public AudioClip hitSfx;
    [Tooltip("敌人命中音效延迟，从实际伤害结算时计时。")][SerializeField, Min(0f)] public float hitSfxDelay;
    /// <summary>招式名，Inspector 里用来区分同一条配置。</summary>
    /// <summary>招式名，Inspector 里用来区分同一条配置。</summary>
    [Header("名字（调试用）")]
    [Tooltip("招式名，Inspector 里用来区分同一条配置。")]
    public string attackName = "普通攻击";

    [Header("招式类型")]
    [Tooltip("决定招式的出手方式、伤害判定和下方显示的专属参数。切换类型会保留原有参数。")]
    public EnemyAttackStyle style = EnemyAttackStyle.Basic;
    [Tooltip("每次命中的基础伤害，乘以 Damage Multiplier 后结算。")]
    [Min(0f)] public float damage = 12f;
    [Tooltip("每次命中的基础伤害倍率。1 保持原值，1.5 增加 50%。")]
    [Min(0.1f)] public float damageMultiplier = 1f;
    [Tooltip("从每段动作开始到出手的时间（秒），同时决定提示圈从红色变为黄色的时长。设为 0 立即出手。")]
    [Min(0f)] public float castWindup = 0.55f;
    [Tooltip("勾选后，敌人在该招前摇期间受到攻击会被弹反，招式中断并损失韧性。")]
    public bool canBeParried = true;
    [Tooltip("每次命中造成的韧性伤害。0 时按最终伤害的 25% 计算。")]
    [Min(0f)] public float poiseDamage;
    [Header("敌人大招")]
    [Tooltip("释放本招所需怒气。仅 PulseWave 作为大招时使用。")][Min(0f)] public float rageCost;
    [Tooltip("本招是否视为敌人大招。勾选后需要怒气达到 Rage Cost 才能释放。")][SerializeField] public bool isUltimate;

    [Header("技能特效")]
    [Tooltip("拖入本招的施法特效预制体。")]
    public GameObject effectPrefab;
    [Tooltip("特效相对敌人的位置、旋转和缩放。使用本地空间，敌人转身时偏移会跟着转。")]
    public FxPose effectPose = new FxPose();

    [Header("法球特效")]
    [Tooltip("杖口闪光，以发射点为原点，沿杖口的本地坐标偏移。")]
    public FxPose muzzleFxPose = new FxPose { distance = 0f };
    [Tooltip("法球外观相对弹道的位置、旋转和缩放，Z 沿飞行方向。不会移动碰撞判定。")]
    public FxPose orbFxPose = new FxPose { distance = 0f };
    [Tooltip("法球爆炸特效，以实际命中点为原点，按世界坐标偏移。")]
    public FxPose explosionFxPose = new FxPose { distance = 0f };

    /// <summary>动作表：一串动画状态名，顺序即出招顺序，全部放完才算一次攻击结束。每一段用哪种弹道由 EnemyController 上的「每段弹道类型」决定： Straight 打出去就失去追踪（之后目标跑掉不影响本次攻击）， Drop 会先追着目标锁定再落下（锁定后必须演完这一段）。</summary>
    /// <summary>动作表：一串动画状态名，顺序即出招顺序，全部放完才算一次攻击结束。每一段用哪种弹道由 EnemyController 上的「每段弹道类型」决定： Straight 打出去就失去追踪（之后目标跑掉不影响本次攻击）， Drop 会先追着目标锁定再落下（锁定后必须演完这一段）。</summary>
    [Header("动作表：一串动作放完才算一次攻击结束")]
    [Tooltip("按顺序播放的 Animator 状态名。")]
    public string[] clips = { "Attack1", "Attack2", "Attack3", "Attack4" };

    /// <summary>可释放范围（米）：目标进入这个距离才允许起手。</summary>
    /// <summary>可释放范围（米）：目标进入这个距离才允许起手。</summary>
    [Header("数值")]
    [Tooltip("可释放范围（米）：目标进入这个距离才允许起手。")]
    public float castRange = 7.5f;

    /// <summary>伤害范围（米），真空脉冲使用前方矩形的长度。</summary>
    [Tooltip("本招的有效距离或伤害区域尺寸（米）。")]
    [Min(0.1f)] public float damageRange = 0.9f;

    [Tooltip("在 Scene 中预览该招的判定范围")]
    public bool showHitPreview = true;
    [Header("扇形三连弹")]
    [Tooltip("两侧法球相对中央法球的偏转角度（度）。两侧伤害为中央法球的 65%。")]
    [Range(0f, 90f)] public float fanHalfAngle = 18f;
    [Tooltip("扇形三连弹单颗法球的碰撞半径（米）")]
    [Min(0.01f)] public float fanRadius = 0.16f;

    [Header("真空脉冲（长度使用 Damage Range）")]
    [Tooltip("从第一震持续施法到最后一震，期间禁止移动、转向、闪避和其他招式。关闭后可脱手。")]
    public bool lockDuringPulse = true;
    [Tooltip("在 Console 显示每震的扣血、未命中与中断原因")]
    public bool logPulseHits = true;
    [Tooltip("真空脉冲矩形判定区的总宽度（米），沿角色本地 X 轴左右各延伸一半。")]
    [Min(0.1f)] public float pulseWidth = 3f;
    [Tooltip("真空脉冲判定区从敌人脚底向上延伸的高度（米）。前方长度由 Damage Range 控制。")]
    [Min(0.1f)] public float pulseHeight = 2.2f;
    [Tooltip("包含出手时的第一次震击。Damage Multiplier 对每次震击生效。")]
    [Min(1)] public int pulseCount = 6;
    [Tooltip("两次震击之间的秒数")]
    [Min(0.01f)] public float pulseInterval = 1f;

    [Header("冷却与间隔")]
    /// <summary>这一招两次可用之间的冷却（秒）。</summary>
    [Tooltip("这一招两次可用之间的冷却（秒）。")]
    public float cooldown = 2f;

    /// <summary>目标跑出 castRange 之后再乘这个倍率才放弃这一段。</summary>
    [Tooltip("放弃招式后的等待时长倍率。实际秒数为 Enemy Controller 的 Total Vacuum 乘以此值。")]
    public float giveUpMultiplier = 1.5f;

    /// <summary>释放成功后真空时长的倍率。</summary>
    [Tooltip("释放成功后真空时长的倍率。")]
    [HideInInspector] public float castSuccessMultiplier = 1f;
}
