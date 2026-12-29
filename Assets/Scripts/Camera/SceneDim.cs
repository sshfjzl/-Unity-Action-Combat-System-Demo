using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>【大招】场景压暗：三种做法，在 Inspector 里切 <see cref="DimMode"/>，按需要选。
/// <para><b>AmbientLight（默认，推荐）</b>：只推环境光（<see cref="RenderSettings.ambientLight"/> 与
/// <see cref="RenderSettings.ambientIntensity"/>，可选连反射一起压）。作用范围是"环境项"——
/// 也就是说<b>直射光照到的地方保持原亮，变暗的是阴影面与没被直接照到的地方</b>；
/// 灯光组件的强度/颜色一个都不改，UI 也不受影响（UI 是 unlit 的，跟环境光无关）。</para>
/// <para><b>VolumeWeight</b>：推一个 URP Volume 的 weight（Profile 里放 Color Adjustments 的 Exposure）。
/// 这是"相机测光整体降曝光"，被照亮的表面会一起变暗；必须在相机上勾了 Post Processing 才生效。</para>
/// <para><b>ScreenOverlay</b>：全屏黑图盖一层。最省事，但会把 UI 与粒子发光一起压灰。</para>
/// </summary>
public class SceneDim : MonoBehaviour
{
    /// <summary>压暗的实现方式。</summary>
    public enum DimMode
    {
        /// <summary>只压环境光：直射光不动，UI 不动。</summary>
        AmbientLight,

        /// <summary>推 Volume 的 weight（整体降曝光，需要相机开 Post Processing）。</summary>
        VolumeWeight,

        /// <summary>全屏黑图盖一层（连 UI 一起压暗）。</summary>
        ScreenOverlay,
    }

    /// <summary>用哪种方式压暗。</summary>
    [Header("压暗方式")]
    [Tooltip("AmbientLight = 只压环境光（直射光与 UI 都不受影响，推荐）；VolumeWeight = 整体降曝光；ScreenOverlay = 全屏黑图。")]
    [SerializeField] private DimMode mode = DimMode.AmbientLight;

    /// <summary>强度到 1 时，环境光被压到原来的几成（仅 AmbientLight 模式）。</summary>
    [Tooltip("仅 AmbientLight：强度到 1 时环境光被压成原来的几成。0.3 = 只剩 30%（阴影变很深），0 = 全灭。")]
    [Range(0f, 1f)]
    [SerializeField] private float ambientScaleAtFull = 0.3f;

    /// <summary>是否连反射环境一起压（仅 AmbientLight 模式）。</summary>
    [Tooltip("仅 AmbientLight：是否连反射环境（Specular 里那层）一起压。关掉的话金属/光滑表面会比周围亮。")]
    [SerializeField] private bool dimReflections = true;

    /// <summary>要推 weight 的那个 Volume（仅 VolumeWeight 模式用）。留空则自动取本物体上的 Volume。</summary>
    [Tooltip("仅 VolumeWeight 模式使用：要推 weight 的 Volume。留空则自动取本物体上的 Volume。")]
    [SerializeField] private Volume volume;

    /// <summary>全屏黑图的最高不透明度（仅 ScreenOverlay 模式用）。</summary>
    [Tooltip("仅 ScreenOverlay 模式使用：weight 到 1 时黑图的不透明度。1 = 纯黑，0.6 = 灰蒙蒙。")]
    [Range(0f, 1f)]
    [SerializeField] private float overlayMaxAlpha = 1f;

    /// <summary>黑图的渲染层级：要比场景里的 UI 高，才能压住所有东西。</summary>
    [Tooltip("全屏黑图的 Canvas 排序层：越大越靠上。默认 30000，比常规 UI 高。")]
    [SerializeField] private int overlaySortingOrder = 30000;

    /// <summary>当前压暗强度（0 = 不暗，1 = 按目标全暗）。</summary>
    public float Current => current;

    /// <summary>当前强度。</summary>
    private float current;

    /// <summary>目标强度。</summary>
    private float target;

    /// <summary>每秒变化量（由 <see cref="SetTarget"/> 按"多快走到目标"反算出来）。</summary>
    private float speed = 1f;

