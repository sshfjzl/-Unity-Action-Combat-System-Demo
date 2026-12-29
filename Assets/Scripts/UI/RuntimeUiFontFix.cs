using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

public static class RuntimeUiFontFix
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Apply()
    {
        GameObject hud = GameObject.Find("CombatHUDCanvas");
        if (hud != null && hud.GetComponent<CombatHudCanvas>() == null)
            hud.AddComponent<CombatHudCanvas>();
        Font font = Resources.Load<Font>("RuntimeUIFont");
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
        {
            if (canvas == null) continue;
            canvas.enabled = true;
            RectTransform root = canvas.transform as RectTransform;
            if (root != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                root.localScale = Vector3.one;
        }
        if (font == null) return;
        foreach (Text text in Object.FindObjectsByType<Text>(FindObjectsInactive.Include))
        {
            if (text == null) continue;
            text.enabled = true;
            text.font = font;
            Color color = text.color;
            color.a = Mathf.Max(color.a, 1f);
            text.color = color;
        }
    }
}
