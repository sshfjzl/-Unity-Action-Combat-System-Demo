using TMPro;
using UnityEngine;

/// <summary>一条伤害飘字。由 <see cref="DamageNumberSystem"/> 池化复用，自己不负责创建与销毁。
/// <para>【为什么挂在空物体上而不是用 UI】用 3D 的 <see cref="TextMeshPro"/>：它自带 MeshRenderer，
/// 不需要 Canvas，才能摆在敌人头顶的世界坐标上；用 UI 文本就得给每条数字配一个 World Space Canvas，
/// 一个技能十几次命中，Canvas 会瞬间爆掉。</para>
/// <para>【生命周期】<c>Play</c> 记录起始时间，<c>Update</c> 算进度：先由小放大，再由峰值缩到 0，
/// 播完把自己交还池子（<see cref="DamageNumberSystem"/> 负责停用）。</para>
/// </summary>
public class DamageNumberItem : MonoBehaviour
{
    /// <summary>真正画字用的组件。由系统在造实例时 AddComponent 出来并塞进这里。</summary>
    private TextMeshPro label;

    /// <summary>朝向用的相机。每条数字各存一份引用，避免每帧去问单例（单例可能在切换场景时被换掉）。</summary>
    private Camera view;

    /// <summary>“标准大小”在相机空间里的度量（透视 = 距离×tan(fov/2)，正交 = orthographicSize）。由系统在播放时传进来。</summary>
    private float screenReference = 1f;

    /// <summary>是否让屏幕尺寸与距离无关。false 时退回“近大远小”的世界尺寸表现。</summary>
    private bool keepScreenSize;

    /// <summary>整条数字活多久（秒）。</summary>
    private float lifeTime;

    /// <summary>放大阶段占多久（秒）。剩余时间都用来缩小。</summary>
    private float popTime;

    /// <summary>出现瞬间的缩放（相对最终字号），用来做"从小冒出来"。</summary>
    private float startScale;

    /// <summary>放大到顶点的缩放。</summary>
    private float peakScale;

    /// <summary>开始播放的时刻（<see cref="Time.time"/>）。</summary>
    private float startTime;

    /// <summary>是否正在播。false 时 Update 直接返回，池里躺着的实例不占 CPU。</summary>
    private bool playing;

    /// <summary>播完的回调（交还池子）。由系统注入，Item 自己不认识池。</summary>
    private System.Action<DamageNumberItem> onFinished;

    /// <summary>生成时把组件塞进来。系统只在造新实例时调用一次。</summary>
    public void Bind(TextMeshPro text)
    {
        label = text;
    }

    /// <summary>开始播一条数字。
    /// <para>参数 damage：显示的数字（已经过管线取整，这里只负责转成字符串）。</para>
    /// <para>参数 fontSize：这条数字的字号（暴击会传更大的值）。</para>
    /// <para>参数 topColor / bottomColor：自上而下的渐变两端颜色。</para>
    /// <para>参数 cameraToFace：始终朝向的相机（玩家视角）。</para>
    /// <para>参数 screenRef / keepScreen：屏幕尺寸恒定的标准度量与开关（由系统按相机算好传进来）。</para>
    /// </summary>
    public void Play(float damage, float fontSize, Color topColor, Color bottomColor,
                     Camera cameraToFace, float life, float pop, float fromScale, float toScale,
                     float screenRef, bool keepScreen, System.Action<DamageNumberItem> finished)
    {
        if (label == null) return;

        view = cameraToFace;
        lifeTime = Mathf.Max(0.01f, life);
        popTime = Mathf.Clamp(pop, 0.01f, lifeTime);
        startScale = fromScale;
        screenReference = Mathf.Max(0.01f, screenRef);
        keepScreenSize = keepScreen;
        peakScale = toScale;
        startTime = Time.time;
        playing = true;
        onFinished = finished;

        // 取整显示：DamagePipeline 已经 RoundToInt 过，这里再转一次 int 是为了防止以后换成浮点管线时出现 "12.000001"。
        label.SetText("{0}", Mathf.RoundToInt(damage));

        // 字号：3D TMP 的 fontSize 是"世界单位下的字高"，不是像素。所以这个值通常比 UI 的 36 小得多，由 Inspector 调。
        label.fontSize = fontSize;

        // 自上而下的渐变：TMP 用四个角定义，左上/右上取上色，左下/右下取下色，就得到竖向渐变。
        label.enableVertexGradient = true;
        label.colorGradient = new VertexGradient(topColor, topColor, bottomColor, bottomColor);

        ApplyScale(startScale);
        FaceView();
        gameObject.SetActive(true);
    }

    /// <summary>每帧：转向相机 + 推进缩放曲线。</summary>
    private void Update()
    {
        if (!playing) return;

        FaceView();

        float elapsed = Time.time - startTime;
        if (elapsed >= lifeTime)
        {
            playing = false;
            onFinished?.Invoke(this);
            return;
        }

        // 放大段：从 startScale 到 peakScale。用 1 - (1-x)^2 而不是线性，起步快、收尾慢，看起来更像"弹出来"。
        if (elapsed < popTime)
        {
            float x = elapsed / popTime;
            float eased = 1f - (1f - x) * (1f - x);
            ApplyScale(Mathf.Lerp(startScale, peakScale, eased));
            return;
        }

        // 缩到无的段：从 peakScale 到 0。用 (1-x)^2 让数字越接近消失缩得越快，不会拖着一大片残影。
        float y = (elapsed - popTime) / (lifeTime - popTime);
        float shrink = 1f - y;
        ApplyScale(peakScale * shrink * shrink);
    }

    /// <summary>把缩放曲线算出的倍数套到物体上，并按需抵消透视造成的“近大远小”。
    /// <para>原理：透视投影下，世界尺寸 P 在屏幕上的大小正比于 P / (距离 × tan(fov/2))。
    /// 要让屏幕尺寸恒定，世界缩放就得正比于 距离 × tan(fov/2)，
    /// 即放大倍数 = 当前度量 / 标准度量。两者同相机、同量纲，比值没有单位。</para>
    /// <para>正交相机没有透视，屏幕尺寸只由 orthographicSize 决定，所以只按它比。</para></summary>
    /// <param name="curveScale">缩放曲线算出的倍数（弹出/收缩动画）。</param>
    private void ApplyScale(float curveScale)
    {
        float factor = 1f;

        if (keepScreenSize && view != null && screenReference > 0f)
        {
            if (view.orthographic)
            {
                factor = Mathf.Max(0.01f, view.orthographicSize) / screenReference;
            }
            else
            {
                // 用相机到数字的距离（不是到玩家的距离）：数字自己就站在世界坐标里，
                // 用玩家距离会让左右横移时字号跟着呼吸。
                float distance = Vector3.Distance(view.transform.position, transform.position);
                float fov = Mathf.Max(1f, view.fieldOfView);
                factor = (distance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad)) / screenReference;
            }
        }

        transform.localScale = Vector3.one * curveScale * factor;
    }

    /// <summary>让文字平面正对相机。直接抄相机旋转，和 UI 文本朝向一致（+Z 朝屏幕里、字面朝观众）。
    /// 不用 LookRotation 的原因：那样算出来的是"物体 +Z 指向相机"，正好会看到字的背面。</summary>
    private void FaceView()
    {
        if (view == null) return;
        transform.rotation = view.transform.rotation;
    }

    /// <summary>系统回收时调用：停播，避免池里躺着的实例还在 Update 里算。</summary>
    public void Stop()
    {
        playing = false;
        onFinished = null;
    }
}
