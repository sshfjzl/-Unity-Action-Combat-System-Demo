using System.Collections.Generic;
using UnityEngine;

/// <summary>法术弹的轨迹模式。</summary>
public enum OrbMode
{
    /// <summary>直线弹：出生时锁死方向，撞到任何阻挡物就炸。</summary>
    Straight,

    /// <summary>天降球：先在头顶水平跟随，到时间后垂直砸下。</summary>
    Drop,
}

/// <summary>法术弹：一个会飞的检测球，撞到东西就原地扩大并结算范围伤害。直线弹用 SphereCast 做扫掠，下坠弹锁定预警圈落点后到地面爆炸。因此预制体上【不要】挂 SphereCollider。生命周期由池管理：OnSpawn 负责把所有可变状态归零， OnDespawn 负责收尾后隐藏。这两处是以后接特效的唯一入口，加 TrailRenderer / ParticleSystem 时只需要往它们里面补几行。 【判定与外观是两套数】：flyRadius / explodeRadius 只管"打到什么"，visualFlyRadius / visualExplodeRadius 只管"看起来多大"。想让判定更宽而不让球变大，改前者；两个值相等时就是"所见即所得"的默认手感。</summary>
[DefaultExecutionOrder(100)] // 先处理本帧的闪避输入，再推进检测球与结算命中。
public class SpellOrb : MonoBehaviour
{
    private static readonly HashSet<SpellOrb> activeOrbs = new HashSet<SpellOrb>();
    private void OnEnable() => activeOrbs.Add(this);
    private DropWarning dropWarning;
    private int warningTerrain;
    private bool hasLanding;
    private Vector3 landing;
    private void Awake()
    {
        int groundMask = LayerMask.GetMask("Ground");
        warningTerrain = (groundMask | hitMask.value) & ~targetLayer.value & ~LayerMask.GetMask("AttackItem", "Enemy");
    }

    private void OnDisable()
    {
        activeOrbs.Remove(this);
        dropWarning?.Hide();
    }

    private void OnDestroy() => dropWarning?.Dispose();

    // 直线弹预测沿途碰撞，下坠弹预测落地时刻和爆炸范围。
    public static bool TryPredictHit(Health player, float window, out Health source)
    {
        source = null;
        if (window <= 0f || player == null) return false;
        float earliest = window;
        bool found = false;
        foreach (SpellOrb orb in activeOrbs)
        {
            if (orb == null || orb.exploded || orb.released || orb.attacker == null) continue;
            bool drop = orb.mode == OrbMode.Drop;
            float speed = drop ? orb.fallSpeed : orb.speed;
            float wait = orb.stage == Stage.Tracking ? Mathf.Max(0f, orb.trackTime - orb.trackTimer) : 0f;
            float horizon = Mathf.Min(earliest, orb.lifeTime - orb.age) - wait;
            if (speed <= 0f || horizon <= 0f) continue;

            Vector3 origin = orb.flightPoint;
            if (orb.stage == Stage.Tracking && orb.target != null)
            {
                origin.x = orb.target.position.x;
                origin.z = orb.target.position.z;
            }
            if (drop)
            {
                Vector3 point = orb.landing;
                if (orb.stage == Stage.Tracking)
                {
                    if (!orb.FindLanding(origin, out RaycastHit floor)) continue;
                    point = floor.point;
                }
                else if (!orb.hasLanding) continue;
                float distance = Mathf.Max(0f, origin.y - point.y);
                if (distance > speed * horizon) continue;
                int count = Physics.OverlapSphereNonAlloc(point, orb.explodeRadius, orb.buffer,
                    orb.targetLayer, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    if (orb.buffer[i].GetComponentInParent<Health>() != player) continue;
                    earliest = wait + distance / speed;
                    source = orb.attacker.GetComponentInParent<Health>();
                    found = true;
                    break;
                }
                continue;
            }
            Vector3 dir = orb.fixedDir;
            if (!Physics.SphereCast(origin, orb.sweepRadius, dir, out RaycastHit hit,
                                    Mathf.Min(speed * horizon, orb.remainingDistance), orb.hitMask, QueryTriggerInteraction.Ignore)) continue;
            if (hit.collider.GetComponentInParent<Health>() != player ||
                (orb.targetLayer.value & (1 << hit.collider.gameObject.layer)) == 0) continue;

            earliest = wait + hit.distance / speed;
            source = orb.attacker.GetComponentInParent<Health>();
            found = true;
        }
        return found;
    }

