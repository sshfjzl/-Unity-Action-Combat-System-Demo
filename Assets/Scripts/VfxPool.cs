using System.Collections.Generic;
using UnityEngine;

/// <summary>一次性特效池。任意位置调 VfxPool.Play(prefab, pos, rot) 播一发，播完自动回池。不用 Instantiate + Destroy 的原因：命中火花是"一刀 × 1~3 个目标 × 4 段"，每秒十几发，持续分配会周期性触发 GC，表现为"打着打着顿一下"。池容器由本组件建在场景根，不能挂到敌人/玩家身上 —— 子物体的特效会跟着角色移动、转身、缩放。</summary>
public class VfxPool : MonoBehaviour
{
    /// <summary>池单例，第一次 Play 时创建。</summary>
    private static VfxPool instance;

    /// <summary>按预制体分桶，同一个特效复用同一批实例。</summary>
    private readonly Dictionary<GameObject, Stack<GameObject>> idle =
        new Dictionary<GameObject, Stack<GameObject>>();

    private readonly Dictionary<GameObject, int> created = new Dictionary<GameObject, int>();
    private readonly Queue<(GameObject prefab, int count)> warmup = new Queue<(GameObject, int)>();
    private static readonly Unity.Profiling.ProfilerMarker CreateMarker = new Unity.Profiling.ProfilerMarker("Combat.Vfx.Create");
    private static readonly Unity.Profiling.ProfilerMarker WarmMarker = new Unity.Profiling.ProfilerMarker("Combat.Vfx.Warmup");

    private void OnDestroy()
    {
        // 场景切换或退出播放模式时，池容器会先于部分特效回收计时器销毁。
        // 清掉静态引用，避免下一次调用继续拿到已销毁的 Unity 对象。
        if (ReferenceEquals(instance, this)) instance = null;
    }

    /// <summary>播一发特效，按预制体原尺寸。prefab 特效预制体，pos 世界位置，rot 世界朝向。</summary>
    public static void Play(GameObject prefab, Vector3 pos, Quaternion rot)
    {
        Play(prefab, pos, rot, 1f);
    }

    /// <summary>立即回收一发特效：清掉它还在播的粒子并放回池，调用方之后可以再要一发。 用途是"同一个挂点的新特效顶掉旧的" —— 挥砍风迹一次能活一秒多，连招每 0.3 秒一刀，不顶掉就会有两道弧同时挂在半空。</summary>
    public static void Stop(GameObject fx)
    {
        if (fx == null) return;

        VfxInstance vi = fx.GetComponent<VfxInstance>();
        if (vi != null) vi.StopAndRelease();
    }

    /// <summary>带缩放的版本。风迹这类特效原尺寸往往比角色还大，每个挂点各调一次大小比去改预制体安全 —— 改预制体会波及所有用到它的地方。（参数 scale：世界缩放，1 = 预制体原尺寸。）</summary>
    public static GameObject Play(GameObject prefab, Vector3 pos, Quaternion rot, float scale, float playbackSpeed = 1f)
        => Play(prefab, pos, rot, Vector3.one * scale, playbackSpeed);

    public static GameObject PlayAt(GameObject prefab, Vector3 anchor, Quaternion basis,
        FxPose pose, float playbackSpeed = 1f)
    {
        if (pose == null) return Play(prefab, anchor, basis, 1f, playbackSpeed);
        return Play(prefab, pose.Position(anchor, basis), pose.Rotation(basis), pose.scale, playbackSpeed);
    }

    public static GameObject Play(GameObject prefab, Vector3 pos, Quaternion rot, Vector3 scale, float playbackSpeed = 1f)
    {
        if (prefab == null) return null;     // 没配特效就当没这功能，不报错
        return EnsureInstance().PlayInternal(prefab, pos, rot, scale, playbackSpeed);
    }

    // 按总实例数补齐，正在播放的实例也计入预算。多个角色共享相同的预制体。
    public static void QueueWarmup(GameObject prefab, int count = 1)
    {
        if (prefab == null || count <= 0) return;
        var pool = EnsureInstance();
        pool.warmup.Enqueue((prefab, count));
    }

    public static void Prewarm(GameObject prefab, int count)
    {
        if (prefab == null || count <= 0) return;
        var pool = EnsureInstance();
        while (pool.WarmOne(prefab, count)) { }
    }

