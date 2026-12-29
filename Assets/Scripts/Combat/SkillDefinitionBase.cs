using UnityEngine;
using UnityEngine.Serialization;

/// <summary>一个特效的摆放参数：往前推多远、再往哪偏、转多少度、多大。
/// <para>【为什么做成类型而不是给每个字段各开三个】技能会挂好几个特效（施法光波、拖影、地面爆裂……），
/// 每个都要单独调位置/角度/大小，写成散字段就会变成 fxFooOffset / fxFooEuler / fxFooScale 这样一大串。
/// 收成一个类型之后，谁需要特效就在它旁边放一个 <see cref="FxPose"/> 字段，Inspector 里自动出现折叠组。</para>
/// <para>全部是本地空间：会跟着角色一起转（角色一转身，特效也转到面前去），
/// 这样同一个技能对左对右都能用，不用为了换个朝向重配一遍。</para>
/// </summary>
[System.Serializable]
public class FxPose
{
    [Tooltip("从特效挂点沿本地 Z 轴前推的距离（米），0 表示不前推。")]
    public float distance = 1.5f;

    [Tooltip("在『前推 distance 米』的基础上再叠加的本地偏移（会跟着角色朝向转）。(0,0,0) = 不加偏移")]
    public Vector3 offset = Vector3.zero;

    [Tooltip("在原始朝向上叠加的本地旋转（度）。XYZ 全为 0 时保持原始朝向。")]
    public Vector3 euler = Vector3.zero;

    [Tooltip("特效本地 X、Y、Z 缩放，分别控制宽、高、深度。")]
    public Vector3 scale = Vector3.one;

    public Vector3 Position(Vector3 anchor, Quaternion axes)
        => anchor + axes * (offset + Vector3.forward * distance);

    public Quaternion Rotation(Quaternion basis) => basis * Quaternion.Euler(euler);
}

/// <summary>所有"玩家主动技能数据"的公共底座：技能名、音效、冷却、霸体窗口、判定形状、目标层、伤害类型。
/// <para>派生两个具体类型：<see cref="SkillDefinition"/>（原地施法 + 判定窗口）、
/// <see cref="DashSkillDefinition"/>（位移突刺 + 连续结算）。</para>
/// <para><b>为什么用继承而不是各写各的：</b>这些字段在两种技能里的语义完全一致 ——
/// 冷却都是从"起手那一帧"算、打断窗口都是"前 N 秒可被打断"、抗性都查同一张表，
/// 两个状态类读它们的方式也一模一样。放两份就等于两处 tooltip 各维护一遍，改一处忘一处。</para>
/// <para><b>为什么 abstract：</b>它自己不是一个能用的技能 —— 没有"怎么打"的字段，
/// 单独建一个这样的资产没有任何意义，abstract 顺便也让 Create 菜单只列出两个真正能用的类型。</para>
/// </summary>
public abstract class SkillDefinitionBase : ScriptableObject
{
    [Header("表现")]
    [Tooltip("技能名，只用于显示与日志（Inspector 列表里一眼认出是哪个技能），不影响播放")]
    [SerializeField] private string skillName = "";

    [Tooltip("前摇开始时播放的蓄力音效，可留空。")]
    [FormerlySerializedAs("castSfx")]
    [SerializeField] private AudioClip windupSfx;
    [Tooltip("蓄力音效延迟，从技能开始释放时计时。")]
    [FormerlySerializedAs("castSfxDelay")]
    [SerializeField, Min(0f)] private float windupSfxDelay;
    [Tooltip("前摇结束、技能正式释放时播放的音效，可留空。")]
    [SerializeField] private AudioClip releaseSfx;
    [Tooltip("释放音效延迟，从前摇结束时计时。与伤害延迟、引爆时间独立。")]
    [SerializeField, Min(0f)] private float releaseSfxDelay;
    [Tooltip("技能实际命中时的音效，可留空。多段技能每次实际造成伤害都会播放。")]
    [SerializeField] private AudioClip hitSfx;
    [Tooltip("命中音效延迟多少秒播放，从实际命中结算时计时。")][SerializeField, Min(0f)] private float hitSfxDelay;

    [Header("代价")]
    [Tooltip("冷却秒数，从起手那一帧开始算（不是从结束算）")]
    [SerializeField] private float cooldown = 5f;

    [Header("霸体与打断")]
    [InspectorName("前摇时间（秒） / Cast Windup")]
    [Tooltip("从技能起手开始计算。前摇期间受击可被打断，结束后进入霸体。填 0 表示起手即霸体。此值不改变伤害或引爆时机。")]
    [SerializeField, Min(0f)] private float castWindup = 0.3f;

    [Tooltip("勾选后，前摇受击会触发弹反并损失大量韧性。关闭时前摇仍可被伤害打断。出手后无法被弹反。")]
    [SerializeField] private bool canBeParried = true;

    [Range(0f, 1f)]
    [Tooltip("被打断时返还的冷却比例：1 = 不进 CD，0.8 = 只吃 20% 的 CD，0 = 吃满")]
    [SerializeField] private float interruptCdReturn = 0.8f;

