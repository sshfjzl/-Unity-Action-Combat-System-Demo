using UnityEngine;
using UnityEngine.UI;

/// <summary>用 5 个 Image 段组成头像矩形韧性条，不绘制网格。顺序从上边中点向右开始。</summary>
[DisallowMultipleComponent]
public sealed class PoiseRingSegments : MonoBehaviour
{
    [Tooltip("场景中的 Player 对象。")][SerializeField] private PlayerController player;
    [Tooltip("玩家的 CombatDefense。留空时从 Player 的 Health 获取。")][SerializeField] private CombatDefense defense;
    [Header("按顺序绑定 5 段")]
    [Tooltip("上边中点到右上角的填充段。")][SerializeField] private Image topRight;
    [Tooltip("右边从上到下的填充段。")][SerializeField] private Image right;
    [Tooltip("下边从右到左的填充段。")][SerializeField] private Image bottom;
    [Tooltip("左边从下到上的填充段。")][SerializeField] private Image left;
    [Tooltip("上边左上角到中点的填充段。")][SerializeField] private Image topLeft;

    private void Update()
    {
        if (defense == null && player != null && player.Health != null) defense = player.Health.Defense;
        if (defense == null || defense.MaxPoise <= 0f) return;
        float value = Mathf.Clamp01(defense.CurrentPoise / defense.MaxPoise);
        Set(topRight, value * 5f);
        Set(right, value * 5f - 1f);
        Set(bottom, value * 5f - 2f);
        Set(left, value * 5f - 3f);
        Set(topLeft, value * 5f - 4f);
    }

    private static void Set(Image image, float value)
    {
        if (image == null) return;
        image.fillAmount = Mathf.Clamp01(value);
    }
}
