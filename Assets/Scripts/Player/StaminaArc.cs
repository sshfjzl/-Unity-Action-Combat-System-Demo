using UnityEngine;
using UnityEngine.UI;

/// <summary>屏幕中心右侧的体力弧。仅改变体力时重建网格，淡出交给 CanvasRenderer。</summary>
public sealed class StaminaArc : MaskableGraphic
{
    private const float Span = 120f;
    private const float Radius = 115f;
    private const float Width = 10f;
    private const float Border = 1.5f;
    private const float FadeSeconds = 1.35f;
    private float ratio = -1f;
    private float opacity;
    private GameObject hudRoot;

    public static StaminaArc Create()
    {
        var root = new GameObject("Stamina HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1f;

        var go = new GameObject("Stamina Arc", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(root.transform, false);
        var arc = go.AddComponent<StaminaArc>();
        arc.hudRoot = root;
        arc.raycastTarget = false;
        arc.rectTransform.sizeDelta = Vector2.one * 250f;
        arc.rectTransform.anchoredPosition = new Vector2(125f, -35f);
        arc.canvasRenderer.SetAlpha(0f);
        return arc;
    }

    public void Refresh(PlayerMove move, State state)
    {
        if (state == State.Dead)
        {
            Hide();
            return;
        }
        bool running = state == State.Move && move.IsRunning;
        bool active = state == State.Jump || move.IsJumping || state == State.Plunge || running || state == State.Dodge || state == State.Roll ||
                      Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        if (active) opacity = 1f;
        else if ((state == State.Idle || state == State.Move) && move.CanRecoverStamina)
            opacity = Mathf.MoveTowards(opacity, 0f, Time.deltaTime / FadeSeconds);

        canvasRenderer.SetAlpha(opacity);
        if (opacity <= 0f) return;
        float value = Mathf.Clamp01(move.CurrentStamina / Mathf.Max(1f, move.MaxStamina));
        if (value == ratio) return;
        ratio = value;
        SetVerticesDirty();
    }

    public void Dispose()
    {
        if (hudRoot != null) Destroy(hudRoot);
    }

    public void Hide()
    {
        opacity = 0f;
        canvasRenderer.SetAlpha(0f);
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (ratio < 0f) return;
        const float inner = Radius - Width;
        const float start = -Span / 2f;
        const float cap = Border / (Radius - Width / 2f) * Mathf.Rad2Deg;
        const float usable = Span - 2f * cap;
        Band(mesh, inner - 1f, Radius + 1f, start, Span, new Color32(9, 15, 24, 175));
        Band(mesh, inner, inner + Border, start, Span, Color.white);
        Band(mesh, Radius - Border, Radius, start, Span, Color.white);
        Band(mesh, inner, Radius, start, cap, Color.white);
        Band(mesh, inner, Radius, start + Span - cap, cap, Color.white);
        Color fill = ratio > 2f / 3f ? Color.white :
                     ratio >= 1f / 3f ? new Color32(255, 213, 37, 255) : new Color32(255, 55, 46, 255);
        Band(mesh, inner + Border, Radius - Border, start + cap, usable * ratio, fill);
    }

    private static void Band(VertexHelper mesh, float inner, float outer, float start, float degrees, Color32 tint)
    {
        if (degrees <= 0f) return;
        int steps = Mathf.CeilToInt(degrees);
        for (int i = 0; i <= steps; i++)
        {
            float angle = (start + degrees * i / steps) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            int v = mesh.currentVertCount;
            mesh.AddVert(dir * inner, tint, Vector2.zero);
            mesh.AddVert(dir * outer, tint, Vector2.zero);
            if (i == 0) continue;
            mesh.AddTriangle(v - 2, v, v - 1);
            mesh.AddTriangle(v - 1, v, v + 1);
        }
    }
}
