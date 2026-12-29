using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlayerMove)), CanEditMultipleObjects]
public sealed class PlayerMoveEditor : Editor
{
    private readonly Dictionary<string, GUIContent> labels = new Dictionary<string, GUIContent>();

    private void OnEnable()
    {
        labels.Clear();
        foreach (var field in typeof(PlayerMove).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            var label = field.GetCustomAttribute<InspectorNameAttribute>();
            if (label == null) continue;
            var tip = field.GetCustomAttribute<TooltipAttribute>();
            labels[field.Name] = new GUIContent(label.displayName, tip?.tooltip);
        }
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
            switch (field.name)
            {
                case "consecutiveDodgeStaminaCost":
                case "perfectDodgeStaminaCost":
                case "minimumDodgeCostRatio":
                    EditorGUILayout.LabelField(label.tooltip, EditorStyles.wordWrappedMiniLabel);
                    EditorGUILayout.Space(3f);
                    break;
            }
        }
        serializedObject.ApplyModifiedProperties();
    }
}
