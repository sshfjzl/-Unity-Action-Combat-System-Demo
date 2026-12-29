using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>EnemyController Inspector. Keeps Unity's field order while supplying reliable labels and tooltips for partial-class fields.</summary>
[CustomEditor(typeof(EnemyController)), CanEditMultipleObjects]
public sealed class EnemyControllerEditor : Editor
{
    private readonly Dictionary<string, GUIContent> labels = new Dictionary<string, GUIContent>();

    private void OnEnable()
    {
        labels.Clear();
        foreach (var field in typeof(EnemyController).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (field.IsStatic) continue;
            var inspectorName = field.GetCustomAttribute<InspectorNameAttribute>();
            var tooltip = field.GetCustomAttribute<TooltipAttribute>();
            if (inspectorName != null || tooltip != null)
            {
                var displayName = inspectorName != null ? inspectorName.displayName : ObjectNames.NicifyVariableName(field.Name);
                labels[field.Name] = new GUIContent(displayName, tooltip != null ? tooltip.tooltip : string.Empty);
            }
        }

        // These two entries are intentionally explicit so a stale serialized script or a partial-class
        // reflection edge case cannot remove their Inspector help text.
        labels["defenseDecayMultiplier"] = new GUIContent(
            "防御概率衰减倍率 / Defense Decay Multiplier",
            "成功触发闪避、完美闪避或弹反后，下一次防御总概率乘此倍率。0.8 表示降低 20%。2 秒内再次成功防御会继续相乘。\n范围：0～1。");
        labels["defenseDecayDuration"] = new GUIContent(
            "防御概率衰减持续时间 / Defense Decay Duration",
            "防御概率衰减持续时间，单位为秒。普通命中不会重置，只有再次成功防御才会刷新计时。");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var field = serializedObject.GetIterator();
        bool enterChildren = true;
        while (field.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (!labels.TryGetValue(field.name, out var label))
            {
                using (new EditorGUI.DisabledScope(field.name == "m_Script"))
                    EditorGUILayout.PropertyField(field, true);
                continue;
            }

            EditorGUILayout.PropertyField(field, label, true);
            if (field.name == "defenseDecayMultiplier" || field.name == "defenseDecayDuration")
            {
                EditorGUILayout.LabelField(label.tooltip, EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(3f);
            }
        }
        serializedObject.ApplyModifiedProperties();
    }
}
