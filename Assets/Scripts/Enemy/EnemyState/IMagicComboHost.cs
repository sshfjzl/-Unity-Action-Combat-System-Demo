using UnityEngine;

/// <summary>远程攻击对"持有者"的全部要求。和 IMeleeComboHost 的区别在于：近战要往下传动画进度和武器判定，远程只需要"节奏 + 播动作 + 放一颗弹"，伤害发生在弹体上，和角色已经解耦。正因为只有这么几个成员，MagicComboRunner 才能同时给敌人法师和玩家法师用 —— 两边实现的差异只有"目标从哪来"和"放什么弹"。</summary>
public interface IMagicComboHost
{
    /// <summary>播动画用的 Animator。为 null 时 runner 会直接放弃本次攻击 （没有动画就没有可轮换的动作，攻击看起来就是站着不动）。</summary>
    Animator Animator { get; }

    /// <summary>攻击动作名表，按顺序轮换。必须和 Animator 里的 state 名一字不差 —— CrossFadeInFixedTime 收到不存在的名字不会抛异常，只打一条警告然后什么都不播。</summary>
    string[] ComboClips { get; }

    /// <summary>最早能接下一段的归一化时间。远程暂不使用（没有接段概念），保留是为了以后做"火 → 冰 → 雷"的分段法术时不用改接口。</summary>
    float ComboNextAt { get; }

    /// <summary>前摇（秒）：本段动作开始播，到法球真正离手之间的间隔。这是"球比手晚一点"的唯一开关。填 0 等于动作第一帧就把球射出去，看起来像动画还没抬手弹已经飞了；0.25~0.45 是正常的施法手感。它是加在间隔后面的，不占用动作的播放时间：一发到下一发 = 间隔 + 前摇。所以调大只会让节奏稍慢，不会把每段动画提前切走。</summary>
    float CastWindup { get; }

    float GetCastWindup(int segment);

    /// <summary>一轮动作全部放完后，额外等多久才从第一段重新开始（秒）。不配这个数的话，第四发放完只隔一个普通间隔就接第一发，四连射变成永不间断的机枪 —— 一轮打完必须有一段"换气"时间。填 0.01 这种极小值等于不想要这段停顿（0 会被当成"没配置"而套默认值）。</summary>
    float ComboRoundGap { get; }

    /// <summary>当前攻击目标。为 null 时 runner 本帧不做任何事，等状态机切走。</summary>
    Transform Target { get; }

    /// <summary>显示 / 隐藏武器（法杖、刀）。进入攻击时显，离开时收。（参数 visible：true 显示，false 隐藏。）</summary>
    void SetWeaponVisible(bool visible);

    /// <summary>播放某个攻击动作。（参数 clip：Animator 里的状态名；fadeTime：淡入时长（秒）。）</summary>
    void PlayComboClip(string clip, float fadeTime);

    void BeginCastWindup(float duration);
    void EndCastWindup();

    /// <summary>放一颗弹。返回是否真的放出去了，返回值决定 runner 要不要推后下次施法时刻。返回 false 的典型情况：朝向还没对准、没配弹预制体。runner 会下一帧继续试，而不是把这一发跳过 —— 所以这里不要做"冷却中"之类的判断，那是 runner 的事。是这一发用的动作下标（0 = 第一段），实现方拿它去查"这段该用直线还是下坠"的配置表。同一张表也用来查动作名，所以两个数组天然对齐，不会出现"第 3 段播的是 Attack3、弹却是第 2 段的"。（参数 target：攻击目标，调用方已保证非 null；segment：当前段的下标，从 0 开始，对应 ComboClips 的同一位置。）</summary>
    bool CastSpell(Transform target, int segment);
}
