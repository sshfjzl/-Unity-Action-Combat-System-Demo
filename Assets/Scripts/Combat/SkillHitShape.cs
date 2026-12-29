using UnityEngine;

/// <summary>技能的命中形状：决定"打中判定"用哪个物理 API，以及界面上该画什么预览。
/// <para>放在公共位置（而不是塞进某个具体的技能数据类）：所有技能共用这一套形状，
/// 数据资产只挑一个值，判定逻辑只写一份。以后如果有"陷阱/光环"之类不通过
/// <see cref="SkillDefinitionBase"/> 描述的来源，也能直接引用这个枚举。</para>
/// </summary>
public enum SkillHitShape
{
    /// <summary>球形：以"原点 + 朝向前推 Range"为圆心的一次性判定，最常见的爆炸/冲击波。</summary>
    Sphere,

    /// <summary>胶囊：从原点沿朝向拉一段 Range 的柱状判定，适合"突进/横扫一道"。</summary>
    Capsule,

    /// <summary>盒形：沿朝向的长方体判定，宽度 = radius、长度 = range，适合"前方矩形区域"。</summary>
    Box,

    /// <summary>扇形：以原点为顶点、朝向为轴、张开 90°（±45°）的锥形判定，适合"前方扇形 AOE"。</summary>
    Cone,
}

/// <summary>所有技能共用的"按形状找目标"工具：一次查询、一次角度筛选，两个状态类都调它。
/// <para><b>为什么要抽出来：</b>这套 switch 原来写在 <see cref="PlayerSkillState"/> 里，
/// 突刺要改成同样的判定时就得复制一遍 —— 复制出来的第二份必然在下次改判定时被漏掉。
/// 现在数据资产只提供参数（形状/半径/距离/偏移/层），判定本身只有这一份。</para>
/// <para><b>为什么用 NonAlloc：</b>技能生效期间每帧都会尝试结算，每次 new 数组会喂 GC。</para>
/// </summary>
public static class SkillHitDetector
{
    /// <summary>建议的复用数组长度。技能每帧最多处理这么多 Collider，超出的部分这一帧先不管。</summary>
    public const int BufferSize = 32;

    /// <summary>扇形判定的半角（度）。90° 全开 = ±45°。</summary>
    public const float ConeHalfAngle = 45f;

    /// <summary>按形状做一次范围查询，把命中的 Collider 写进 buffer，返回写入了几个。
    /// <para><b>注意：</b><see cref="SkillHitShape.Cone"/> 这里只是做了一次球形粗筛，
    /// 真正的角度筛选要再调 <see cref="PassesAngle"/>。</para>
    /// (参数 shape：用哪种形状；origin：判定原点（角色位置 + 偏移）；forward：朝向；rotation：盒形要用的世界旋转；
    ///  radius：粗细/半径；range：长度/距离；mask：算敌人的层；buffer：复用的结果数组)</summary>
    public static int Collect(SkillHitShape shape, Vector3 origin, Vector3 forward, Quaternion rotation,
        float radius, float range, LayerMask mask, Collider[] buffer){
        switch (shape)
        {
            case SkillHitShape.Sphere:
                return Physics.OverlapSphereNonAlloc(origin + forward * range, radius, buffer, mask, QueryTriggerInteraction.Ignore);

            case SkillHitShape.Box:
                return Physics.OverlapBoxNonAlloc(
                    origin + forward * (range * 0.5f),
                    new Vector3(radius, radius, range * 0.5f),
                    buffer, rotation, mask, QueryTriggerInteraction.Ignore);

            case SkillHitShape.Capsule:
                return Physics.OverlapCapsuleNonAlloc(origin, origin + forward * range, radius, buffer, mask, QueryTriggerInteraction.Ignore);

            case SkillHitShape.Cone:
                return Physics.OverlapSphereNonAlloc(origin, range, buffer, mask, QueryTriggerInteraction.Ignore);
        }

        return 0;
    }

    /// <summary>扇形要再按角度筛一次：半径内但身后的目标不该被打到。其它形状直接通过。
    /// (参数 targetPosition：候选目标的位置；其它同 <see cref="Collect"/>)</summary>
    public static bool PassesAngle(SkillHitShape shape, Vector3 origin, Vector3 forward, Vector3 targetPosition)
    {
        if (shape != SkillHitShape.Cone) return true;

        Vector3 to = targetPosition - origin;   // 与判定原点对齐，偏移后扇形才不会歪
        to.y = 0f;
        if (to.sqrMagnitude < 0.0001f) return true;

        Vector3 flatForward = new Vector3(forward.x, 0f, forward.z);
        if (flatForward.sqrMagnitude < 0.0001f) return true;

        return Vector3.Angle(flatForward, to) <= ConeHalfAngle;
    }

    /// <summary>判定原点：角色位置 + 按角色朝向旋转过的偏移。
    /// (参数 self：角色；offset：本地空间偏移，默认 (0,1,0) 就是"脚下往上 1 米")</summary>
    public static Vector3 OriginOf(Transform self, Vector3 offset)
    {
        if (self == null) return offset;
        return self.position + self.TransformDirection(offset);
    }
}