    #region 运行时状态

    /// <summary>当前所处阶段。只有天降球会用到 Tracking / Falling。</summary>
    private enum Stage
    {
        /// <summary>直线飞行中。</summary>
        Flying,

        /// <summary>天降球：头顶跟随，不产生伤害。</summary>
        Tracking,

        /// <summary>天降球：垂直下落。</summary>
        Falling,
    }

    /// <summary>当前阶段：飞行或下坠，决定每帧怎么推进。</summary>
    private Stage stage;

    /// <summary>直线弹的固定方向，出生时算一次就不再变。</summary>
    private Vector3 fixedDir;

    /// <summary>天降球要跟随的目标。</summary>
    private Transform target;

    /// <summary>伤害施加者，透传给 Health 用于追溯凶手。</summary>
    private GameObject attacker;
    internal void QueueEffects() => VfxPool.QueueWarmup(explodeFx, 3);
    public float ExplosionRadius => explodeRadius;
    public float MaxFlightDistance => speed * lifeTime;
    private float remainingDistance;
    private float sweepRadius;
    private float shotDamage;
    // 弹道、预测和爆炸共享真实坐标，Transform 只承载外观。
    private Vector3 flightPoint;
    private Quaternion flightRotation;
    private FxPose orbPose, explosionPose;
    private EnemyAttackDefinition attackData;

    private void BindVisuals(EnemyAttackDefinition attack)
    {
        attackData = attack;
        orbPose = attack != null ? attack.orbFxPose : null;
        explosionPose = attack != null ? attack.explosionFxPose : null;
        SyncVisual();
    }

    private void SyncVisual()
    {
        Vector3 pos = orbPose != null ? orbPose.Position(flightPoint, flightRotation) : flightPoint;
        Quaternion rot = orbPose != null ? orbPose.Rotation(flightRotation) : flightRotation;
        transform.SetPositionAndRotation(pos, rot);
        float diameter = 2f * (exploded ? visualExplodeRadius : visualFlyRadius);
        transform.localScale = (orbPose != null ? orbPose.scale : Vector3.one) * diameter;
    }

    /// <summary>出生后经过的时间，用于超时回收。</summary>
    private float age;

    /// <summary>跟随阶段已经过了多久。</summary>
    private float trackTimer;

    /// <summary>爆炸后到回收之间的倒计时。</summary>
    private float despawnTimer;

    /// <summary>是否已经爆炸。爆炸后不再移动、不再判定。</summary>
    private bool exploded;

    /// <summary>是否已经归还给池。必须有这个标志：爆炸计时和 lifeTime 超时可能在同一帧都触发 Release，同一颗球被 push 两次进 idle 栈，下次 Get 会连续两次拿到同一个对象。</summary>
    private bool released;

    /// <summary>爆炸查人用的缓存，每次复用避免分配。</summary>
    private readonly Collider[] buffer = new Collider[16];

    /// <summary>去重：同一个人身上多个碰撞体只结算一次。</summary>
    private readonly HashSet<Health> hitSet = new HashSet<Health>();

    /// <summary>归还回调。由池注入；为 null 时退化成 Destroy，散装 Instantiate 也能自清。</summary>
    [Tooltip("归还回调。由池注入；为 null 时退化成 Destroy，散装 Instantiate 也能自清。")]
    public System.Action<SpellOrb> OnRelease;

    #endregion

    #region 池接口：出生 / 回收