    private bool WarmOne(GameObject prefab, int count)
    {
        if (prefab == null) return false;
        created.TryGetValue(prefab, out int existing);
        if (existing >= count) return false;
        var fx = Create(prefab);
        if (fx == null) return false;
        Bucket(prefab).Push(fx);
        return existing + 1 < count;
    }

    private Stack<GameObject> Bucket(GameObject prefab)
    {
        if (!idle.TryGetValue(prefab, out var stack))
            idle.Add(prefab, stack = new Stack<GameObject>());
        return stack;
    }

    private void LateUpdate()
    {
        if (warmup.Count == 0) return;
        using (WarmMarker.Auto())
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 0.001;
            // 每帧最多四个，单次实例化不可拆分，超过预算则下一帧继续。
            for (int i = 0; i < 4 && warmup.Count > 0; i++)
            {
                var request = warmup.Peek();
                if (!WarmOne(request.prefab, request.count)) warmup.Dequeue();
                if (Time.realtimeSinceStartupAsDouble >= deadline) break;
            }
        }
    }

    /// <summary>取池的单例，场景里还没有就新建一个挂在场景根。</summary>
    private static VfxPool EnsureInstance()
    {
        if (instance != null) return instance;

        GameObject go = new GameObject("[VfxPool]");
        instance = go.AddComponent<VfxPool>();
        return instance;
    }

    /// <summary>从该预制体的空闲栈取一个实例，落位、设置缩放、激活并播放。prefab 预制体，pos 位置，rot 朝向，scale 世界缩放。</summary>
    private GameObject PlayInternal(GameObject prefab, Vector3 pos, Quaternion rot, Vector3 scale, float playbackSpeed)
    {
        if (prefab == null) return null;
        var stack = Bucket(prefab);
        GameObject fx = null;
        while (stack.Count > 0 && fx == null) fx = stack.Pop();
        if (fx == null) fx = Create(prefab);
        if (fx == null) return null;

        fx.transform.SetPositionAndRotation(pos, rot);
        fx.transform.localScale = scale;
        fx.SetActive(true);

        fx.GetComponent<VfxInstance>().Replay(prefab, this, playbackSpeed);

        return fx;
    }

    /// <summary>新建一个池化实例：实例化后先失活，并把子粒子系统的 stopAction 改成 None 以便复用。prefab 要实例化的特效。</summary>
    private GameObject Create(GameObject prefab)
    {
        if (prefab == null) return null;
        using var sample = CreateMarker.Auto();
        // Use the non-generic overload so a malformed serialized reference cannot
        // throw InvalidCastException inside Unity's generic Instantiate<T> cast.
        GameObject fx = Object.Instantiate((Object)prefab, transform) as GameObject;
        if (fx == null)
        {
            Debug.LogError($"[VfxPool] 特效引用不是 GameObject 预制体：{prefab.name}", prefab);
            return null;
        }
        fx.name = prefab.name + " (vfx)";
        fx.SetActive(false);

        if (!fx.TryGetComponent(out VfxInstance playback)) playback = fx.AddComponent<VfxInstance>();
        playback.Prepare();
        created.TryGetValue(prefab, out int count);
        created[prefab] = count + 1;
        return fx;
    }

    /// <summary>回收实例：失活后按来源预制体放回对应的空闲栈。fx 要回收的实例，prefab 它来自哪个预制体。</summary>
    internal void Release(GameObject fx, GameObject prefab)
    {
        if (fx == null) return;
        // 池子可能已经在场景卸载或退出播放模式时销毁。此时不能再访问
        // transform，也不能把实例压回已失效的字典，直接结束回收即可。
        if (this == null)
        {
            return;
        }
        if (prefab == null) return;
        try
        {
            // 技能的光波会被挂到角色身上跟随（见 PlayerSkillState.SpawnFx），回收时必须先还回池容器，
            // 否则这些实例会一直挂在角色下面，角色被销毁时连池子一起被带走。
            fx.transform.SetParent(transform, false);
            fx.SetActive(false);
            if (idle.TryGetValue(prefab, out Stack<GameObject> stack)) stack.Push(fx);
        }
        catch (MissingReferenceException)
        {
            // 场景卸载与播放模式退出期间，池或特效可能在这一帧被 Unity 销毁。
            // 这时实例已经不需要回池，安全忽略即可。
        }
    }
}
