using UnityEngine;

/// <summary>【大招】固定机位控制器：把相机"钉"在某个位置与角度上，演出结束再还回原位。
/// <para>为什么不用 Cinemachine：需求是"位置和角度完全固定、到点直接跳"，没有跟随、没有阻尼、
/// 没有多相机优先级。一整层插件换来两个 <see cref="Transform"/> 的拷贝，不划算。</para>
/// <para>为什么在 <see cref="LateUpdate"/> 里再钉一次：相机可能被别的脚本（跟随、抖动、瞄准）驱动，
/// 那些脚本大多也在 LateUpdate 里改位置。本类用 <c>[DefaultExecutionOrder(1000)]</c> 排到最后，
/// 保证"钉死"是这一帧的最终结果 —— 否则会出现一帧跟随后一帧钉死的抖动。</para>
/// </summary>
[DefaultExecutionOrder(1000)]
public class CameraDirector : MonoBehaviour
{
    /// <summary>全局唯一实例。状态对象不是 MonoBehaviour，只能通过它拿到相机。
    /// <para>挂到 Main Camera 上即可；没挂的话大招会照常演，只是相机不锁（不会报错中断）。</para></summary>
    public static CameraDirector Instance { get; private set; }

    /// <summary>是否正处于锁定状态。</summary>
    public bool Locked => locked;

    /// <summary>是否已锁定。</summary>
    private bool locked;

    /// <summary>锁定时要用的世界坐标。</summary>
    private Vector3 lockPosition;

    /// <summary>锁定时要用的世界旋转。</summary>
    private Quaternion lockRotation;

    /// <summary>跟随机位的锚点（玩家）；null = 固定机位。</summary>
    private Transform followAnchor;

    /// <summary>跟随机位：相对锚点的位置偏移。</summary>
    private Vector3 followOffset;

    /// <summary>跟随机位：相对锚点的旋转。</summary>
    private Quaternion followRotation = Quaternion.identity;

    /// <summary>锁定前的原始位置（解除时还原）。</summary>
    private Vector3 savedPosition;

    /// <summary>锁定前的原始旋转（解除时还原）。</summary>
    private Quaternion savedRotation;

    /// <summary>登记实例。重复挂多个时保留第一个，避免互相抢相机。</summary>
    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) Debug.LogWarning($"[CameraDirector] 场景里有多个（{name} 与 {Instance.name}），只保留最先启用的那个。", this);
    }

    /// <summary>场景卸载时清掉实例引用，避免编辑器里重进 Play 还指着旧对象。</summary>
    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>让机位"跟着某个会动的东西走"：每帧按 anchor 的当前位置/朝向重新换算。
    /// <para>为什么需要：前摇期间玩家会原地升空，机位如果还是起手那一刻算死的固定点，
    /// 人物就会从画面里升出去。跟随机位 = "相对人物固定的机位"，位置/朝向仍然完全由数据决定。</para>
    /// <para>注意：跟随的是 anchor 的**当前**变换，所以人物升空、被推动时机位会一起动；
    /// 大招机位不要用这个，它要的是钉死在起手那一刻的相对位置。</para></summary>
    /// <param name="anchor">跟随的物体（一般是玩家）。为 null 时退化成普通锁定。</param>
    /// <param name="localOffset">相对 anchor 的位置偏移。</param>
    /// <param name="localRotation">相对 anchor 的旋转。</param>
    public void LockToFollow(Transform anchor, Vector3 localOffset, Quaternion localRotation)
    {
        if (anchor == null) return;

        if (!locked)
        {
            savedPosition = transform.position;
            savedRotation = transform.rotation;
        }

        locked = true;
        followAnchor = anchor;
        followOffset = localOffset;
        followRotation = localRotation;
        Apply();
    }

    /// <summary>把相机钉到指定位置与角度上（硬切，没有插值）。
    /// <para>反复调用是安全的：只有第一次调用会记下"原始位置"，后面只更新目标。</para></summary>
    /// <param name="position">要钉住的世界坐标。</param>
    /// <param name="rotation">要钉住的世界旋转。</param>
    public void LockTo(Vector3 position, Quaternion rotation)
    {
        if (!locked)
        {
            savedPosition = transform.position;
            savedRotation = transform.rotation;
        }

        locked = true;
        followAnchor = null;        // 固定机位：取消跟随
        lockPosition = position;
        lockRotation = rotation;
        Apply();
    }

    /// <summary>把一个机位物体（空物体摆位即可）当作锁定目标：抄它的 position 与 rotation。</summary>
    /// <param name="shot">机位物体。为 null 时什么都不做。</param>
    public void LockTo(Transform shot)
    {
        if (shot == null) return;
        LockTo(shot.position, shot.rotation);
    }

    /// <summary>解除锁定，把相机交给正常的跟随相机。
    /// <para>关键：交还之前先把 <see cref="CameraController"/> 的环绕角**对齐到当前锁定的角度**
    /// （也就是大招机位的 rotation）。不对齐的话，解除那一帧跟随相机会带着"放技能之前"的旧角度
    /// 接管，画面会"啪"地转回旧视角 —— 需求是"大招结束后视角尽量往第二个镜头靠"。</para></summary>
    public void Release()
    {
        if (!locked) return;

        locked = false;
        followAnchor = null;

        CameraController follow = GetComponent<CameraController>();
        if (follow != null)
        {
            // 对齐角度后不再还原旧位置：位置交给跟随相机自己 SmoothDamp 过去，视觉上是滑回去而不是跳回去。
            follow.AlignTo(lockRotation);
            return;
        }

        transform.position = savedPosition;
        transform.rotation = savedRotation;
    }

    /// <summary>每帧最后一刻再钉一次：防止别的脚本在 LateUpdate 里把相机拖走。</summary>
    private void LateUpdate()
    {
        if (locked)
        {
            Apply();
            // CameraDirector 的执行顺序晚于跟随脚本。反馈必须在最终锁定机位之后叠加，
            // 否则大招或其它锁定镜头会把弹反震屏覆盖掉。
            GetComponent<CameraController>()?.ApplyParryShake();
        }
    }

    /// <summary>把目标值真正写到相机上。跟随机位每帧按锚点重算，固定机位直接用记下的值。</summary>
    private void Apply()
    {
        if (followAnchor != null)
        {
            lockPosition = followAnchor.position + followAnchor.rotation * followOffset;
            lockRotation = followAnchor.rotation * followRotation;
        }

        transform.position = lockPosition;
        transform.rotation = lockRotation;
    }
}
