// Screen-space approximation of multiple scattering through the fog: where opacity is high, the
// post-fog scene color is replaced by a blurrier level of a Gaussian color pyramid.
Shader "Hidden/Universal Render Pipeline/ScreenSpaceMultipleScattering"
{
    HLSLINCLUDE
    #pragma vertex   Vert
    #pragma target 4.5
    #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch switch2

    #pragma multi_compile_local _ DISABLE_TEXTURE2D_X_ARRAY

    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "Volumetric Fog SSMS"
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB

            HLSLPROGRAM
            #pragma fragment Frag

            TEXTURE2D_X(_ScatterHalfRes);
            TEXTURE2D_X(_ScatterQuarterRes);
            TEXTURE2D_X(_OpticalFogOpacity);

            float _MultipleScatteringIntensity;

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;
                float opacity = saturate(SAMPLE_TEXTURE2D_X_LOD(_OpticalFogOpacity, sampler_LinearClamp, uv, 0).x);
                float lod = opacity * _MultipleScatteringIntensity;
                if (lod <= 0.0)
                    discard;

                float3 scattered = SAMPLE_TEXTURE2D_X_LOD(_ScatterHalfRes, sampler_LinearClamp, uv, 0).rgb;
                if (lod > 1.0)
                    scattered = lerp(scattered, SAMPLE_TEXTURE2D_X_LOD(_ScatterQuarterRes, sampler_LinearClamp, uv, 0).rgb, saturate(lod - 1.0));
                return float4(scattered, saturate(lod));
            }
            ENDHLSL
        }

        Pass
        {
            Name "Volumetric Fog SSMS Downsample Blur Horizontal"
            Blend Off

            HLSLPROGRAM
            #pragma fragment Frag

            TEXTURE2D_X(_BlurSource);
            float4 _BlurStep;

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // The source is twice the size of the target, so every bilinear tap sits on a
                // texel corner and returns the box-downsampled texel.
                static const float weights[5] = { 0.27343750, 0.21875000, 0.10937500, 0.03125000, 0.00390625 };
                float2 uv = input.texcoord;
                float4 color = weights[0] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv, 0);
                for (int i = 1; i < 5; i++)
                {
                    color += weights[i] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv + i * _BlurStep.xy, 0);
                    color += weights[i] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv - i * _BlurStep.xy, 0);
                }
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Volumetric Fog SSMS Blur Vertical"
            Blend Off

            HLSLPROGRAM
            #pragma fragment Frag

            TEXTURE2D_X(_BlurSource);
            float4 _BlurStep;

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Same 9-tap kernel as the horizontal pass, with neighbouring taps merged into
                // single bilinear fetches.
                static const float weights[3] = { 0.27343750, 0.32812500, 0.03515625 };
                static const float offsets[3] = { 0.0, 1.33333333, 3.11111111 };
                float2 uv = input.texcoord;
                float4 color = weights[0] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv, 0);
                for (int i = 1; i < 3; i++)
                {
                    color += weights[i] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv + offsets[i] * _BlurStep.xy, 0);
                    color += weights[i] * SAMPLE_TEXTURE2D_X_LOD(_BlurSource, sampler_LinearClamp, uv - offsets[i] * _BlurStep.xy, 0);
                }
                return color;
            }
            ENDHLSL
        }
    }
}
