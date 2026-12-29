using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>只负责显示。能量与冷却均来自战斗系统，打断返还冷却时同步更新。</summary>
[DisallowMultipleComponent]
public sealed class PlayerSkillHud : MonoBehaviour
{
    [Serializable]
    public sealed class CooldownIcon
    {
        [Tooltip("从正上方开始顺时针恢复亮度的圆环，下层暗环始终保留。")]
        public Image restoredRing;
        [Tooltip("就绪时显示按键，冷却时显示剩余秒数。")]
        public Text label;

        private int lastTenths = -1;

        public void Show(string key, float remaining, float duration)
        {
            restoredRing.fillAmount = duration > 0f ? 1f - Mathf.Clamp01(remaining / duration) : 1f;
            int tenths = Mathf.CeilToInt(remaining * 10f);
            if (tenths == lastTenths) return;
            lastTenths = tenths;
            label.text = tenths > 0
                ? (tenths / 10f).ToString("0.0", CultureInfo.InvariantCulture)
                : key;
        }
    }

    [Header("Q · 大招能量")]
    [Tooltip("未充满时的圆环和字母颜色。")]
    [SerializeField] private Color chargingColor = new Color(.76f, .76f, .76f);
    [Tooltip("能量充满时的圆环和字母颜色。")]
    [SerializeField] private Color readyColor = Color.white;
    [Tooltip("Q 的空心圆环。")]
    [SerializeField] private Image energyRing;
    [Tooltip("Q 圆内从下向上填充的白色半透明圆片，可在 Image 的 Color 中调整透明度。")]
    [SerializeField] private Image energyFill;
    [Tooltip("Q 的居中字母。")]
    [SerializeField] private Text energyLabel;

    [Header("E / R · 技能冷却")]
    [Tooltip("E 技能的顺时针亮环和倒计时文字。")]
    [SerializeField] private CooldownIcon skill;
    [Tooltip("R 突刺技能的顺时针亮环和倒计时文字。")]
    [SerializeField] private CooldownIcon dash;

    public void ShowEnergy(float normalized, bool full)
    {
        energyFill.fillAmount = full ? 1f : normalized;
        energyRing.color = energyLabel.color = full ? readyColor : chargingColor;
    }

    public void ShowCooldowns(float eRemaining, float eDuration, float rRemaining, float rDuration)
    {
        skill.Show("E", eRemaining, eDuration);
        dash.Show("R", rRemaining, rDuration);
    }
}
