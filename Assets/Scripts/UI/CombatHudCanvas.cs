using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>独立 Canvas 的玩家 HUD 绑定器。Canvas 和所有 UI 子物体都由场景手动创建并拖拽。</summary>
[DisallowMultipleComponent]
public sealed class CombatHudCanvas : MonoBehaviour
{
    [Header("数据源")]
    [Tooltip("直接拖入场景中的 Player 对象。脚本会从它自动读取 Health 和 PlayerEnergy。")][SerializeField] private PlayerController player;
    [Tooltip("玩家 Health 组件。")][SerializeField] private Health playerHealth;
    [Tooltip("玩家能量组件。留空时从 Player 自动读取。")][SerializeField] private PlayerEnergy playerEnergy;

    [Header("玩家 UI 引用")]
    [Tooltip("常驻的 Q 能量与 E、R 冷却图标。拖入画布下的 SkillHUD。")]
    [SerializeField] private PlayerSkillHud skillHud;
    [Tooltip("固定宽度的血条框。血条填充物应当是它的子物体。")][SerializeField] private RectTransform hpFrame;
    [Tooltip("当前血量填充 Image。必须是 HP Frame 的子物体。")][SerializeField] private Image hpFill;
    [Tooltip("延迟扣除填充 Image。必须是 HP Frame 的子物体。")][SerializeField] private Image hpDelayed;
    [Tooltip("玩家血量文字，可选。")][SerializeField] private Text hpText;
    [Tooltip("如果使用 TextMeshPro，请拖入这里。")][SerializeField] private TMP_Text hpTextTMP;
    [Tooltip("固定宽度的能量条框。能量填充物应当是它的子物体。")][SerializeField] private RectTransform energyFrame;
    [Tooltip("能量填充 Image。必须是 Energy Frame 的子物体。")][SerializeField] private Image energyFill;
    [Tooltip("玩家能量文字，可选。")][SerializeField] private Text energyText;
    [Tooltip("如果使用 TextMeshPro，请拖入这里。")][SerializeField] private TMP_Text energyTextTMP;
    [Tooltip("延迟层开始缩减前的等待时间。")][SerializeField, Min(0f)] private float delayedWait = .7f;
    [Tooltip("延迟层缩减速度。")][SerializeField, Min(0f)] private float delayedSpeed = 8f;

    private float delayedHp = 1f, lastHp = 1f, lastHitAt = -999f;

    private void Awake() => ResolveDataSources();

    private void LateUpdate()
    {
        if (skillHud == null || player == null) return;
        if (playerEnergy != null) skillHud.ShowEnergy(playerEnergy.Normalized, playerEnergy.IsFull);

        var e = player.SkillSlot;
        var r = player.DashSkillSlot;
        skillHud.ShowCooldowns(
            player.PlayerSkillState?.Remaining(e) ?? 0f, e != null ? e.Cooldown : 0f,
            player.PlayerDashSkillState?.Remaining(r) ?? 0f, r != null ? r.Cooldown : 0f);
    }

    private static void SetFill(RectTransform fill, float value)
    {
        if (fill == null) return;
        value = Mathf.Clamp01(value);
        fill.anchorMax = new Vector2(value, 1f);
    }

    private void ResolveDataSources()
    {
        if (player == null) player = Object.FindFirstObjectByType<PlayerController>();
        if (player != null)
        {
            if (playerHealth == null) playerHealth = player.Health;
            if (playerEnergy == null) playerEnergy = player.Energy;
        }
        if (hpFrame == null) hpFrame = FindRect("HPFrame");
        if (hpFill == null) hpFill = FindImage("HPFill");
        if (hpDelayed == null) hpDelayed = FindImage("HPDelayed");
        if (hpText == null) hpText = FindText("HPText");
        if (energyFrame == null) energyFrame = FindRect("EnergyFrame");
        if (energyFill == null) energyFill = FindImage("EnergyFill");
        if (energyText == null) energyText = FindText("EnergyText");
    }

    private Transform FindNode(string nodeName)
    {
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
            if (t.name == nodeName) return t;
        return null;
    }
    private RectTransform FindRect(string nodeName) => FindNode(nodeName) as RectTransform;
    private Image FindImage(string nodeName) { Transform t = FindNode(nodeName); return t != null ? t.GetComponent<Image>() : null; }
    private Text FindText(string nodeName) { Transform t = FindNode(nodeName); return t != null ? t.GetComponent<Text>() : null; }

    private void Update()
    {
        ResolveDataSources();
        if (playerHealth == null || playerEnergy == null) return;
        float hp = playerHealth.MaxHp > 0f ? Mathf.Clamp01(playerHealth.CurrentHp / playerHealth.MaxHp) : 0f;
        if (hp < lastHp) lastHitAt = Time.time;
        if (hp > lastHp) delayedHp = hp;
        lastHp = hp;
        if (hpFill != null)
            hpFill.color = hp > 2f / 3f ? Color.green : hp > 1f / 3f ? Color.yellow : Color.red;
        SetFill(hpFill != null ? hpFill.rectTransform : null, hp);
        if (Time.time - lastHitAt >= delayedWait) delayedHp = Mathf.MoveTowards(delayedHp, hp, delayedSpeed * Time.deltaTime);
        SetFill(hpDelayed != null ? hpDelayed.rectTransform : null, delayedHp);
        SetFill(energyFill != null ? energyFill.rectTransform : null, playerEnergy.Normalized);
        if (hpText != null) hpText.text = $"{playerHealth.CurrentHp:0}/{playerHealth.MaxHp:0}";
        if (energyText != null) energyText.text = $"{playerEnergy.Current:0}/{playerEnergy.Max:0}";
        if (hpTextTMP != null) hpTextTMP.text = $"{playerHealth.CurrentHp:0}/{playerHealth.MaxHp:0}";
        if (energyTextTMP != null) energyTextTMP.text = $"{playerEnergy.Current:0}/{playerEnergy.Max:0}";
    }

}
