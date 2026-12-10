// Calls the production AdditionalLightShadow with baked shadows available and realtime additional light shadows off.
Shader "Hidden/Test/AdditionalLightBakedShadow"
{
    SubShader
    {
        ZWrite Off ZTest Always Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #define SHADOWS_SHADOWMASK

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float4 _TestShadowMask;
            float4 _TestOcclusionProbeChannels;
            int _TestLightIndex;

            float4 Vert(uint vertexID : SV_VertexID) : SV_POSITION
            {
                return GetFullScreenTriangleVertexPosition(vertexID);
            }

            float4 Frag() : SV_Target
            {
                half shadow = AdditionalLightShadow(_TestLightIndex, float3(0, 0, 0), half3(0, 1, 0), half4(_TestShadowMask),
                    half4(_TestOcclusionProbeChannels), true, float3(0, 1, 0));
                return float4(shadow, shadow, shadow, 1);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