    /// <summary>全屏黑图（仅 ScreenOverlay 模式会创建）。</summary>
    private Image overlay;

    /// <summary>进入 Play 时的原始环境光颜色：收尾要还原回去，不能把工程里的环境设置改脏。</summary>
    private Color baseAmbientLight;

    /// <summary>进入 Play 时的原始环境光强度。</summary>
    private float baseAmbientIntensity;

    /// <summary>进入 Play 时的原始反射强度。</summary>
    private float baseReflectionIntensity;

    /// <summary>进入 Play 时的原始环境光模式（Skybox / Color / Gradient / Custom）。</summary>
    private AmbientMode baseAmbientMode;

    /// <summary>进入 Play 时的原始天空/赤道/地面三色（Gradient 模式要压这三个）。</summary>
    private Color baseAmbientSky;

    private Color baseAmbientEquator;

    private Color baseAmbientGround;

    /// <summary>当前是否已经把压暗值写进了全局渲染设置（用于"只还原一次"）。</summary>
    private bool applied;

    /// <summary>初始化：按模式取 Volume / 建黑图 / 记住原始环境光。</summary>
    private void Awake()
    {
        baseAmbientMode = RenderSettings.ambientMode;
        baseAmbientLight = RenderSettings.ambientLight;
        baseAmbientIntensity = RenderSettings.ambientIntensity;
        baseAmbientSky = RenderSettings.ambientSkyColor;
        baseAmbientEquator = RenderSettings.ambientEquatorColor;
        baseAmbientGround = RenderSettings.ambientGroundColor;
        baseReflectionIntensity = RenderSettings.reflectionIntensity;

        switch (mode)
        {
            case DimMode.ScreenOverlay:
                CreateOverlay();
                break;

            case DimMode.VolumeWeight:
                if (volume == null) volume = GetComponent<Volume>();
                if (volume == null) Debug.LogWarning($"[SceneDim] {name} 上没有 Volume 组件，VolumeWeight 模式不会生效。", this);
                break;
        }

        Apply();
    }

    /// <summary>设定目标强度，并按给定过渡时长换算成"每秒走多少"。
    /// <para>参数 weight：0~1，越大越暗。参数 fadeTime：从当前值走到目标值要多久（秒）。</para></summary>
    /// <param name="weight">目标强度（0~1）。</param>
    /// <param name="fadeTime">过渡时长（秒）。</param>
    public void SetTarget(float weight, float fadeTime)
    {
        target = Mathf.Clamp01(weight);
        speed = 1f / Mathf.Max(0.01f, fadeTime);
    }

    /// <summary>立刻切到某个值，不做过渡（用于收尾兜底，保证不会卡在半暗状态）。</summary>
    /// <param name="weight">目标强度（0~1）。</param>
    public void Snap(float weight)
    {
        target = Mathf.Clamp01(weight);
        current = target;
        Apply();
    }

    /// <summary>每帧朝目标推进。</summary>
    private void Update()
    {
        if (Mathf.Approximately(current, target)) return;

        current = Mathf.MoveTowards(current, target, speed * Time.deltaTime);
        Apply();
    }

    /// <summary>把当前强度写到对应的载体上。
    /// <para><b>强度为 0 时一行 RenderSettings 都不写</b>：这是"没开大也是暗"的最后一道保险。
    /// 只要没人让亮度变成 0 以上，本组件就不会碰任何全局渲染设置，场景亮度就是它原本的样子。</para></summary>
    private void Apply()
    {
        // 没在压暗：先把之前写过的设置还原一次（applied 保证只还一次），然后彻底不碰。
        if (current <= 0.0001f)
        {
            if (applied)
            {
                ResetAmbient();
                if (volume != null) volume.weight = 0f;
                if (overlay != null) overlay.color = new Color(0f, 0f, 0f, 0f);
                applied = false;
            }

            return;
        }

        applied = true;

        switch (mode)
        {
            case DimMode.AmbientLight:
                ApplyAmbient();
                break;

            case DimMode.VolumeWeight:
                if (volume != null) volume.weight = current;
                break;

            case DimMode.ScreenOverlay:
                if (overlay != null) overlay.color = new Color(0f, 0f, 0f, current * overlayMaxAlpha);
                break;
        }
    }

