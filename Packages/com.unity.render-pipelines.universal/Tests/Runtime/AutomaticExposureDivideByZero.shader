// Divides by zero without the clamp that URP shaders apply, like a hand-written shader or a Shader Graph Unlit graph can.
Shader "Hidden/Universal Render Pipeline/Tests/Divide By Zero"
{
    Properties
    {
        _Numerator("Numerator", Float) = 1
        _Denominator("Denominator", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float _Numerator;
            float _Denominator;
            CBUFFER_END

            float4 Vert(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
            }

            float4 Frag() : SV_Target
            {
                float value = _Numerator / _Denominator;
                return float4(value, value, value, 1.0);
            }
            ENDHLSL
        }
    }
}