    /// <summary>从池里取出时调用。所有可变状态必须在这里归零，漏一个就是上一发的残留。 【特效预留 ①】以后在这里补 trail.Clear() 和 particle.Play()，而且必须放在 SetActive(true) 之后 —— TrailRenderer 在激活那一帧才开始记录。（参数 pos：出生位置。先落位再激活，否则球会在池容器所在处闪一帧；rot：出生朝向。）</summary>
    public void OnSpawn(Vector3 pos, Quaternion rot)
    {
        dropWarning?.Hide();
        hasLanding = false;
        orbPose = explosionPose = null;
        flightPoint = pos;
        flightRotation = rot;
        transform.SetPositionAndRotation(pos, rot);
        transform.localScale = Vector3.one * visualFlyRadius * 2f;
        gameObject.SetActive(true);

        stage = Stage.Flying;
        fixedDir = Vector3.zero;
        target = null;
        attacker = null;
        attackData = null;
        shotDamage = damage;

        remainingDistance = float.PositiveInfinity;
        sweepRadius = flyRadius;
        age = 0f;
        trackTimer = 0f;
        despawnTimer = 0f;

        exploded = false;
        released = false;

        hitSet.Clear();
    }

    /// <summary>回池前调用。停掉所有还会自己播下去的东西。 【特效预留 ②】以后在这里补 particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear)。不用 Stop()：它只停止发射，已吐出的粒子会跟着球的 transform 飘到下一个位置。</summary>
    public void OnDespawn()
    {
        target = null;
        attacker = null;
        hitSet.Clear();

        gameObject.SetActive(false);
    }

    /// <summary>归还。走池还是销毁由 OnRelease 决定。</summary>
    private void Release()
    {
        if (released) return;   // 防同一帧被两个条件重复归还
        released = true;

        if (OnRelease != null) OnRelease(this);
        else Destroy(gameObject);
    }

    #endregion

    #region 初始化：两个入口对应两种模式

    /// <summary>直线弹：从朝直线飞出。（参数 from：发射点，通常是法杖尖端。内部会沿方向前推 0.3 米避免自撞；aimPoint：瞄准点。传目标 position 就是"打脚部"；owner：施法者根物体，随伤害一起传给 Health。）</summary>
    public void LaunchStraight(Vector3 from, Vector3 aimPoint, GameObject owner, EnemyAttackDefinition attack = null)
    {
        mode = OrbMode.Straight;
        attacker = owner;
        fixedDir = (aimPoint - from).normalized;

        flightPoint = from + fixedDir * 0.3f;
        flightRotation = fixedDir == Vector3.zero ? Quaternion.identity : Quaternion.LookRotation(fixedDir);
        BindVisuals(attack);
    }

    /// <summary>天降球：在目标头顶水平跟随一段时间，然后垂直砸下。（参数 who：要压制的目标，跟随阶段只读它的水平位置；owner：施法者根物体。）
    /// <para>朝向上分两段，互不影响：跟随阶段用 <see cref="trackEuler"/> 摆姿态；
    /// 一开始下落，<see cref="MoveStep"/> 会把朝向改成 <c>LookRotation(Vector3.down)</c>（前向朝下）。</para></summary>
    public void LaunchDrop(Transform who, GameObject owner, EnemyAttackDefinition attack = null)
    {
        mode = OrbMode.Drop;
        stage = Stage.Tracking;
        target = who;
        attacker = owner;
        flightPoint = new Vector3(who.position.x, who.position.y + dropHeight, who.position.z);
        flightRotation = Quaternion.Euler(trackEuler);
        BindVisuals(attack);
        if (dropWarning == null) dropWarning = new DropWarning(transform.parent);
        UpdateDropWarning(0f);
    }

    private float warningLockTime;

    private void UpdateDropWarning(float progress)
    {
        // 使用弹道中心，视觉特效的旋转、偏移和缩放不参与落点计算。
        hasLanding = FindLanding(flightPoint, out RaycastHit ground);
        if (!hasLanding) { dropWarning.Hide(); return; }
        landing = ground.point;
        dropWarning.Show(landing, ground.normal, explodeRadius, progress);
    }

    private bool FindLanding(Vector3 origin, out RaycastHit ground)
        => Physics.Raycast(origin, Vector3.down, out ground, Mathf.Max(0f, dropHeight) + 50f,
            warningTerrain, QueryTriggerInteraction.Ignore);

    #endregion

    #region Update：按阶段推进

