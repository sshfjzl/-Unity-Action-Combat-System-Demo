using UnityEngine;

/// <summary>敌人怒气。只在受到攻击时增长，敌人自身攻击不会增长。</summary>
[DisallowMultipleComponent]
public sealed class EnemyRage : MonoBehaviour
{
    [Tooltip("怒气上限。达到上限后允许释放敌人大招。")][SerializeField, Min(1f)] private float maxRage = 100f;
    [Tooltip("当前怒气。")][SerializeField, Min(0f)] private float currentRage;
    [Tooltip("达到怒气需求后是否自动允许 PulseWave 大招。")][SerializeField] private bool requireFullRage = true;
    private Health health;
    public float MaxRage => maxRage;
    public float CurrentRage => currentRage;
    public float Normalized => maxRage > 0f ? Mathf.Clamp01(currentRage / maxRage) : 0f;
    public bool IsReady => !requireFullRage || currentRage >= maxRage - .001f;

    private void Awake() { health = GetComponent<Health>(); if (health != null) health.OnDamaged += OnDamaged; }
    private void OnDestroy() { if (health != null) health.OnDamaged -= OnDamaged; }
    private void OnDamaged(float amount, DamageType type, GameObject attacker)
    {
        if (attacker == null || amount <= 0f) return;
        // OnDamaged 只在实际扣血后触发，因此多段技能每一跳都会单独增加一次。
        Add(health != null ? health.LastDamageRageGain : 0f);
    }
    public void Add(float amount) => currentRage = Mathf.Clamp(currentRage + Mathf.Max(0f, amount), 0f, maxRage);
    public bool TrySpend(float amount) { if (currentRage < amount) return false; currentRage -= amount; return true; }
    public void ResetRage() => currentRage = 0f;
}

