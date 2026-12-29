using UnityEngine;

/// <summary>池化特效的回收计时器。由 VfxPool 自动添加到实例根节点，不用手动挂。</summary>
public class VfxInstance : MonoBehaviour
{
    /// <summary>这一发里所有粒子系统，重播时统一清空并播放。</summary>
    private ParticleSystem[] systems;
    private float[] originalSpeeds;
    private float originalLife;

    /// <summary>这一发要播多久，由最长的一条粒子系统决定。</summary>
    private float life;

    /// <summary>这套特效从起播到自动回池还剩多少秒。
    /// <para>给"等特效放完再结束"这类逻辑用：技能/攻击动作已经演完，但冲击波还要再飞一会儿，
    /// 这时靠它算出确切终点，而不是随便拍一个延迟数字。</para></summary>
    public float RemainingLife => Mathf.Max(0f, life - timer);

    /// <summary>从重播起累计的时间，到 life 就回池。</summary>
    private float timer;
    /// <summary>是否正在计时，回收后置 false 防止重复归还。</summary>
    private bool running;
    internal uint PlaybackId { get; private set; }
    internal bool IsPlaying(uint id) => running && PlaybackId == id;
    /// <summary>这一发来自哪个预制体，回收时按它归类。</summary>
    private GameObject source;
    /// <summary>所属的特效池，回收时调用它的 Release。</summary>
    private VfxPool pool;

    /// <summary>缓存所有子粒子系统，并算出这一发要播多久（最长的 duration 加粒子寿命）。</summary>
    private void Awake() => Prepare();

    // 池中实例可能尚未激活，提前缓存一次整个粒子层级。
    internal void Prepare()
    {
        if (systems != null) return;
        systems = GetComponentsInChildren<ParticleSystem>(true);
        originalSpeeds = new float[systems.Length];

        float max = 0.1f;
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem.MainModule main = systems[i].main;
            main.stopAction = ParticleSystemStopAction.None;
            main.playOnAwake = false;
            originalSpeeds[i] = main.simulationSpeed;
            float t = main.duration + main.startLifetime.constantMax;
            if (t > max) max = t;
        }
        originalLife = max * 1.2f;
        life = originalLife;
    }

    /// <summary>从头播一次：先清掉上一发的残留粒子再播放，并重置计时。prefab 来源预制体，owner 所属的池，播完用它回收。</summary>
    internal void Replay(GameObject prefab, VfxPool owner, float playbackSpeed = 1f)
    {
        source = prefab;
        pool = owner;
        timer = 0f;
        PlaybackId++;
        running = true;

        // 每次从原始值计算，防止回池后倍率累乘或影响下一次普通播放。
        playbackSpeed = Mathf.Max(0.1f, playbackSpeed);
        life = originalLife / playbackSpeed;
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem ps = systems[i];
            ParticleSystem.MainModule main = ps.main;
            main.simulationSpeed = originalSpeeds[i] * playbackSpeed;
            ps.Clear(false);
            ps.Play(false);
        }
    }

    /// <summary>立刻停止并归还：清掉还在播的粒子，交回池里给别人用。 由 VfxPool.Stop 调用，用在"同一挂点的新特效顶掉旧特效"的场合；重复调用安全（running 已置 false 就直接返回，不会把同一个实例两次压进池）。</summary>
    internal void StopAndRelease()
    {
        if (!running) return;

        running = false;

        foreach (ParticleSystem ps in systems) ps.Clear(false);

        try
        {
            if (pool != null) pool.Release(gameObject, source);
        }
        catch (MissingReferenceException)
        {
            // 场景卸载时 VfxPool 可能先于特效实例销毁，不能让回收计时器继续抛错。
        }
    }

    /// <summary>计时到 life 就归还给池，这是整套池唯一的回收入口。</summary>
    private void Update()
    {
        if (!running) return;

        timer += Time.deltaTime;
        if (timer < life) return;

        running = false;
        try
        {
            if (pool != null) pool.Release(gameObject, source);
        }
        catch (MissingReferenceException)
        {
            // 场景卸载时 VfxPool 可能先于特效实例销毁，不能让回收计时器继续抛错。
        }
    }
}

// 实例回池后可能立即被另一个技能借走。旧状态只能移动或停止自己启动的那一次播放。
internal readonly struct VfxPlayback
{
    private readonly VfxInstance instance;
    private readonly uint id;

    internal VfxPlayback(GameObject fx)
    {
        instance = fx != null ? fx.GetComponent<VfxInstance>() : null;
        id = instance != null ? instance.PlaybackId : 0;
    }

    internal bool Active => instance != null && instance.IsPlaying(id);

    internal void Stop()
    {
        if (Active) instance.StopAndRelease();
    }

    internal void Follow(Vector3 position, Quaternion rotation)
    {
        if (Active) instance.transform.SetPositionAndRotation(position, rotation);
    }
}
