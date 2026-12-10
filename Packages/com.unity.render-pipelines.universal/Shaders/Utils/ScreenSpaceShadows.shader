Shader "Hidden/Universal Render Pipeline/ScreenSpaceShadows"
{
    SubShader
    {
        Tags{ "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True"}

        HLSLINCLUDE

        //Keep compiler quiet about Shadows.hlsl.
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/EntityLighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ImageBasedLighting.hlsl"
        // Core.hlsl for XR dependencies
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

        float ContactShadowsLinearEyeDepth(float deviceDepth)
        {
            if (unity_OrthoParams.w == 0.0)
                return LinearEyeDepth(deviceDepth, _ZBufferParams);
#if UNITY_REVERSED_Z
            deviceDepth = 1.0 - deviceDepth;
#endif
            return lerp(_ProjectionParams.y, _ProjectionParams.z, deviceDepth);
        }

        half4 Fragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

            float deviceDepth = LoadSceneDepth(input.positionCS.xy);
#if !UNITY_REVERSED_Z
            deviceDepth = deviceDepth * 2.0 - 1.0;
#endif

            //Fetch shadow coordinates for cascade.
            float3 wpos = ComputeWorldSpacePosition(input.texcoord.xy, deviceDepth, unity_MatrixInvVP);

            // The position is reconstructed from depth without a surface normal, so the receiver
            // normal bias cannot be applied here (the depth bias still applies).
            float4 coords = TransformWorldToShadowCoord(wpos, false);

            // Screenspace shadowmap is only used for directional lights which use orthogonal projection.
            half realtimeShadow = SampleMainLightRealtimeShadow(coords, wpos, false, input.positionCS.xy);

            return realtimeShadow;
        }

        ENDHLSL

        Pass
        {
            Name "ScreenSpaceShadows"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma multi_compile _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS_SOFT_KERNEL_RADIUS
            #pragma multi_compile_fragment _ _SHADOWS_PCSS

            #pragma vertex   Vert
            #pragma fragment Fragment
            ENDHLSL
        }

        Pass
        {
            Name "ContactShadowsFold"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma multi_compile_local_fragment _ CONTACT_SHADOWS_BEYOND_SHADOW_DISTANCE

            #pragma vertex Vert
            #pragma fragment FragmentContactShadowsFold

            TEXTURE2D_X(_ContactShadowsShadowmapTexture);
            TEXTURE2D(_ContactShadowsVisibilityTexture);

            // x: min distance, y: 1 / fade in distance, z: max distance, w: 1 / fade out distance
            float4 _ContactShadowsFadeParams;
            // x: opacity
            float4 _ContactShadowsFoldParams;
            // x: shadow distance fade scale, y: shadow distance fade bias
            float4 _ContactShadowsShadowFade;
            // xy: reciprocal size in pixels
            float4 _ContactShadowsTexelSize;
            float4x4 _ContactShadowsInvProjection;

            half4 FragmentContactShadowsFold(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                int2 pixel = int2(input.positionCS.xy);
                half realtimeShadow = LOAD_TEXTURE2D_X(_ContactShadowsShadowmapTexture, pixel).r;
                half visibility = LOAD_TEXTURE2D(_ContactShadowsVisibilityTexture, pixel).r;

                float deviceDepth = LoadSceneDepth(pixel);
                float viewDepth = ContactShadowsLinearEyeDepth(deviceDepth);

#if defined(CONTACT_SHADOWS_BEYOND_SHADOW_DISTANCE)
                {
                    // Beyond Shadow Distance zeroes the fade in the main light shadow parameters that opaque receivers use, so apply the
                    // shadow distance fade to the shadow map term here.
                    float2 uv = (float2(pixel) + 0.5) * _ContactShadowsTexelSize.xy;
#if !UNITY_REVERSED_Z
                    deviceDepth = deviceDepth * 2.0 - 1.0;
#endif
                    float3 positionVS = ComputeViewSpacePosition(uv, deviceDepth, _ContactShadowsInvProjection);
                    float shadowFade = saturate(dot(positionVS, positionVS) * _ContactShadowsShadowFade.x
                        + _ContactShadowsShadowFade.y);
                    realtimeShadow = lerp(realtimeShadow, half(1.0), half(shadowFade));
                }
#endif
                float fade = saturate((viewDepth - _ContactShadowsFadeParams.x) * _ContactShadowsFadeParams.y)
                    * saturate((_ContactShadowsFadeParams.z - viewDepth) * _ContactShadowsFadeParams.w);

                half contactShadow = lerp(half(1.0), visibility, half(_ContactShadowsFoldParams.x * fade));
                return min(realtimeShadow, contactShadow).xxxx;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ContactShadowsCompose"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragmentContactShadowsCompose

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ContactShadowOffset.hlsl"

            TEXTURE2D_FLOAT(_ContactShadowsOffsetTexture);

            float FragmentContactShadowsCompose(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                int2 pixel = int2(input.positionCS.xy);
                float deviceDepth = LoadSceneDepth(pixel);
                float offset = LOAD_TEXTURE2D(_ContactShadowsOffsetTexture, pixel).r;
                return ContactShadowOffsetDeviceDepth(deviceDepth, offset, _ZBufferParams, _ProjectionParams, unity_OrthoParams);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ContactShadowsDebug"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragmentContactShadowsDebug

            TEXTURE2D_X(_ContactShadowsFoldedShadowmapTexture);
            TEXTURE2D(_ContactShadowsVisibilityTexture);
            TEXTURE2D_FLOAT(_ContactShadowsOffsetTexture);
            TEXTURE2D_FLOAT(_ContactShadowsOffsetDepthTexture);

            // 1: shadows, 2: contact shadows, 4: signed offset, 5: offset depth minus the camera depth
            int _ContactShadowsDebugMode;
            // x: max small scale offset, y: 1 / max small scale offset, z: 1 / max large scale offset
            float4 _ContactShadowsDebugRanges;

            // x fills over the small scale range, y over the large scale range beyond it.
            half2 ContactShadowsDebugRanges(float value)
            {
                float magnitude = abs(value);
                return half2(
                    saturate(magnitude * _ContactShadowsDebugRanges.y),
                    saturate((magnitude - _ContactShadowsDebugRanges.x) * _ContactShadowsDebugRanges.z));
            }

            half4 FragmentContactShadowsDebug(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                int2 pixel = int2(input.positionCS.xy);

                if (_ContactShadowsDebugMode == 3)
                {
                    float offset = LOAD_TEXTURE2D(_ContactShadowsOffsetTexture, pixel).r;
                    half2 ranges = ContactShadowsDebugRanges(offset);
                    half3 color = offset >= 0.0
                        ? lerp(half3(ranges.x, ranges.x * 0.15, 0.02), half3(1.0, 0.95, 0.35), ranges.y)
                        : lerp(half3(0.02, ranges.x * 0.25, ranges.x), half3(0.35, 0.95, 1.0), ranges.y);
                    return half4(color, 1.0);
                }

                if (_ContactShadowsDebugMode == 4)
                {
                    float offsetDepth = LOAD_TEXTURE2D(_ContactShadowsOffsetDepthTexture, pixel).r;
                    float sceneDepth = LoadSceneDepth(pixel);
                    float depthDelta = ContactShadowsLinearEyeDepth(offsetDepth)
                        - ContactShadowsLinearEyeDepth(sceneDepth);
                    half2 ranges = ContactShadowsDebugRanges(depthDelta);
                    return half4(lerp(ranges.xxx, half3(1.0, 0.6, 0.1), ranges.y), 1.0);
                }

                half value = _ContactShadowsDebugMode == 1
                    ? LOAD_TEXTURE2D_X(_ContactShadowsFoldedShadowmapTexture, pixel).r
                    : LOAD_TEXTURE2D(_ContactShadowsVisibilityTexture, pixel).r;
                return half4(value.xxx, 1.0);
            }
            ENDHLSL
        }
    }
}
