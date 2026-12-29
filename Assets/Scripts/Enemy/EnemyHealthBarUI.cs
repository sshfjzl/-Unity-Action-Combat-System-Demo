using UnityEngine;
using UnityEngine.UI;

/// <summary>敌人血量、韧性和怒气 UI 绑定器。所有 Canvas 和 Image 均由场景手动创建。</summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class EnemyHealthBarUI : MonoBehaviour
{
    [Header("数据源")]
    [Tooltip("敌人的 Health。")][SerializeField] private Health health;
    [Tooltip("敌人的 CombatDefense。")][SerializeField] private CombatDefense defense;
    [Tooltip("敌人的 EnemyRage。")][SerializeField] private EnemyRage rage;
    [Tooltip("敌人的 EnemyController，用于判断是否有目标。")][SerializeField] private EnemyController enemy;
    [Header("UI 引用")]
    [SerializeField] private Canvas canvas;
    [SerializeField] private Image hpFill;
    [SerializeField] private Image hpDelayed;
    [SerializeField] private Image poiseFill;
    [SerializeField] private Image rageFill;
    [Tooltip("怒气为 0 时的填充颜色。图片资源只提供形状，实际颜色由此字段控制。")][SerializeField] private Color rageStartColor = new Color(1f, 0.956f, 0f, 1f);
    [Tooltip("怒气达到上限时的填充颜色。默认是暗红色。")][SerializeField] private Color rageFullColor = new Color(0.667f, 0.016f, 0f, 1f);
    [Tooltip("可选的怒气红光填充 Image。建议放在 Rage Fill 后面并使用相同的 Fill 设置。留空时脚本会给 Rage Fill 添加红色边缘光。")][SerializeField] private Image rageGlowFill;
    [Tooltip("怒气红光颜色。默认红色。")][SerializeField] private Color rageGlowColor = Color.red;
    [Tooltip("怒气满值时的最大红光透明度。怒气为 0 时透明度为 0。")][SerializeField, Range(0f, 1f)] private float rageGlowMaxAlpha = 0.8f;
    [Tooltip("红光灯光强度。它控制红光颜色的亮度，不是透明度。可填写大于 1 的值。")][SerializeField, Min(0f)] private float rageGlowIntensity = 3f;
    [Tooltip("没有单独 Rage Glow Image 时，Rage Fill 的边缘光宽度。")][SerializeField, Min(0f)] private float rageGlowDistance = 4f;
    [Tooltip("头顶高度。Canvas 的 X/Z 始终跟随敌人。")][SerializeField] private float height = 2.4f;
    [SerializeField, Min(0f)] private float hideDelay = 2f;
    [Tooltip("距离补偿基准距离。血条在这个距离下使用 Base Scale。")][SerializeField, Min(0.01f)] private float referenceDistance = 10f;
    [Tooltip("Canvas 在基准距离下的世界缩放。")][SerializeField, Min(0.00001f)] private float baseScale = 0.01f;
    private float delayedHp = 1f, lastHp = 1f, lastHit = -999f;
    private bool subscribed;
    private Outline rageOutline;
    private void Awake() { Resolve(); }
    private void OnEnable() { Resolve(); Subscribe(); if (canvas != null) canvas.enabled = !Application.isPlaying; }
    private void OnDisable() => Unsubscribe();
    private void OnDestroy() => Unsubscribe();
    private void Resolve() { if (health == null) health=GetComponentInParent<Health>(); if (defense == null && health != null) defense=health.Defense; if (rage == null) rage=GetComponentInParent<EnemyRage>(); if (enemy == null) enemy=GetComponentInParent<EnemyController>(); if (rageGlowFill == null && rageFill != null) rageOutline = rageFill.GetComponent<Outline>(); }
    private void Subscribe() { if (!subscribed && health != null) { health.OnDamaged += HandleDamaged; subscribed=true; } }
    private void Unsubscribe() { if (subscribed && health != null) health.OnDamaged -= HandleDamaged; subscribed=false; }
    private void HandleDamaged(float amount, DamageType type, GameObject attacker) { if (amount <= 0f) return; lastHit=Time.time; if (canvas != null) canvas.enabled=true; }
    private void Update()
    {
        if (health == null || defense == null) return;
        if (canvas != null && enemy != null) canvas.transform.position = enemy.transform.position + Vector3.up * height;
        if (canvas != null && Camera.main != null)
        {
            canvas.worldCamera = Camera.main;
            Vector3 toCamera = Camera.main.transform.position - canvas.transform.position;
            if (toCamera.sqrMagnitude > 0.0001f) canvas.transform.rotation = Quaternion.LookRotation(-toCamera, Vector3.up);
            float distance = Mathf.Max(0.01f, toCamera.magnitude);
            canvas.transform.localScale = Vector3.one * (baseScale * distance / referenceDistance);
        }
        float hp=health.MaxHp>0?Mathf.Clamp01(health.CurrentHp/health.MaxHp):0f;
        if(hp<lastHp) lastHit=Time.time; if(hp>lastHp) delayedHp=hp; lastHp=hp;
        Set(hpFill,hp); if(Time.time-lastHit>.7f) delayedHp=Mathf.MoveTowards(delayedHp,hp,8f*Time.deltaTime); Set(hpDelayed,delayedHp);
        Set(poiseFill,defense.MaxPoise>0?defense.CurrentPoise/defense.MaxPoise:0f);
        float rageValue = rage != null ? rage.Normalized : 0f;
        Set(rageFill, rageValue);
        ApplyRageColor(rageValue);
        ApplyRageGlow(rageValue);
        if(canvas!=null)
        {
            if (!Application.isPlaying) canvas.enabled = true;
            else canvas.enabled=!health.IsDead && Time.time-lastHit<=hideDelay;
        }
    }
    private void ApplyRageColor(float value)
    {
        if (rageFill == null) return;
        float t = Mathf.Clamp01(value);
        Color color = Color.Lerp(rageStartColor, rageFullColor, t);
        // 保留 Image 原本的透明度，避免用颜色控制时意外改变 UI 显示层级。
        color.a = rageFill.color.a <= 0f ? 1f : rageFill.color.a;
        rageFill.color = color;
    }
    private void ApplyRageGlow(float value)
    {
        float alpha = Mathf.Clamp01(value) * rageGlowMaxAlpha;
        if (rageGlowFill != null)
        {
            rageGlowFill.fillAmount = value;
            Color c = rageGlowColor * (Mathf.Clamp01(value) * rageGlowIntensity);
            c.a = alpha;
            rageGlowFill.color = c;
            return;
        }

        if (rageFill == null) return;
        if (rageOutline == null) rageOutline = rageFill.GetComponent<Outline>();
        if (rageOutline == null && rageGlowDistance > 0f)
            rageOutline = rageFill.gameObject.AddComponent<Outline>();
        if (rageOutline == null) return;
        Color glow = rageGlowColor * (Mathf.Clamp01(value) * rageGlowIntensity);
        glow.a = alpha;
        rageOutline.effectColor = glow;
        int pixels = Mathf.Max(1, Mathf.RoundToInt(rageGlowDistance));
        rageOutline.effectDistance = new Vector2(pixels, pixels);
        rageOutline.useGraphicAlpha = true;
        rageOutline.enabled = alpha > 0.001f && value > 0.001f;
    }
    private static void Set(Image image,float value){if(image!=null)image.fillAmount=Mathf.Clamp01(value);}
}
