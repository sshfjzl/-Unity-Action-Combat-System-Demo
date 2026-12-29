using UnityEngine;

/// <summary>先平滑环绕机位，再沿玩家到实际机位的连线收近。空间不足时越过锚点进入第一人称。</summary>
[RequireComponent(typeof(Camera))]
public class CameraController : MonoBehaviour
{
    [Header("环绕跟随")]
    [Tooltip("相机跟随的角色节点。通常拖入玩家根物体，环绕中心由该节点和高度偏移共同决定。")]
    [SerializeField] private Transform target;
    [Tooltip("环绕中心相对目标原点向上偏移的高度（米）。调大后镜头对准角色更高的位置。")]
    [SerializeField] private float addTargetHigh = 1.4f;
    [Tooltip("无遮挡时相机到环绕中心的目标距离（米），最小 0.1 米。")]
    [Min(0.1f)] [SerializeField] private float distance = 3f;
    [Tooltip("鼠标水平和垂直输入的旋转倍率。数值越大，相同鼠标位移带来的转角越大。")]
    [SerializeField] private float sensitivity = 2f;
    [Tooltip("镜头俯仰角下限（度），限制向上看的幅度。应小于或等于 Max Y。")]
    [SerializeField] private float minY = -30f;
    [Tooltip("镜头俯仰角上限（度），限制向下看的幅度。应大于或等于 Min Y。")]
    [SerializeField] private float maxY = 70f;
    [Tooltip("镜头正常跟随的平滑时间（秒）。越小越跟手，越大过渡越缓。")]
    [Min(0f)] [SerializeField] private float smoothTime = 0.06f;
    [Tooltip("镜头离环绕中心超过设定距离时，拉回目标距离的平滑时间（秒）。")]
    [Min(0f)] [SerializeField] private float closeSmoothTime = 0.05f;
    [Tooltip("遇到遮挡、滑入第一人称时的平滑时间（秒）。")]
    [Min(0.01f)] [SerializeField] private float zoomInTime = 0.12f;
    [Tooltip("遮挡消失、滑回第三人称时的平滑时间（秒）。")]
    [Min(0.01f)] [SerializeField] private float zoomOutTime = 0.2f;

    [Header("墙体避让")]
    [Tooltip("勾选场景、地面和墙体，排除玩家、敌人。")]
    [SerializeField] private LayerMask obstacleMask;
    [Tooltip("相机避障检测球的最小半径（米）。实际半径还会考虑镜头近裁剪面大小。")]
    [Min(0f)] [SerializeField] private float collisionRadius = 0.25f;
    [Tooltip("相机与障碍物表面之间额外保留的距离（米）。增大可减少贴墙穿模。")]
    [Min(0f)] [SerializeField] private float surfaceMargin = 0.05f;
    [Tooltip("从角色向外扫的半径，应小于玩家胶囊半径。")]
    [Range(0.01f, 0.15f)] [SerializeField] private float viewRadius = 0.08f;

    [Header("贴墙第一人称")]
    [Tooltip("安全距离小于此值时，沿视线向前移到角色眼前。")]
    [Min(0.01f)] [SerializeField] private float firstPersonDistance = 0.5f;
    [Tooltip("退回第三人称需要额外腾出的空间，避免墙角反复切换。")]
    [Min(0f)] [SerializeField] private float exitPadding = 0.2f;
    [Tooltip("越过眼睛锚点的距离，前方也有墙时自动缩短。")]
    [Min(0f)] [SerializeField] private float eyeOffset = 0.12f;

    private float rX;
    private float rY = 20f;
    private Vector3 velocity;
    private Vector3 orbitPos;
    private bool initialized;
    private float boomLength;
    private float zoomVelocity;
    private bool wantsFirstPerson;
    private bool shortenedNear;
    private Camera lens;
    private CameraDirector director;
    private bool firstPerson;
    private float savedNear;
    private int savedMask;
    private static readonly float[] sightHeights = { 0.25f, 0.9f, 1.5f };
    private float shakeUntil;
    private float shakeStrength;
    private float shakeDuration;
    private float shakeStart;
    private Coroutine whiteFlashRoutine;

