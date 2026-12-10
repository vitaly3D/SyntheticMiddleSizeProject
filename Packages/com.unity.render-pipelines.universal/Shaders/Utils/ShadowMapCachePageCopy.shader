Shader "Hidden/Universal Render Pipeline/ShadowMapCachePageCopy"
{
    HLSLINCLUDE
        #pragma target 3.5
        #pragma editor_sync_compilation
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        static const int k_MaxPageCount = 256;

        TEXTURE2D_FLOAT(_ShadowMapCachePageSource);
        float4 _ShadowMapCachePageRects[k_MaxPageCount];
        float4 _ShadowMapCachePageDepthRemaps[k_MaxPageCount];
        float4 _ShadowMapCachePageExtents[k_MaxPageCount];
        float4 _ShadowMapCachePageParams;

        struct Attributes
        {
            uint vertexID : SV_VertexID;
            uint instanceID : SV_InstanceID;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 sourceTexel : TEXCOORD0;
            nointerpolation float2 depthRemap : TEXCOORD1;
        };

        Varyings Vert(Attributes input)
        {
            uint vertex = input.vertexID % 6u;
            float2 corner = float2(vertex == 1u || vertex == 4u || vertex == 5u ? 1.0 : 0.0, vertex == 2u || vertex == 3u || vertex == 5u ? 1.0 : 0.0);
            float4 rect = _ShadowMapCachePageRects[input.instanceID];
            float4 extent = _ShadowMapCachePageExtents[input.instanceID];

            float2 destination = rect.zw + corner * extent.xy;
            float2 positionNDC = destination * _ShadowMapCachePageParams.yz * 2.0 - 1.0;
            #if UNITY_UV_STARTS_AT_TOP
            positionNDC.y = -positionNDC.y;
            #endif

            Varyings output;
            output.positionCS = float4(positionNDC, UNITY_NEAR_CLIP_VALUE, 1.0);
            output.sourceTexel = rect.xy + corner * extent.zw;
            output.depthRemap = _ShadowMapCachePageDepthRemaps[input.instanceID].xy;
            return output;
        }

        float Frag(Varyings input) : SV_Depth
        {
            float depth = LOAD_TEXTURE2D(_ShadowMapCachePageSource, (int2)floor(input.sourceTexel)).r;
            #if UNITY_REVERSED_Z
            float farDepth = 0.0;
            float offset = 1.0 - input.depthRemap.x - input.depthRemap.y;
            #else
            float farDepth = 1.0;
            float offset = input.depthRemap.y;
            #endif
            return depth == farDepth ? farDepth : saturate(depth * input.depthRemap.x + offset);
        }
    ENDHLSL

    SubShader
    {
        Tags{ "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "PageCopy"
            ZWrite On ZTest Always Blend Off Cull Off ColorMask 0

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment Frag
            ENDHLSL
        }
    }

    Fallback Off
}