    /// <summary>按强度压环境光。
    /// <para>为什么这条路"不影响灯光"：直射光的贡献是 <c>light.color * NdotL</c>，跟环境光是两笔账；
    /// 环境光只填"没被直射照到"的那部分，压它等于"天变暗了"，太阳照到的地方照样亮。
    /// UI 更不受影响：UI 是 unlit 材质，根本不读环境光。</para>
    /// <para>关键：<b>不同 ambientMode 下起作用的是不同的字段</b>。Skybox 模式只认 intensity，
    /// Color 模式只认 ambientLight，Gradient 模式认三色。在 Skybox 模式下写 ambientLight 会把
    /// 一幅没用的深灰色塞进工程设置里（这正是"没开大场景也变暗"的来源），所以这里按模式分流。</para></summary>
    private void ApplyAmbient()
    {
        float factor = Mathf.Lerp(1f, ambientScaleAtFull, current);

        switch (baseAmbientMode)
        {
            case AmbientMode.Skybox:
                // 天空盒环境：亮度全由 intensity 决定，颜色来自天空盒本身。
                RenderSettings.ambientIntensity = baseAmbientIntensity * factor;
                break;

            case AmbientMode.Trilight:
                RenderSettings.ambientSkyColor = baseAmbientSky * factor;
                RenderSettings.ambientEquatorColor = baseAmbientEquator * factor;
                RenderSettings.ambientGroundColor = baseAmbientGround * factor;
                RenderSettings.ambientIntensity = baseAmbientIntensity * factor;
                break;

            case AmbientMode.Flat:
                RenderSettings.ambientLight = baseAmbientLight * factor;
                RenderSettings.ambientIntensity = baseAmbientIntensity * factor;
                break;

            default:
                // Custom：环境光来自烘焙探针，代码改不动，只能压 intensity 与反射。
                RenderSettings.ambientIntensity = baseAmbientIntensity * factor;
                break;
        }

        if (dimReflections) RenderSettings.reflectionIntensity = baseReflectionIntensity * factor;
    }

    /// <summary>把环境光还原成进入 Play 时的样子（幂等）。</summary>
    private void ResetAmbient()
    {
        RenderSettings.ambientMode = baseAmbientMode;
        RenderSettings.ambientLight = baseAmbientLight;
        RenderSettings.ambientIntensity = baseAmbientIntensity;
        RenderSettings.ambientSkyColor = baseAmbientSky;
        RenderSettings.ambientEquatorColor = baseAmbientEquator;
        RenderSettings.ambientGroundColor = baseAmbientGround;
        RenderSettings.reflectionIntensity = baseReflectionIntensity;
    }

    /// <summary>建一张铺满屏幕的黑图。
    /// <para>用 Screen Space Overlay 的 Canvas 而不是 3D 平面贴脸：它不参与深度、不需要相机看见、
    /// 也不会被场景灯光照亮（3D 平面会被照亮，黑面被照亮就不黑了）。</para></summary>
    private void CreateOverlay()
    {
        if (overlay != null) return;

        GameObject root = new GameObject("SceneDimOverlay");
        root.transform.SetParent(transform, false);

        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = overlaySortingOrder;

        GameObject imageObject = new GameObject("Black");
        imageObject.transform.SetParent(canvas.transform, false);

        overlay = imageObject.AddComponent<Image>();
        overlay.raycastTarget = false;
        overlay.color = new Color(0f, 0f, 0f, 0f);

        RectTransform rect = overlay.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    /// <summary>被禁用时把环境光还原：这样在 Inspector 里取消勾选组件，就能立刻看到"没压暗"的样子，
    /// 方便排查"到底是不是它把场景弄暗了"。</summary>
    private void OnDisable()
    {
        ResetAmbient();
    }

    /// <summary>销毁时还原环境光并清掉黑图（避免把工程的环境设置改脏）。
    /// <para>注意：RenderSettings 是全局的，改动会写进渲染状态；虽然退出 Play 会重置，
    /// 但预览进入/离开时手动还一次更稳。</para></summary>
    private void OnDestroy()
    {
        ResetAmbient();

        if (overlay != null) Destroy(overlay.transform.parent.gameObject);
    }
}