    // 三连弹独立设置射程与碰撞半径，普通法球在 OnSpawn 恢复预制体参数。
    public void LaunchFan(Vector3 from, Vector3 direction, GameObject owner, float range, float radius, EnemyAttackDefinition attack = null)
    {
        mode = OrbMode.Straight;
        attacker = owner;
        fixedDir = direction;
        flightPoint = from;
        flightRotation = Quaternion.LookRotation(direction);
        BindVisuals(attack);
        remainingDistance = range;
        sweepRadius = radius;
    }

    public bool TrySweep(Vector3 start, Vector3 direction, float radius, float distance, out RaycastHit hit)
        => Physics.SphereCast(start, radius, direction, out hit, distance, hitMask, QueryTriggerInteraction.Ignore);

    private void Update()
    {
        if (exploded)
        {
            despawnTimer -= Time.deltaTime;
            if (despawnTimer <= 0f) Release();
            return;
        }

        age += Time.deltaTime;
        if (age > lifeTime)
        {
            Release();
            return;
        }

        if (mode == OrbMode.Straight)
        {
            MoveStep(fixedDir, speed);
            return;
        }

        if (stage == Stage.Tracking)
        {
            Track();
            return;
        }

        float duration = warningLockTime + Mathf.Max(0f, dropFillAfterLock);
        dropWarning?.SetProgress(duration > 0f ? age / duration : 1f);
        // 下坠只在预告的落点爆炸，避免大飞行半径擦到玩家时提前引爆。
        float step = Mathf.Max(0f, fallSpeed) * Time.deltaTime;
        flightRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        if (hasLanding && flightPoint.y - landing.y <= step)
        {
            flightPoint = landing;
            Explode();
            return;
        }
        flightPoint += Vector3.down * step;
        SyncVisual();
    }

    /// <summary>天降球的跟随阶段：只同步水平位置，高度不变，不产生任何伤害。</summary>
    private void Track()
    {
        trackTimer += Time.deltaTime;

        if (target != null)
        {
            flightPoint.x = target.position.x;
            flightPoint.z = target.position.z;
            SyncVisual();
        }

        bool locked = target == null || trackTimer >= trackTime;
        warningLockTime = locked ? trackTimer : trackTime;
        float duration = warningLockTime + Mathf.Max(0f, dropFillAfterLock);
        UpdateDropWarning(duration > 0f ? trackTimer / duration : 1f);
        if (locked) stage = Stage.Falling;
    }

    /// <summary>沿固定方向推进一帧，途中用球体扫掠检测碰撞。（参数 dir：飞行方向，必须是单位向量；spd：每秒前进的距离。）</summary>
    private void MoveStep(Vector3 dir, float spd)
    {
        float step = Mathf.Min(spd * Time.deltaTime, remainingDistance);
        flightRotation = Quaternion.LookRotation(dir);

        if (TrySweep(flightPoint, dir, sweepRadius, step, out RaycastHit hit))
        {
            flightPoint = hit.point;
            Explode();
            return;
        }

        flightPoint += dir * step;
        SyncVisual();
        remainingDistance -= step;
        if (remainingDistance <= 0f) Release();
    }

    #endregion

    #region Explode：球瞬间变大 → 查范围内的人

    /// <summary>爆炸结算：球涨到 explodeRadius，对范围内每个 Health 各打一次伤害。</summary>
    private void Explode()
    {
        if (exploded) return;
        exploded = true;
        dropWarning?.Hide();
        SyncVisual();

        int n = Physics.OverlapSphereNonAlloc(flightPoint, explodeRadius, buffer,
                                             targetLayer, QueryTriggerInteraction.Ignore);

        hitSet.Clear();

        for (int i = 0; i < n; i++)
        {
            Health hp = buffer[i].GetComponentInParent<Health>();

            if (hp == null || hp.IsDead) continue;

            if (!hitSet.Add(hp)) continue;

            float finalDamage = shotDamage;
            if (hp.TryTakeDamage(new DamageInfo(finalDamage, critRate, critMultiplier, damageType, attacker,
                finalDamage * 0.65f, true)) && attackData != null)
                CombatAudio.PlayDelayed(attackData.hitSfx, hp.transform.position, attackData.hitSfxDelay);
        }

        VfxPool.PlayAt(explodeFx, flightPoint, Quaternion.identity, explosionPose);

        despawnTimer = despawnDelay;
    }

