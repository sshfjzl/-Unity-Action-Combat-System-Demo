#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CombatDefense)), CanEditMultipleObjects]
public sealed class CombatDefenseEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        SerializedProperty iterator = serializedObject.GetIterator();
        bool enterChildren = true;
        while (iterator.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (iterator.name == "m_Script")
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(iterator);
                continue;
            }
            if (iterator.name == "maxPoise") Draw(iterator, "韧性上限 / Max Poise", "初始韧性和韧性上限。降至 0 时进入昏厥，昏厥结束后回满。", false);
            else if (iterator.name == "poiseRecoveryDelay") Draw(iterator, "韧性恢复延迟 / Poise Recovery Delay", "最近一次损失韧性后，等待多少秒才开始恢复。", false);
            else if (iterator.name == "poiseRecoveryPerSecond") Draw(iterator, "韧性每秒恢复 / Poise Recovery Per Second", "恢复开始后每秒恢复的韧性点数。该值为 0 时关闭自动恢复。", true);
            else if (iterator.name == "staggerDuration") Draw(iterator, "破韧昏厥时长 / Stagger Duration", "韧性耗尽后的昏厥持续时间。", false);
            else if (iterator.name == "staggerRecoveryLeadTime") Draw(iterator, "昏厥结束前韧性恢复时间 / Stagger Recovery Lead Time", "昏厥结束前开始恢复韧性的时间。结束时刚好回满。", true);
            else if (iterator.name == "parryPoiseDamage") Draw(iterator, "弹反韧性伤害 / Parry Poise Damage", "弹反成功造成的韧性伤害。", false);
            else if (iterator.name == "parryInterruptChance") Draw(iterator, "弹反打断概率 / Parry Interrupt Chance", "弹反成功后实际打断施法的概率。韧性扣除始终发生。", true);
            else if (iterator.name == "parryFreezeDuration") Draw(iterator, "弹反顿帧时长 / Parry Freeze Duration", "弹反成功后玩家和敌人同时停止的时间（秒）。", true);
            else if (iterator.name == "parryShakeStrength") Draw(iterator, "弹反震屏强度 / Parry Shake Strength", "弹反成功时镜头冲击的位移强度。", true);
            else if (iterator.name == "parryShakeDuration") Draw(iterator, "弹反震屏时长 / Parry Shake Duration", "镜头冲击从强到弱并回到原轨道的时间（秒）。", true);
            else if (iterator.name == "parryWhiteFlashDuration") Draw(iterator, "弹反白闪时长 / Parry White Flash Duration", "弹反成功时覆盖屏幕的白光持续时间（秒）。", true);
            else if (iterator.name == "parryWhiteFlashBrightness") Draw(iterator, "弹反白闪亮度 / Parry White Flash Brightness", "只有暴击弹反才显示白闪。该值控制白光透明度。", true);
            else EditorGUILayout.PropertyField(iterator, true);
        }
        serializedObject.ApplyModifiedProperties();
    }

    private static void Draw(SerializedProperty property, string label, string tooltip, bool alwaysShowDescription)
    {
        EditorGUILayout.PropertyField(property, new GUIContent(label, tooltip), true);
        if (alwaysShowDescription)
        {
            EditorGUILayout.HelpBox(label + "\n" + tooltip, MessageType.Info);
            EditorGUILayout.Space(2f);
        }
    }
}
#endif
