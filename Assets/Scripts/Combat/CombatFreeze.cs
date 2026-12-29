/// <summary>战斗顿帧的非缩放时钟。暂停状态机推进，但不暂停冷却、白闪和反馈动画。</summary>
public static class CombatFreeze
{
    private static float frozenUntil;

    public static bool IsFrozen => UnityEngine.Time.unscaledTime < frozenUntil;

    public static void FreezeForSeconds(float seconds)
    {
        if (seconds <= 0f) return;
        frozenUntil = UnityEngine.Mathf.Max(frozenUntil,
            UnityEngine.Time.unscaledTime + seconds);
    }
}