    #endregion

    // 瞬发反击只命中指定目标，复用普攻的伤害属性与命中特效，不修改法球池状态。
    public void CastCounterHit(Health victim, GameObject owner, EnemyAttackDefinition basic)
    {
        if (!victim.Defense.IsCounterable) return;
        float amount = basic.damage * basic.damageMultiplier;
        if (!victim.TryTakeDamage(new DamageInfo(amount, critRate, critMultiplier, damageType,
            owner, amount * 0.65f, false))) return;
        if (basic != null)
            CombatAudio.PlayDelayed(basic.hitSfx, victim.transform.position, basic.hitSfxDelay);
        Vector3 point = victim.TryGetComponent<CharacterController>(out var body)
            ? body.bounds.center : victim.transform.position + Vector3.up * 0.9f;
        VfxPool.PlayAt(explodeFx, point, Quaternion.identity, basic.explosionFxPose);
    }

    public void SetShotDamage(float amount) => shotDamage = Mathf.Max(0f, amount);

    #region Gizmos

    /// <summary>选中时画四个东西，两两成对看就是「判定」与「外观」的差值：蓝球 = 飞行碰撞球（擦到就炸）、橙球 = 爆开时的伤害判定球、地面橙圈 = 伤害球在地面的投影（判断"能不能炸到脚底下的人"用圈比用球直观）；细白球 = 飞行时的视觉大小、细红球 = 爆炸时的视觉大小。判定球比外观球大，就是"看不见的余量也会命中"；小就是"擦到了也打不着"。这里画的都是这个预制体自己的值。</summary>
    private void OnDrawGizmosSelected()
    {
        Vector3 c = Application.isPlaying ? flightPoint : transform.position;

        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.9f);
        float radius = Application.isPlaying ? sweepRadius : flyRadius;
        if (mode != OrbMode.Drop) Gizmos.DrawWireSphere(c, radius);

        Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.5f);
        Vector3 center = mode == OrbMode.Drop && hasLanding ? landing : c;
        Gizmos.DrawWireSphere(center, explodeRadius);

        DrawGroundRing(center, explodeRadius, new Color(1f, 0.5f, 0.15f, 0.9f));

        Gizmos.color = new Color(1f, 1f, 1f, 0.9f);
        Gizmos.DrawWireSphere(c, visualFlyRadius);

        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
        Gizmos.DrawWireSphere(c, visualExplodeRadius);

#if UNITY_EDITOR
        UnityEditor.Handles.color = new Color(1f, 0.4f, 0.1f);
        UnityEditor.Handles.Label(center + Vector3.up * explodeRadius, $"伤害判定 {explodeRadius:F2}m");

        UnityEditor.Handles.color = new Color(0.2f, 0.6f, 1f);
        if (mode != OrbMode.Drop) UnityEditor.Handles.Label(c + Vector3.up * (radius + 0.25f), $"飞行判定 {radius:F2}m");

        UnityEditor.Handles.color = Color.white;
        UnityEditor.Handles.Label(c + Vector3.up * (visualFlyRadius + 0.5f), $"飞行外观 {visualFlyRadius:F2}m");

        UnityEditor.Handles.color = new Color(1f, 0.3f, 0.3f);
        UnityEditor.Handles.Label(c + Vector3.up * (visualExplodeRadius + 0.75f), $"爆炸外观 {visualExplodeRadius:F2}m");
