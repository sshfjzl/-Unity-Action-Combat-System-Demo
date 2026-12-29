using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

/// <summary>伤害数值的唯一计算入口。把"原始伤害描述"换算成"实际掉多少血"。做成 static class 是因为它没有任何状态：不挂物体、不存数据、不依赖帧，输入相同必然输出相同的值（除了暴击那一处随机）。这样任何地方都能直接 DamagePipeline.Calculate(...) 调用，也不用担心场景里有几个实例。计算顺序固定为：暴击 → 抗性 → 取整。目前前两步都是纯乘法，谁先谁后结果一样；但将来若加入"固定减伤"（如护甲直接减 5 点），顺序就会显著影响结果，届时必须在此处定死顺序并写进注释。</summary>
public static class DamagePipeline
{
    #region 调试开关

    /// <summary>编辑器内每次命中输出一行结算信息。</summary>
    public static bool Verbose = true;

    #endregion

    #region Log：所有伤害日志的唯一出口

    /// <summary>输出一条伤害计算日志。统一从这一个口子出，是为了以后想改格式、加时间戳、或者只对某个目标打日志时只改这里一处。（参数 msg：要输出的日志内容，调用方负责拼好前缀（如 [伤害]）。）</summary>
    [Conditional("UNITY_EDITOR")]
    private static void Log(string msg)
    {
        UnityEngine.Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", msg);
    }

    #endregion

    #region Calculate：暴击 → 抗性 → 取整

    /// <summary>根据伤害描述与受击方的抗性表，算出最终实际扣血量。（参数 info：这一刀的基础值、暴击率、暴击倍率、伤害类型。通常由武器判定命中时现场 new 出来；resistTable：受击方的抗性表，键是伤害类型、值是抗性比例（正数减伤、负数增伤）。传 null 或空表表示"什么都不抗"，所有类型倍率按 1.0 处理。）</summary>
    public static float Calculate(DamageInfo info, Dictionary<DamageType, float> resistTable)
    {
        return Calculate(info, resistTable, out _);
    }

    /// <summary>同上，额外告诉调用方"这一下有没有暴击"。伤害数字要拿它决定字号，所以暴击判定必须从这里出来 ——
    /// 不能让订阅方自己再摇一次骰子，否则数字显示"暴击"而伤害没暴击，两边对不上。
    /// (参数 isCrit：输出，true 表示这次走了暴击倍率)</summary>
    public static float Calculate(DamageInfo info, Dictionary<DamageType, float> resistTable, out bool isCrit)
    {
        float value = info.baseDamage;
        isCrit = Random.value < info.critRate;
        if (isCrit) value *= info.critMultiplier;

        float resist = 0f;
        if (resistTable != null && resistTable.TryGetValue(info.type, out float r))
        {
            resist = r;
        }
        value *= (1f - resist);
        float final = Mathf.RoundToInt(value);
        if (Verbose)
            Log($"[伤害] {info.type} 基础 {info.baseDamage} 暴击 {isCrit} 抗性 {resist:P0} 最终 {final}");
        return final;
    }

    #endregion
}
