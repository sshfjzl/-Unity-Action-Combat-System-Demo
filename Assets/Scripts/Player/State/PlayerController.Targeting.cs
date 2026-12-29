using UnityEngine;

public partial class PlayerController
{
    #region FaceComboTarget：开打前对准最近的敌人（第一段还会瞬移贴身）

    // [自动转向] 调用时机由 MeleeComboRunner.PlaySegment 控制：每段动画开始播放之前调一次。
    // 之所以是"每段"而不是"每次按下攻击键"：连招的第二、三段可能已经打到别的方向，
    // 那两段是自动接上的、没有新的按键事件，只在按键时对准会让后两段空挥。
    /// <summary>把身体转向最近的、活着的敌人。由 <see cref="MeleeComboRunner"/> 在每段动画播放之前调用一次。
    /// <para><b>为什么要转向：</b>挥砍是"前方扇形"判定（<see cref="WeaponBlade"/> 的胶囊跟着刀走），
    /// 判定窗口只占动画的 8%~33%。如果放刀时身体还朝着上一次的方向，这一刀就空挥；
    /// 手动用鼠标转视角再出手太别扭，所以变成"开打瞬间自动对准"。</para>
    /// <para><b>为什么是瞬间对准而不是平滑转身：</b>判定窗口在动画 8% 处就开始，平滑转身（0.1 秒以上）
    /// 会让第一段的前几帧判定打在旧朝向上，等于没转。瞬间对准没有副作用 —— 攻击中本来就不接受移动转向。</para>
    /// <para><b>什么情况不转：</b>范围内没有活着的敌人、目标在背后且超过 <see cref="autoFaceMaxAngle"/>、
    /// 或者距离近到几乎重合。这几种情况直接返回，让动作按原朝向播完。</para>
    /// <para><b>[瞬移贴身]</b>第一段（segment = 0）在转向之前还会先瞬移到离目标
    /// <see cref="teleportDistance"/> 米处，落点取「目标 → 自己」连线上距离最短的那个点。
    /// 只在第一段做，是因为后两段是接上的、人已经在刀前，再瞬移会把连砍拆成一下一下贴上去。</para>
    /// </summary>
    public void FaceComboTarget(int segment)
    {
        // 每段重新锁定目标，避免连段中目标移动后仍沿上一段方向挥空。
        Health target = FindAutoFaceTarget(true);
        if (target == null) return;

        // [瞬移贴身] 只在第一段做：连招的第二三段是接上的，这时候人已经在刀前了，
        // 再瞬移会把"连续挥砍"打断成"一下一下贴上去"，手感全毁。
        if (segment == 0 && teleportOnFirstAttack) TeleportTowards(target.transform.position);

        // 先瞬移再转向：转向算的是"从新位置指向目标"，顺序反了方向会偏。
        FaceTowards(target.transform.position);
    }

    /// <summary>在 <see cref="autoFaceRadius"/> 内找最近的、活着的敌人。找不到返回 null。</summary>
    private Health FindAutoFaceTarget(bool ignoreAngle = false)
    {
        // OverlapSphereNonAlloc：把结果写进复用的数组，不产生 GC 垃圾（攻击是高频路径）。
        // 第二个参数是半径，第四个是层遮罩，最后一个 Ignore 表示不命中触发器。
        int count = Physics.OverlapSphereNonAlloc(
            transform.position + Vector3.up, autoFaceRadius, autoFaceBuffer,
            autoFaceMask, QueryTriggerInteraction.Ignore);

        Health best = null;
        float bestSqr = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider col = autoFaceBuffer[i];
            if (col == null) continue;

            // GetComponentInParent：碰撞体可能挂在子物体（模型身体）上，Health 在根上。
            Health hp = col.GetComponentInParent<Health>();
            if (hp == null || hp.IsDead) continue;

            Transform t = hp.transform;
            if (t == transform) continue;

            // 只比水平距离：y 差会让"站在坡上的敌人"显得更远，转向不需要考虑高度。
            Vector3 d = t.position - transform.position;
            d.y = 0f;

            float sqr = d.sqrMagnitude;
            if (sqr < 0.0001f || sqr >= bestSqr) continue;

            // 角度过滤：超过上限说明目标在背后，这种情况多数玩家不想被强行转身。
            if (!ignoreAngle && Vector3.Angle(transform.forward, d) > autoFaceMaxAngle) continue;

            bestSqr = sqr;
            best = hp;
        }

        return best;
    }

    /// <summary>把身体瞬间转向世界坐标某点（只转水平）。</summary>
    private void FaceTowards(Vector3 worldPoint)
    {
        Vector3 dir = worldPoint - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;

        // LookRotation 需要非零方向，上面已经判过。
        transform.rotation = Quaternion.LookRotation(dir);
    }

    /// <summary>瞬移到"离目标 <see cref="teleportDistance"/> 米"的位置，取路程最短的那个点 ——
    /// 也就是沿「目标 → 自己」这条连线退到 0.5 米处，而不是绕着目标找角落。
    /// (参数 enemyPos：目标的世界坐标)</summary>
    private void TeleportTowards(Vector3 enemyPos)
    {
        Vector3 self = transform.position;
        Vector3 away = self - enemyPos;
        away.y = 0f;

        float distance = away.magnitude;

        // 已经在 0.5 米内：不瞬移。往前挪反而会穿到敌人身体里。
        if (distance <= teleportDistance) return;

        away /= distance;

        Vector3 landing = enemyPos + away * teleportDistance;

        // 高度沿用自己当前的，不用敌人的：敌人站在斜坡上时，套它的 y 会让自己陷进地里或悬空。
        landing.y = self.y;

        if (playerMove != null) playerMove.StopMove();

        // 直接改 transform.position 会被 CharacterController 缓存的内部位置顶回去（下一帧 Move 时拉回原处），
        // 所以必须先禁用、改完再启用 —— 禁用瞬间它会把角色对齐到当前位置，不会插进地形。
        bool hadCc = characterController != null;
        if (hadCc) characterController.enabled = false;
        transform.position = landing;
        if (hadCc) characterController.enabled = true;
    }

    #endregion
}
