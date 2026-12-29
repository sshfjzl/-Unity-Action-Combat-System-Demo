using UnityEngine;

/// <summary>【能量】玩家的能量池：决定大招能不能放。
/// <para>规则：<b>上限 = 大招数据的能量消耗</b>（所以"能量满"就是"大招可用"），
/// 每秒自然恢复 <see cref="regenPerSecond"/> 点，命中回能由各攻击资产分别决定。</para>
/// <para>为什么上限不写在这里：一个角色可能有多套大招数据，能量上限应该跟着那套数据走；
/// 这里只做"当前值 + 恢复 + 扣除"，上限每次实时问 <see cref="PlayerController.UltimateSlot"/>。没配大招数据时退回
/// <see cref="fallbackMax"/>，这样没接大招的角色也不会算出 0 上限。</para>
/// </summary>
public class PlayerEnergy : MonoBehaviour
{
    /// <summary>每秒自然恢复多少点。</summary>
    [Header("能量")]
    [Tooltip("每秒自然恢复多少点能量。")]
    [SerializeField, Min(0f)] private float regenPerSecond = 2f;

    /// <summary>普通攻击命中一次恢复多少点。</summary>

    /// <summary>没有配置大招数据时使用的能量上限。</summary>
    [Tooltip("没配置大招数据时用的能量上限（配了大招就以大招数据里的能量消耗为准）。")]
    [SerializeField, Min(1f)] private float fallbackMax = 100f;

    /// <summary>玩家总控（用来问大招数据里的能量消耗）。</summary>
    private PlayerController controller;

    /// <summary>当前能量。</summary>
    private float current;

    /// <summary>能量上限：优先取大招数据的能量消耗，没有就退回 <see cref="fallbackMax"/>。</summary>
    public float Max
    {
        get
        {
            if (controller != null && controller.UltimateSlot != null)
            {
                float cost = controller.UltimateSlot.EnergyCost;
                if (cost > 0f) return cost;
            }

            return Mathf.Max(1f, fallbackMax);
        }
    }

    /// <summary>当前能量。</summary>
    public float Current => current;

    /// <summary>当前能量占上限的比例（0~1），给 UI 画能量条用。</summary>
    public float Normalized => Max > 0f ? Mathf.Clamp01(current / Max) : 0f;

    /// <summary>是否已经满能量（= 大招可用）。</summary>
    public bool IsFull => current >= Max - 0.001f;

    /// <summary>初始化：取总控，并把能量直接补满 —— 开局就能放一次大，手感比"先攒 50 秒"好。</summary>
    private void Awake()
    {
        controller = GetComponent<PlayerController>();
        current = Max;
    }

    /// <summary>每秒自然恢复。</summary>
    private void Update()
    {
        if (regenPerSecond <= 0f) return;
        if (current >= Max) return;

        current = Mathf.Min(Max, current + regenPerSecond * Time.deltaTime);
    }

    /// <summary>能量是否够一次消耗。
    /// <para>参数 amount：想花掉的能量；用 0.001 的容差，避免浮点累加导致"满了却差一点点"。</para></summary>
    /// <param name="amount">想花掉的能量点数。</param>
    public bool HasEnough(float amount)
    {
        if (amount <= 0f) return true;
        return current >= amount - 0.001f;
    }

    /// <summary>增加能量（自动夹到上限）。
    /// <para>参数 amount：加多少点；小于等于 0 时直接返回。</para></summary>
    /// <param name="amount">增加的能量点数。</param>
    public void Add(float amount)
    {
        if (amount <= 0f) return;
        current = Mathf.Min(Max, current + amount);
    }

    /// <summary>尝试扣能量：够就扣掉并返回 true，不够返回 false 且一点不扣。
    /// <para>参数 amount：想扣的点数。</para></summary>
    /// <param name="amount">要扣除的能量点数。</param>
    public bool TrySpend(float amount)
    {
        if (!HasEnough(amount)) return false;

        current = Mathf.Max(0f, current - Mathf.Max(0f, amount));
        return true;
    }

    /// <summary>普通攻击命中一次的回能（由 <see cref="WeaponBlade"/> 在伤害结算成功后调用）。</summary>
}
