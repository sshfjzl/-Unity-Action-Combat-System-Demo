// 【大招】刀的"全息白"着色器：边缘发白光、中间几乎透明、加法混合（不会因为半透明排序而闪）。
// 为什么直接写 .shader 而不是 Shader Graph：Graph 的 Surface Type / Blend 选项在不同 URP 版本的
// Graph Inspector 里位置不一样，找起来比写这 40 行还费时间；而这个效果本身只有一条公式。
// 用法：新建材质 → Shader 选 Custom/Holo Blade → 拖给刀的 prefab。
Shader "Custom/HoloBlade"
{
    Properties
    {
        [Header(Edge)]
        _EdgeColor ("边缘颜色", Color) = (1, 1, 1, 1)

        [Header(Body)]
        _BaseBrightness ("中间基础亮度", Range(0, 2)) = 0.12
        _EdgeBrightness ("边缘亮度倍数", Range(0, 6)) = 1.6

        [Header(Shape)]
        _FresnelPower ("边缘锐度（越大边缘越窄）", Range(0.5, 8)) = 3.0

        [Header(Global)]
        _OverallAlpha ("整体不透明度", Range(0, 1)) = 1.0
    }

    SubShader
    {
        // 透明 + 加法混合：源色相加，暗的地方自然就是透明的。
        // 加法混合不需要按深度排序，所以 30~40 把刀互相穿插时也不会出现"某把刀突然跳到前面"。
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha One
        ZWrite Off
        Cull Off        // 刀是薄片模型，两面都要能看见

        Pass
        {
            Name "HoloBlade"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _EdgeColor;
                float  _BaseBrightness;
                float  _EdgeBrightness;
                float  _FresnelPower;
                float  _OverallAlpha;
            CBUFFER_END

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs positions = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = positions.positionCS;
                OUT.positionWS  = positions.positionWS;
                OUT.normalWS    = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag (Varyings IN) : SV_Target
            {
                // 菲涅尔：法线与视线越垂直（边缘）越接近 1，正对镜头时接近 0。
                float3 viewDir = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float3 normal  = normalize(IN.normalWS);
                float  facing  = saturate(dot(normal, viewDir));
                float  fresnel = pow(1.0 - facing, _FresnelPower);

                // 亮度 = 中间底光 + 边缘高光；颜色统一取边缘颜色。
                float brightness = _BaseBrightness + fresnel * _EdgeBrightness;
                half3 rgb = _EdgeColor.rgb * brightness;

                // 加法混合下 alpha 只是"这份贡献的权重"，所以中间仍然接近透明。
                float alpha = saturate((0.05 + fresnel) * _OverallAlpha);

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