    public void PlayParryFeedback(float strength, float duration, float whiteFlashDuration, float whiteFlashBrightness)
    {
        shakeStrength = Mathf.Max(shakeStrength, strength);
        shakeDuration = Mathf.Max(0.01f, duration);
        shakeStart = Time.unscaledTime;
        shakeUntil = shakeStart + shakeDuration;
        if (whiteFlashDuration > 0f) { if (whiteFlashRoutine != null) StopCoroutine(whiteFlashRoutine); whiteFlashRoutine = StartCoroutine(WhiteFlash(whiteFlashDuration, whiteFlashBrightness)); }
    }

    private System.Collections.IEnumerator WhiteFlash(float duration, float brightness)
    {
        GameObject go = new GameObject("Parry White Flash", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.Image));
        Canvas canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 500;
        UnityEngine.UI.Image image = go.GetComponent<UnityEngine.UI.Image>(); image.color = new Color(1f, 1f, 1f, Mathf.Clamp01(brightness));
        yield return new WaitForSecondsRealtime(duration);
        Destroy(go); whiteFlashRoutine = null;
    }

    private void Awake()
    {
        lens = GetComponent<Camera>();
        director = GetComponent<CameraDirector>();
    }

    private void OnDisable()
    {
        ResetFollow();
    }

    private void LateUpdate()
    {
        if (target == null || (director != null && director.Locked))
        {
            ResetFollow();
            ApplyParryShake();
            return;
        }

        rX += Input.GetAxisRaw("Mouse X") * sensitivity;
        rY = Mathf.Clamp(rY - Input.GetAxisRaw("Mouse Y") * sensitivity, minY, maxY);
        Follow(Quaternion.Euler(rY, rX, 0f), Time.deltaTime);
        ApplyParryShake();
    }

    private void Follow(Quaternion rotation, float deltaTime)
    {
        Vector3 anchor = target.position + Vector3.up * addTargetHigh;
        Vector3 back = rotation * Vector3.back;
        Vector3 goal = anchor + back * distance;

        // 环绕轨道独立于避障后的实际机位，避免进入第一人称后方向反转。
        if (!initialized)
        {
            orbitPos = transform.position;
            boomLength = distance;
            initialized = true;
        }

        float time = (orbitPos - anchor).sqrMagnitude > distance * distance
            ? closeSmoothTime : smoothTime;
        orbitPos = Vector3.SmoothDamp(orbitPos, goal, ref velocity, time, Mathf.Infinity, deltaTime);
        Vector3 offset = orbitPos - anchor;
        float length = offset.magnitude;
        Vector3 dir = length > 0.0001f ? offset / length : back;
        float available = ClearDistance(anchor, dir, distance);
        wantsFirstPerson = available < firstPersonDistance + (wantsFirstPerson ? exitPadding : 0f);

        // 正值在角色身后，负值在眼前。用同一个速度跨过零点，切换时不重置位置。
        float desired = wantsFirstPerson ? -eyeOffset : available;
        float damping = desired < boomLength ? zoomInTime : zoomOutTime;
        boomLength = Mathf.SmoothDamp(boomLength, desired, ref zoomVelocity, damping,
                                      Mathf.Infinity, deltaTime);

        // 展开时按比例沿平滑后的轨道移动，保留玩家前后跑动时的跟随惯性。
        // 越过锚点后用实际米数，避免玩家移动时眼前的偏移量跟着变化。
        float scale = boomLength > 0f ? length / distance : 1f;
        float actualLength = boomLength * scale;
        Vector3 travel = actualLength < 0f ? -dir : dir;
        float near = shortenedNear ? savedNear : lens.nearClipPlane;
        float tightNear = Mathf.Min(near, 0.05f);
        float limit = Sweep(anchor, travel, Mathf.Abs(actualLength), LensRadius(tightNear));
        if (limit < Mathf.Abs(actualLength))
        {
            actualLength = Mathf.Sign(actualLength) * limit;
            boomLength = actualLength / scale;
            zoomVelocity = 0f;
        }
        Vector3 currentPos = anchor + dir * actualLength;
        SetFirstPerson(actualLength < firstPersonDistance);
        bool tight = firstPerson || Physics.CheckSphere(currentPos, LensRadius(near),
                                                        obstacleMask, QueryTriggerInteraction.Ignore);
        if (tight != shortenedNear)
        {
            savedNear = near;
            lens.nearClipPlane = tight ? tightNear : near;
            shortenedNear = tight;
        }
        transform.SetPositionAndRotation(currentPos, rotation);
    }

    public void ApplyParryShake()
    {
        if (shakeStrength <= 0f || Time.unscaledTime >= shakeUntil)
        {
            shakeStrength = 0f;
            return;
        }
        float t = Mathf.Clamp01((Time.unscaledTime - shakeStart) / shakeDuration);
        float envelope = 1f - t;
        Vector3 local = new Vector3(
            Mathf.Sin(t * 38f) * envelope,
            Mathf.Cos(t * 31f) * envelope,
            Mathf.Sin(t * 27f) * envelope) * shakeStrength;
        transform.position += transform.right * local.x + transform.up * local.y + transform.forward * local.z;
    }

    // 近裁剪面的四角也要留在墙外，宽屏下只检查镜头中心会漏掉画面边缘。
    private float LensRadius(float near)
    {
        float halfHeight = near * Mathf.Tan(lens.fieldOfView * Mathf.Deg2Rad * 0.5f);
        return Mathf.Sqrt(near * near + halfHeight * halfHeight * (1f + lens.aspect * lens.aspect));
    }

    private float ClearDistance(Vector3 anchor, Vector3 dir, float length)
    {
        // 从玩家侧检测第一堵墙，镜头已经穿过薄墙或陷在厚墙内时也能找到入口。
        float limit = Sweep(anchor, dir, length, viewRadius);
        float radius = Mathf.Max(collisionRadius, LensRadius(shortenedNear ? savedNear : lens.nearClipPlane));
        float clearance = radius + surfaceMargin;
        float step = Mathf.Max(0.05f, radius * 0.5f);

        // 贴墙时锚点可能容不下整个镜头。只在落点检查大球，允许镜头朝空旷侧展开。
        for (float d = limit; d >= firstPersonDistance; d = Mathf.Max(firstPersonDistance, d - step))
        {
            if (Fits(anchor + dir * d, clearance))
            {
                if (d == limit) return d;
                float upper = Mathf.Min(limit, d + step);
                for (int i = 0; i < 5; i++)
                {
                    float mid = (d + upper) * 0.5f;
                    if (Fits(anchor + dir * mid, clearance)) d = mid;
                    else upper = mid;
                }
                return d;
            }
            if (d == firstPersonDistance) break;
        }
        return 0f;
    }

    private bool Fits(Vector3 pos, float radius)
    {
        if (Physics.CheckSphere(pos, radius, obstacleMask, QueryTriggerInteraction.Ignore))
            return false;

        foreach (float height in sightHeights)
        {
            Vector3 sample = target.position + Vector3.up * height;
            if (Physics.Linecast(sample, pos, obstacleMask, QueryTriggerInteraction.Ignore))
                return false;
        }
        return true;
    }

    private float Sweep(Vector3 origin, Vector3 dir, float length, float radius)
    {
        float probeLength = length + surfaceMargin;
        if (Physics.SphereCast(origin, radius, dir, out RaycastHit hit, probeLength,
                               obstacleMask, QueryTriggerInteraction.Ignore))
            return Mathf.Max(0f, hit.distance - surfaceMargin);
        // 球扫不会报告起点已经重叠的碰撞体。
        if (Physics.Raycast(origin, dir, out hit, probeLength, obstacleMask, QueryTriggerInteraction.Ignore))
            return Mathf.Max(0f, hit.distance - surfaceMargin);
        return length;
    }

    private void ResetFollow()
    {
        SetFirstPerson(false);
        if (shortenedNear && lens != null) lens.nearClipPlane = savedNear;
        shortenedNear = false;
        initialized = false;
        wantsFirstPerson = false;
        velocity = Vector3.zero;
        zoomVelocity = 0f;
    }

    private void SetFirstPerson(bool active)
    {
        if (firstPerson == active) return;
        firstPerson = active;
        if (active)
        {
            savedMask = lens.cullingMask;
            // SampleScene 的角色及其子模型都在 Player 层，仅从当前相机隐藏。
            lens.cullingMask = savedMask & ~LayerMask.GetMask("Player");
        }
        else if (lens != null)
        {
            lens.cullingMask = savedMask;
        }
    }

    /// <summary>大招镜头交还控制时沿用其朝向。</summary>
    public void AlignTo(Quaternion worldRotation)
    {
        Vector3 euler = worldRotation.eulerAngles;
        rX = Mathf.DeltaAngle(0f, euler.y);
        rY = Mathf.Clamp(Mathf.DeltaAngle(0f, euler.x), minY, maxY);
        ResetFollow();
    }
}
