using System.Collections.Generic;
using UnityEngine;

/// <summary>法术弹专用池。只做存取，重置逻辑全在 OnSpawn 里。容器必须挂在场景根下的独立物体上，不能是敌人的子物体：否则球会继承敌人的 transform，敌人一转身球就跟着变形、一移动球就抖。</summary>
public class SpellOrbPool
{
    /// <summary>池化的法球预制体，所有实例都由它复制。</summary>
    private readonly SpellOrb prefab;
    /// <summary>池容器的场景根节点，实例挂这里才不会跟随角色。</summary>
    private readonly Transform root;
    /// <summary>空闲实例栈，用完的法球压回来复用。</summary>
    private readonly Stack<SpellOrb> idle = new Stack<SpellOrb>();

    /// <summary>参数 prefab：法术弹预制体；prewarm：预热数量。按"最长存活时间 / 射击间隔"估算同时最多几颗在飞。预热的作用是把首次实例化的开销挪到进场景时，避免第一次开火卡一下；root：池容器，必须是场景根下的独立物体。</summary>
    public SpellOrbPool(SpellOrb prefab, int prewarm, Transform root)
    {
        this.prefab = prefab;
        this.root = root;

        for (int i = 0; i < prewarm; i++)
        {
            idle.Push(Create());
        }
    }

    /// <summary>造一个新的并接好归还回调。预热和池空时都走这里。</summary>
    private SpellOrb Create()
    {
        SpellOrb orb = Object.Instantiate(prefab, root);
        orb.name = prefab.name + " (pooled)";
        orb.OnRelease = Release;
        orb.gameObject.SetActive(false);
        return orb;
    }

    /// <summary>取一颗。只是先落位，真正的发射点由随后的 Launch 方法决定。</summary>
    public SpellOrb Get(Vector3 pos, Quaternion rot)
    {
        SpellOrb orb = idle.Count > 0 ? idle.Pop() : Create();
        orb.OnSpawn(pos, rot);
        return orb;
    }

    /// <summary>回收。SpellOrb 已经在 OnDespawn 里把自己隐藏了。</summary>
    private void Release(SpellOrb orb)
    {
        if (orb == null) return;
        orb.OnDespawn();
        idle.Push(orb);
    }
}
