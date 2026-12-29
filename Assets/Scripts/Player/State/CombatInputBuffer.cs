using UnityEngine;

/// <summary>只保留最近一次技能请求，按实际时间过期。状态允许衔接后才交给技能检查冷却和能量。</summary>
internal struct CombatInputBuffer
{
    private KeyCode key;
    private float until;
    private float dodgeUntil;
    private bool dodgePending;
    private bool shift;

    // 闪避计时仍由 PlayerMove 管理。只缓存按键，不提前扣体力或判定完美闪避。
    internal void CaptureDodge(float now, float duration, bool isShift)
    {
        Clear();
        dodgePending = true;
        shift = isShift;
        dodgeUntil = now + Mathf.Max(0f, duration);
    }

    internal bool TakeDodge(float now, out bool isShift)
    {
        isShift = shift;
        bool valid = dodgePending && now <= dodgeUntil;
        dodgePending = false;
        return valid;
    }

    internal void Capture(float now, float duration, State current, bool attackPressed)
    {
        KeyCode pressed = Input.GetKeyDown(KeyCode.Q) ? KeyCode.Q :
            Input.GetKeyDown(KeyCode.R) ? KeyCode.R :
            Input.GetKeyDown(KeyCode.E) ? KeyCode.E : KeyCode.None;
        if (pressed == KeyCode.None)
        {
            if (attackPressed) Clear();
            else if (now > until) key = KeyCode.None;
            return;
        }
        // 连按同一个技能时，不能在收尾时自动重放。
        if ((current == State.Skill && pressed == KeyCode.E) ||
            (current == State.DashSkill && pressed == KeyCode.R) ||
            (current == State.Ultimate && pressed == KeyCode.Q))
        {
            Clear();
            return;
        }
        dodgePending = false;
        key = pressed;
        until = now + Mathf.Max(0f, duration);
    }

    internal KeyCode Take(float now)
    {
        var result = now <= until ? key : KeyCode.None;
        key = KeyCode.None;
        return result;
    }

    internal void Clear()
    {
        key = KeyCode.None;
        dodgePending = false;
    }
}