    [Header("判定")]
    [Tooltip("用哪种形状找目标：Sphere 球形 / Capsule 胶囊 / Box 盒形 / Cone 扇形。判定逻辑只有一份，见 SkillHitDetector")]
    [SerializeField] private SkillHitShape shape = SkillHitShape.Sphere;

    [Tooltip("粗细/半径（米）。球形和胶囊使用半径，盒形使用宽度和高度的一半。")]
    [SerializeField] private float radius = 2f;

    [Tooltip("长度/距离（米）。球形=球心到原点的前推距离；胶囊/盒形=沿朝向延伸多长；扇形=半径")]
    [SerializeField] private float range = 8f;

    [Tooltip("判定区域相对角色的偏移（本地空间，会跟着角色朝向转）。(0,1,0) = 脚下往上 1 米；(0,1,3) = 整块往前挪 3 米")]
    [SerializeField] private Vector3 hitOffset = new Vector3(0f, 1f, 0f);

    [Tooltip("是否在 Scene 视图里画这块判定范围。技能多了以后几条线会叠在一起分不清，关掉不想看的那些即可。\n" +
             "只影响编辑器里的预览，不影响实际判定")]
    [SerializeField] private bool showHitPreview = true;

    [Header("目标")]
    [Tooltip("哪些层的物体算敌人，默认 Enemy(6)")]
    [SerializeField] private LayerMask targetMask = 1 << 6;

    [Tooltip("伤害类型，决定去受击方的抗性表里查哪一条")]
    [SerializeField] private DamageType damageType = DamageType.Physical;
    [Tooltip("每次对目标实际结算一次伤害（跳出一次伤害数字）时，玩家恢复的能量。")][SerializeField, Min(0f)] private float energyGainOnHit;

    #region 只读访问器：状态类只读这些，不直接碰序列化字段

    public string SkillName => skillName;
    public AudioClip WindupSfx => windupSfx;
    public float WindupSfxDelay => Mathf.Max(0f, windupSfxDelay);
    public AudioClip ReleaseSfx => releaseSfx;
    public float ReleaseSfxDelay => Mathf.Max(0f, releaseSfxDelay);
    public AudioClip HitSfx => hitSfx;
    public float HitSfxDelay => Mathf.Max(0f, hitSfxDelay);

    /// <summary>要播的 Animator 状态名，由派生类决定从哪来（窗口第一行的 Clip / 自己那个字段）。</summary>
    public abstract string AnimatorStateName { get; }

    /// <summary>冷却秒数。从起手那一帧开始算。</summary>
    public float Cooldown => Mathf.Max(0f, cooldown);


    public float CastWindup => Mathf.Max(0f, castWindup);
    public bool CanBeParried => canBeParried;

    /// <summary>被打断时返还的冷却比例（0~1）。0.8 = 只吃 20% 的 CD。</summary>
    public float InterruptCdReturn => Mathf.Clamp01(interruptCdReturn);

    /// <summary>算作敌人的层。</summary>
    public LayerMask TargetMask => targetMask;

    /// <summary>用哪种形状找目标。</summary>
    public SkillHitShape Shape => shape;

    /// <summary>粗细/半径（米）。</summary>
    public float Radius => radius;

    /// <summary>长度/距离（米）。</summary>
    public float Range => range;

    /// <summary>判定区域相对角色的偏移（本地空间）。
    /// <para>用本地空间而不是世界空间：角色一转身，判定区域要跟着转到面前去，
    /// 否则"往前打"的技能会在背对目标时打到身后。</para></summary>
    public Vector3 HitOffset => hitOffset;

    /// <summary>是否在 Scene 视图里画这块技能的判定范围。只影响预览，不影响判定。</summary>
    public bool ShowHitPreview => showHitPreview;

    /// <summary>伤害类型。</summary>
    public DamageType DamageType => damageType;
    public float EnergyGainOnHit => Mathf.Max(0f, energyGainOnHit);
    [Tooltip("每次对目标实际结算一次伤害（跳出一次伤害数字）时，目标增加的怒气。目标没有 EnemyRage 组件时自动忽略。")][SerializeField, Min(0f)] private float enemyRageGain;
    public float EnemyRageGain => Mathf.Max(0f, enemyRageGain);

    #endregion

    /// <summary>把一组 <see cref="FxPose"/> 解算成特效的世界位姿。所有技能、所有特效都走这一个方法，
    /// 所以"往前推多远 / 往哪偏 / 转多少 / 多大"的规则永远只有一份。
    /// <para>(参数 self：施法者，通常传 controller.transform；
    /// 出参 position / rotation / scale 直接喂给 VfxPool.Play)</para></summary>
    public static void ResolveFxPose(Transform self, FxPose pose, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        if (pose == null)
        {
            position = self.position + self.forward * 1.5f;
            rotation = self.rotation;
            scale = Vector3.one;
            return;
        }

        position = pose.Position(self.position, self.rotation);
        rotation = pose.Rotation(self.rotation);
        scale = pose.scale;
    }



    /// <summary>配置是否够用。基类只要求"能确定要播哪个状态"，派生类可以加更严的条件。</summary>
    public virtual bool IsValid => !string.IsNullOrEmpty(AnimatorStateName);
}
