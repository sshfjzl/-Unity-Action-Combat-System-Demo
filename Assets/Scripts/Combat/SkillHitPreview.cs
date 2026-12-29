#if UNITY_EDITOR
using UnityEngine;

/// <summary>技能判定区域的 Scene 视图预览：所有技能共用一份画法。
/// <para><b>为什么要和判定放在一起：</b>预览画错比不画更糟 —— 它会让人去改本来正确的参数。
/// 所以这里的形状参数顺序、原点定义、半角都跟 <see cref="SkillHitDetector"/> 里的查询一一对应：
/// Sphere 的圆心在"原点 + 朝向前推 Range"、Capsule 从原点拉到 Range、Box 长边 = Range、Cone 半角 = 45°。</para>
/// <para>只在编辑器里编译（<c>UNITY_EDITOR</c>）：<see cref="Gizmos"/> 在打包后本来就不产生渲染调用，
/// 干脆让这些代码不进包。</para>
/// </summary>
public static class SkillHitPreview
{
    /// <summary>实色 = 真正会判定到的体积。</summary>
    public static readonly Color BodyColor = new Color(0.2f, 0.9f, 1f, 1f);

    /// <summary>淡色 = 地面上的"作用距离"圈，换形状时它不变。</summary>
    public static readonly Color GroundColor = new Color(0.2f, 0.9f, 1f, 0.35f);

    /// <summary>按形状画一次判定体积 + 一圈地面作用距离。
    /// (参数 shape：四种形状；origin：判定原点；forward：朝向；rotation：盒形要用的世界旋转；
    ///  radius/range：与 <see cref="SkillHitDetector.Collect"/> 完全同义；drawGroundRing：是否顺带画地面圈)</summary>
    public static void Draw(SkillHitShape shape, Vector3 origin, Vector3 forward, Quaternion rotation,
                            float radius, float range, bool drawGroundRing = true)
    {
        Gizmos.color = BodyColor;

        switch (shape)
        {
            case SkillHitShape.Sphere:
                // 球形：圆心在"正前方 range 米"处（不是角色脚下），和 Collect 里的 origin + forward*range 一致
                Gizmos.DrawWireSphere(origin + forward * range, radius);
                break;

            case SkillHitShape.Capsule:
                // 胶囊：从原点到正前方 range 米，两端各一个半径 radius 的球 + 四条母线
                DrawCapsule(origin, origin + forward * range, radius);
                break;

            case SkillHitShape.Box:
                // 盒形：长边沿朝向 = range，横竖 = radius * 2（Collect 里 halfExtents 是 radius，差一倍）
                DrawBox(origin + forward * (range * 0.5f), rotation, new Vector3(radius * 2f, radius * 2f, range));
                break;

            case SkillHitShape.Cone:
                // 扇形：判定用 ±45° 半角，这里画同样的角度
                DrawCone(origin, forward, range, SkillHitDetector.ConeHalfAngle);
                break;
        }

        if (!drawGroundRing) return;

        Gizmos.color = GroundColor;
        DrawGroundRing(origin, range, 48);
    }

    /// <summary>画一个"从 a 到 b、半径 radius"的胶囊线框：两端球 + 四条母线。
    /// <para>不用方盒糊弄：胶囊判定是"到线段距离 &lt; radius"，画成方盒会让人误判边角能不能打到。</para></summary>
    public static void DrawCapsule(Vector3 a, Vector3 b, float radius)
    {
        Gizmos.DrawWireSphere(a, radius);
        Gizmos.DrawWireSphere(b, radius);

        Vector3 axis = (b - a).normalized;
        if (axis.sqrMagnitude < 0.0001f) axis = Vector3.forward;

        Vector3 up = Vector3.Cross(axis, Vector3.right);
        if (up.sqrMagnitude < 0.0001f) up = Vector3.Cross(axis, Vector3.forward);
        up.Normalize();

        Vector3 right = Vector3.Cross(axis, up).normalized;

        Gizmos.DrawLine(a + up * radius, b + up * radius);
        Gizmos.DrawLine(a - up * radius, b - up * radius);
        Gizmos.DrawLine(a + right * radius, b + right * radius);
        Gizmos.DrawLine(a - right * radius, b - right * radius);
    }

    /// <summary>画一个按 rotation 摆的线框盒。<paramref name="size"/> 是完整尺寸（不是半长），
    /// 与 <see cref="Physics.OverlapBoxNonAlloc"/> 的 halfExtents 正好差一倍，调用处已经乘过 2。</summary>
    public static void DrawBox(Vector3 center, Quaternion rotation, Vector3 size)
    {
        Matrix4x4 old = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(center, rotation, Vector3.one);   // 必须还原，否则后面所有 Gizmos 都会带着这个矩阵
        Gizmos.DrawWireCube(Vector3.zero, size);
        Gizmos.matrix = old;
    }

    /// <summary>画一个"以 forward 为轴、半角 halfAngle"的扇形：两条边 + 一段弧。</summary>
    public static void DrawCone(Vector3 origin, Vector3 forward, float range, float halfAngle)
    {
        const int Segments = 24;

        Vector3 left = Quaternion.AngleAxis(-halfAngle, Vector3.up) * forward;
        Vector3 right = Quaternion.AngleAxis(halfAngle, Vector3.up) * forward;
        Gizmos.DrawLine(origin, origin + left * range);
        Gizmos.DrawLine(origin, origin + right * range);

        Vector3 prev = origin + left * range;
        for (int i = 1; i <= Segments; i++)
        {
            float angle = Mathf.Lerp(-halfAngle, halfAngle, i / (float)Segments);
            Vector3 point = origin + (Quaternion.AngleAxis(angle, Vector3.up) * forward) * range;
            Gizmos.DrawLine(prev, point);
            prev = point;
        }
    }

    /// <summary>在地面上画一个圆环（贴 y = center.y，不做抬高），用来标"作用距离"。</summary>
    public static void DrawGroundRing(Vector3 center, float radius, int segments)
    {
        if (radius <= 0f) return;

        Vector3 prev = center + new Vector3(radius, 0f, 0f);

        for (int i = 1; i <= segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            Vector3 point = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            Gizmos.DrawLine(prev, point);
            prev = point;
        }
    }
}
#endif
