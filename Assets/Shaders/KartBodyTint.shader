Shader "Custom/KartBodyTint"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BodyColor ("Body Color", Color) = (1, 0, 0, 1)
        _MinBrightness ("Minimum Brightness", Range(0, 1)) = 0.08
        _SaturationThreshold ("Saturation Threshold", Range(0, 1)) = 0.20
        _TintStrength ("Tint Strength", Range(0, 1)) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardUnlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM

            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BodyColor;
                float _MinBrightness;
                float _SaturationThreshold;
                float _TintStrength;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionHCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);

                half maxChannel = max(tex.r, max(tex.g, tex.b));
                half minChannel = min(tex.r, min(tex.g, tex.b));

                half saturation = 0.0;
                if (maxChannel > 0.001)
                {
                    saturation = (maxChannel - minChannel) / maxChannel;
                }

                // Colora solo le zone abbastanza sature.
                // Nero, grigio e dettagli poco saturi restano originali.
                half saturationMask = smoothstep(
                    _SaturationThreshold,
                    _SaturationThreshold + 0.15,
                    saturation
                );

                // Evita di colorare parti quasi nere anche se hanno rumore cromatico.
                half brightnessMask = smoothstep(
                    _MinBrightness,
                    _MinBrightness + 0.08,
                    maxChannel
                );

                half mask = saturationMask * brightnessMask;

                // Mantiene un po' della luminosità originale della texture.
                half brightness = saturate(maxChannel);
                half3 recolored = _BodyColor.rgb * brightness;

                half3 finalColor = lerp(tex.rgb, recolored, mask * _TintStrength);

                return half4(finalColor, tex.a);
            }

            ENDHLSL
        }
    }
}