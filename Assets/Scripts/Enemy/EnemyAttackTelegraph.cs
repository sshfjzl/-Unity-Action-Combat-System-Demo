using UnityEngine;

/// <summary>敌人技能前摇的提示圈。圆圈竖直朝向目标，颜色从红色过渡到黄色，表示施法窗口正在结束。</summary>
public sealed class EnemyAttackTelegraph : MonoBehaviour
{
    [Tooltip("前摇提示圈半径（米）。敌人开始施法时会读取 Enemy Controller 的 Telegraph Radius 覆盖此值。")]
    [SerializeField] private float radius = 1.35f;
    [Tooltip("提示圈沿水平方向朝目标偏移的距离（米）。施法时由 Telegraph Forward Offset 覆盖。")]
    [SerializeField] private float forwardOffset = 1.2f;
    [Tooltip("提示圈的线段数量，最少 16 段。数值越大，圆弧越平滑。")]
    [SerializeField] private int segments = 48;

    private LineRenderer line;
    private Material ringMaterial;

    private void OnDestroy()
    {
        if (ringMaterial != null) Destroy(ringMaterial);
    }
    private float startedAt;
    private float duration;
    private bool visible;
    private Transform target;

    public float Radius => radius;

    public void SetShape(float newRadius, float newForwardOffset)
    {
        radius = Mathf.Max(0.1f, newRadius);
        forwardOffset = newForwardOffset;
    }

    private void Awake()
    {
        line = GetComponent<LineRenderer>();
        if (line == null) line = gameObject.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = true;
        line.widthMultiplier = 0.045f;
        line.positionCount = Mathf.Max(16, segments);
        ringMaterial = new Material(Shader.Find("Sprites/Default"));
        line.sharedMaterial = ringMaterial;
        line.enabled = false;
    }

    public void Show(float castDuration, Transform lookTarget = null)
    {
        duration = Mathf.Max(0.01f, castDuration);
        target = lookTarget;
        startedAt = Time.time;
        visible = true;
        line.enabled = true;
        UpdateRing();
    }

    public void Hide()
    {
        visible = false;
        if (line != null) line.enabled = false;
    }

    private void Update()
    {
        if (!visible) return;
        UpdateRing();
        float t = Mathf.Clamp01((Time.time - startedAt) / duration);
        Color color = Color.Lerp(new Color(1f, 0.05f, 0.02f, 0.95f), new Color(1f, 0.8f, 0.05f, 0.95f), t);
        line.startColor = color;
        line.endColor = color;
    }

    private void UpdateRing()
    {
        Vector3 normal = target != null ? target.position - transform.position : transform.forward;
        normal.y = 0f;
        if (normal.sqrMagnitude < 0.001f) normal = transform.forward;
        normal.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, normal).normalized;
        Vector3 center = transform.position + normal * forwardOffset;
        center.y += 1.2f;
        int count = line.positionCount;
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2f / count;
            line.SetPosition(i, center + Vector3.up * (Mathf.Cos(angle) * radius) + side * (Mathf.Sin(angle) * radius));
        }
    }
}