#endif
    }

    /// <summary>在地面高度画一个圆圈（水平投影）。和球一起看：球说明"多高也能炸到"，圈说明"脚下多远能炸到"。（参数 center：圆心；radius：半径（米）；color：颜色。）</summary>
    private static void DrawGroundRing(Vector3 center, float radius, Color color)
    {
        if (radius <= 0f) return;

        const int segments = 48;
        Gizmos.color = color;

        Vector3 c = new Vector3(center.x, center.y + 0.02f, center.z);
        float step = Mathf.PI * 2f / segments;

        for (int i = 0; i < segments; i++)
        {
            float a0 = i * step;
            float a1 = (i + 1) * step;
            Vector3 p0 = c + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * radius;
            Vector3 p1 = c + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * radius;
            Gizmos.DrawLine(p0, p1);
        }
    }

    #endregion

    [Tooltip("暴击倍率")]
    [SerializeField] private float critMultiplier = 1.5f;
    [Range(0f, 1f)]
    [Tooltip("暴击率 0~1")]
    [SerializeField] private float critRate;
    [Tooltip("未指定招式时法球使用的基础伤害。通过招式资产施放时使用该资产的 Damage 和 Damage Multiplier。")]
    [SerializeField] private float damage = 12f;
    [Tooltip("伤害类型")]
    [SerializeField] private DamageType damageType = DamageType.Yingyang;
    [Tooltip("爆炸后多久回收（秒）。这段时间球会停在放大后的状态，是给爆炸特效垫的底座")]
    [SerializeField] private float despawnDelay = 0.25f;
    [Header("天降球专用")]
    [Tooltip("出生时离目标头顶多高")]
    [SerializeField] private float dropHeight = 5f;
    [Tooltip("停止跟踪落点后，再过多少秒填满地面预警圈。填满后保留到爆炸，不改变下落速度和伤害时机。")]
    [Min(0f)] [SerializeField] private float dropFillAfterLock = 0.2f;

    /// <summary>天降球"头顶跟随"阶段的姿态（欧拉角，度）。只在 <see cref="LaunchDrop"/> 里写一次，
    /// 开始下落后会被 <see cref="MoveStep"/> 里的 <c>Quaternion.LookRotation(Vector3.down)</c> 覆盖成"朝下"，
    /// 所以这个值只管"悬在头顶时朝哪"，不影响砸下来的姿态。
    /// <para>要改的典型情况：球悬停时的模型朝向（比如想让球面朝下、或者侧着悬停），
    /// 调这里即可，不用动下落逻辑。</para></summary>
    [Tooltip("天降球在头顶悬停时的姿态（欧拉角）。下落时会自动变成朝下，这个值只管悬停阶段。")]
    [SerializeField] private Vector3 trackEuler = Vector3.zero;

    [Header("特效")]
    [Tooltip("爆炸特效。世界空间生成、播完自动回池。留空 = 不播")]
    [SerializeField] private GameObject explodeFx;
    [Tooltip("爆炸伤害半径（米）。下坠法球以预警圈圆心为爆炸中心，圈的外半径等于此值。")]
    [SerializeField] private float explodeRadius = 1.8f;
    [Tooltip("天降阶段的垂直速度，15~25")]
    [SerializeField] private float fallSpeed = 18f;
    [Tooltip("直线法球沿途检测半径（米）。下坠法球在锁定落点爆炸，不使用此半径。")]
    [SerializeField] private float flyRadius = 0.15f;
    [Tooltip("法球会撞到的层。下坠法球额外检测 Ground 地面层。不要勾选 Enemy 层。")]
    [SerializeField] private LayerMask hitMask;
    [Tooltip("最长存活时间，防止打不中时一直飞")]
    [SerializeField] private float lifeTime = 6f;
    [Header("模式")]
    [Tooltip("由 Launch 方法自动设置，实例上不用手填")]
    [SerializeField] private OrbMode mode = OrbMode.Straight;
    [Tooltip("直线飞行速度，8~16。太快玩家躲不掉")]
    [SerializeField] private float speed = 13f;
    [Tooltip("爆炸伤到哪些层，一般只勾 Player")]
    [SerializeField] private LayerMask targetLayer;
    [Tooltip("在头顶跟随多久才开始下落，1~1.5 秒是玩家能反应的长度")]
    [SerializeField] private float trackTime = 1.2f;

    [Header("外观（与判定解耦）")]
    [Tooltip("飞行时球的视觉半径（米）。只决定看起来多大，和 flyRadius 的命中判定无关")]
    [SerializeField] private float visualFlyRadius = 0.08f;
    [Tooltip("爆炸瞬间球的视觉半径（米）。只决定爆炸那一下看起来多大，和 explodeRadius 的伤害判定无关")]
    [SerializeField] private float visualExplodeRadius = 0.16f;

}
