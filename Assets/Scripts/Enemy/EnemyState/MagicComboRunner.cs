using UnityEngine;

/// <summary>远程攻击的节奏执行器：起手 → 播动作 → 前摇走完出手 → 间隔 → 下一段，循环到目标离开为止。每次出手都分成"切动作"和"发弹"两步，中间隔着 CastWindup 秒前摇，法球不会在动作第 0 帧就冒出来。一轮动作走完还要多等 ComboRoundGap 秒才从头开始，否则四段动作会连成永不间断的循环。和 MeleeComboRunner 的分工完全不同。近战要每帧把动画进度喂给武器判定 （Blade.Tick(clip, t)），所以有窗口表、IsName 守卫、收刀两段式；远程的伤害发生在弹体上，球一离手就和角色无关，所以这里只剩三件事：计时、轮换动作、喊一声"该放了"。具体放什么弹由 CastSpell 实现，这个类不知道 SpellOrb 的存在 —— 玩家法师换成冰锥时换的是 host，这里一行不动。设计成"一次进入 = 一段射击期"而不是"一发一个状态"：后者每次射完都要退出重进，动画会反复从 0 重播，看起来一步一抽。什么时候退出交给行为树判：目标跑出「可造成伤害范围」就以收尾，目标没了就中断。</summary>
public class MagicComboRunner
{
    #region 节奏参数

    /// <summary>两次动作之间的间隔（秒）：上一发离手后，等这么久开始播下一段的动作，再等前摇（CastWindup）走完才出手。所以一发到下一发 = 间隔 + 前摇。前摇是额外加在动作后面的，不从这里扣 —— 扣的话每段动画会被提前 0.3 秒切走，正是要避免的那种手感。</summary>
    private const float Interval = 1.5f;

    /// <summary>起手与换动作时动画淡入的时长（秒）。太短会硬切，太长有延迟感。</summary>
    private const float FadeTime = 0.08f;

    #endregion

    #region 运行时状态

    /// <summary>提供动画、目标与施法入口的宿主。</summary>
    private readonly IMagicComboHost host;

    /// <summary>攻击动作名表，每次经 host 现取，不缓存引用（Play 中改数组也能立刻生效）。</summary>
    private string[] Clips => host.ComboClips;

    /// <summary>动作表是否可用。空表时直接放弃，避免 Clips[0] 越界 —— 这种情况只在场景里的数组被清空时出现，兜底比崩溃划算。</summary>
    private bool HasTable => Clips != null && Clips.Length > 0;

    /// <summary>当前轮到第几个动作。每次出手后前进一格，循环使用。</summary>
    private int clipIndex;

    /// <summary>进入状态后经过的时间，单调递增，不清零。</summary>
    private float elapsed;

    /// <summary>下一次"该开始播下一段动作"的时刻，和 elapsed 在同一根时间轴上。用"时刻"而不是倒计时：没对准时等待的那段时间会自然顺延进下一轮，节奏不会因为一次等待就整体漂移。用倒计时的话还得额外记一个"这一发放没放"的标志。</summary>
    private float nextActionAt;

    /// <summary>当前这一发该出手的时刻。动作已经切过来了，在等前摇走完。</summary>
    private float castAt;

    /// <summary>本段的动作是否已经播上、正在等前摇结束。这个标志是"切动作"和"出手"分成两步的关键：以前两步挤在同一次判断里，所以每次换段的那一刻法球就在动作的第 0 帧冒出来了，看起来像动画还没抬手球就飞了。</summary>
    private bool pendingCast;

    /// <summary>是否仍在攻击流程中。交战节点靠它判断"这一套还在演"，直到目标离开范围、状态机主动切走才置回 false。</summary>
    public bool IsAttacking { get; private set; }

    /// <summary>[BT] 累计出手次数（真正发出弹体才 +1）。行为树靠它判断一轮是否打完。</summary>
    public int CastCount { get; private set; }

