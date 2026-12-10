Shader "Hidden/Universal Render Pipeline/ApplyVolumetricFog"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Apply Volumetric Fog"
            ZWrite Off
            ZTest Always
            Cull Off
            // Alpha-blend color, overwrite opacity
            Blend 0 One OneMinusSrcAlpha, Zero One

            HLSLPROGRAM
            #pragma vertex   Vert
            #pragma fragment Frag
            #pragma target 4.5

            // Enabled when the screen-space multiple-scattering pass is going to run afterwards.
            #pragma multi_compile_local _ _WRITE_FOG_OPACITY
            #pragma multi_compile_fragment _ _EXPOSURE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VolumetricFog.hlsl"

            struct FragOutput
            {
                float4 color : SV_Target0;
            #if defined(_WRITE_FOG_OPACITY)
                float opacity : SV_Target1;
            #endif
            };

            FragOutput Frag(Varyings input)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;

                float deviceDepth = LoadSceneDepth(uint2(input.positionCS.xy));
                bool isSky = deviceDepth == UNITY_RAW_FAR_CLIP_VALUE;

                float4 fogSample = SampleFogColumns(uv, LinearEyeDepth(deviceDepth, _ZBufferParams), isSky);
                float3 fogRadiance  = fogSample.rgb;
                float  opacity = fogSample.a;

                // The fog stack accumulates unexposed radiance, but this blends onto the
                // pre-exposed color target.
                fogRadiance *= GetPreExposureMultiplier();

                FragOutput o;
                o.color = float4(fogRadiance, opacity);
            #if defined(_WRITE_FOG_OPACITY)
                o.opacity = saturate(opacity);
            #endif
                return o;
            }
            ENDHLSL
        }
    }
}
