using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// 仅过滤 Inspector 显示，保留切换类型前的数值和引用。
[CustomEditor(typeof(EnemyAttackDefinition)), CanEditMultipleObjects]
public sealed class EnemyAttackDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var style = serializedObject.FindProperty(nameof(EnemyAttackDefinition.style));
        var hidden = new List<string>();
        bool mixed = style.hasMultipleDifferentValues;
        var kind = (EnemyAttackStyle)style.intValue;
        if (mixed || kind != EnemyAttackStyle.Fan)
            hidden.AddRange(new[] { "fanHalfAngle", "fanRadius" });
        if (mixed || kind != EnemyAttackStyle.PulseWave)
            hidden.AddRange(new[] { "lockDuringPulse", "logPulseHits", "pulseWidth", "pulseHeight", "pulseCount", "pulseInterval" });
        if (mixed || kind == EnemyAttackStyle.PulseWave || kind == EnemyAttackStyle.ArcaneSlam)
            hidden.AddRange(new[] { "muzzleFxPose", "orbFxPose", "explosionFxPose" });
        if (mixed || kind == EnemyAttackStyle.Basic)
            hidden.AddRange(new[] { "effectPrefab", "effectPose" });
        if (mixed)
            EditorGUILayout.HelpBox("选中了不同类型的招式，仅显示通用参数。", MessageType.Info);
        DrawPropertiesExcluding(serializedObject, hidden.ToArray());
        serializedObject.ApplyModifiedProperties();
    }
}

[CustomEditor(typeof(SkillDefinitionBase), true), CanEditMultipleObjects]
public sealed class PlayerSkillDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var shape = serializedObject.FindProperty("shape");
        var hidden = new List<string>();
        if (shape.hasMultipleDifferentValues || (SkillHitShape)shape.intValue == SkillHitShape.Cone)
            hidden.Add("radius");
        var hold = serializedObject.FindProperty("loopHold");
        if (hold != null && (hold.hasMultipleDifferentValues || hold.floatValue <= 0f))
            hidden.Add("hitEachLoop");
        DrawPropertiesExcluding(serializedObject, hidden.ToArray());
        serializedObject.ApplyModifiedProperties();
    }
}

[CustomEditor(typeof(UltimateDefinition)), CanEditMultipleObjects]
public sealed class UltimateDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var shots = serializedObject.FindProperty("useCameraShots");
        if (shots.hasMultipleDifferentValues || !shots.boolValue)
            DrawPropertiesExcluding(serializedObject, "chargeShotOffset", "chargeShotEuler",
                "ultimateShotOffset", "ultimateShotEuler");
        else
            DrawPropertiesExcluding(serializedObject);
        serializedObject.ApplyModifiedProperties();
    }
}