    /// <summary>[BT] 当前这一段的下标（0 起）。行为树靠它去查「这一段是直线还是锁定型」，决定目标跑出可释放范围时该不该立刻收尾。注意它是「下一段要放的下标」：每成功发出一发就 +1 并取模回卷。</summary>
    public int CurrentSegment => clipIndex;

    /// <summary>当前准备播的动作名，调试用。表为空或下标越界时返回 null。</summary>
    public string CurrentClip => HasTable && clipIndex < Clips.Length ? Clips[clipIndex] : null;

    #endregion

    /// <summary>绑定持有者。此时不取任何组件，全部在使用时经 host 现取。（参数 host：提供动画、目标与发弹能力的持有者。）</summary>
    public MagicComboRunner(IMagicComboHost host)
    {
        this.host = host;
    }

    /// <summary>开始一段射击期：显示武器、清计时、播第一个动作。这里不生成弹。弹要到真正出手的那一帧才生成 —— 提前生成的话球会在角色身上挂着等前摇走完（Get 里的 SetActive(true) 是立刻生效的）。</summary>
    public void Begin()
    {
        host.SetWeaponVisible(true);

        if (host.Animator == null || !HasTable) return;

        IsAttacking = true;
        elapsed = 0f;
        clipIndex = 0;
        CastCount = 0;

        host.PlayComboClip(Clips[clipIndex], FadeTime);
        pendingCast = true;
        castAt = Mathf.Max(0f, host.GetCastWindup(clipIndex));
        host.BeginCastWindup(castAt);
        nextActionAt = 0f;
    }

    /// <summary>每帧推进。每次出手分两步：先到点把本段动作播上，再等前摇走完才真正发弹。朝向不在这里处理 —— 转向是"怎么面对目标"的问题，属于角色的移动逻辑，由状态类每帧调 FaceTarget。这里只读 CastSpell 的返回值来判断"到底放没放出去"。</summary>
    public void Tick()
    {
        if (!IsAttacking) return;

        Transform t = host.Target;
        if (t == null) return;

        elapsed += Time.deltaTime;

        if (!pendingCast && elapsed >= nextActionAt)
        {
            PlayClipIfNeeded(Clips[clipIndex]);
            pendingCast = true;
            castAt = elapsed + Mathf.Max(0f, host.GetCastWindup(clipIndex));
            host.BeginCastWindup(Mathf.Max(0f, host.GetCastWindup(clipIndex)));
        }

        if (!pendingCast) return;

        if (elapsed < castAt) return;

        if (!host.CastSpell(t, clipIndex)) return;

        host.EndCastWindup();
        CastCount++;
        clipIndex = (clipIndex + 1) % Clips.Length;
        pendingCast = false;

        float lead = Interval;

        if (clipIndex == 0 && Clips.Length > 1)
        {
            lead += Mathf.Max(0f, host.ComboRoundGap);
        }

        nextActionAt = elapsed + lead;
    }

    /// <summary>结束射击期：收武器、清标志。状态机离开攻击态时一定会调，所以这里不用判断"有没有在打"，无条件重置即可 —— 重复清一遍比漏清安全。</summary>
    public void End()
    {
        IsAttacking = false;
        elapsed = 0f;
        nextActionAt = 0f;
        castAt = 0f;
        pendingCast = false;
        clipIndex = 0;

        host.EndCastWindup();
        host.SetWeaponVisible(false);
    }

    /// <summary>播放指定动作，但如果它正在播就跳过。这个判断是必须的：同一段动作可能在 Begin 里刚播过，进入射击期后又会被 Tick 的换段逻辑再请求一次，不判断的话会 CrossFade 把动作从 0 重播，看起来像抽一下。（参数 clip：要播放的动作名。）</summary>
    private void PlayClipIfNeeded(string clip)
    {
        if (host.Animator == null) return;

        AnimatorStateInfo st = host.Animator.GetCurrentAnimatorStateInfo(0);

        if (st.IsName(clip) && st.normalizedTime < 0.95f) return;

        host.PlayComboClip(clip, FadeTime);
    }
}
