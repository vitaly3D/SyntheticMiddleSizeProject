Shader "Hidden/Core/AmbientProbeConvolution"
{
    HLSLINCLUDE
    #pragma target 3.5
    #pragma editor_sync_compilation
    #pragma vertex Vert

    #include "AmbientProbeConvolution.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Sampling/Sampling.hlsl"

    float4 Vert(uint vertexID : SV_VertexID) : SV_POSITION
    {
        return GetFullScreenTriangleVertexPosition(vertexID);
    }
    ENDHLSL

    SubShader
    {
        ZWrite Off
        ZTest Always
        Blend Off
        Cull Off

        Pass
        {
            Name "ProjectOntoBasis"

            HLSLPROGRAM
            #pragma fragment Frag

            TextureCube<float3> _InputCubemap;
            SamplerState sampler_TrilinearClamp;
            Texture2D<float> _BasisAtlas;
            float _InputLod;

            float4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                uint2 texel = (uint2)positionCS.xy;
                uint2 tile = texel / kAmbientProbeBasisFaceSize;
                uint tileIdx = tile.y * kAmbientProbeAtlasTileGrid + tile.x;
                if (tileIdx >= kAmbientProbeSHCoefficientCount * kAmbientProbeCubemapFaceCount)
                    return 0.0f;

                // The basis atlas was built from the C# mirror of CubemapTexelToDirection, so the radiance looked
                // up here and the basis weight belong to the same direction whatever the face orientation is.
                uint face = tileIdx % kAmbientProbeCubemapFaceCount;
                float2 positionNVC = ((texel % kAmbientProbeBasisFaceSize) + 0.5f) * (2.0f / kAmbientProbeBasisFaceSize) - 1.0f;
                float3 direction = CubemapTexelToDirection(positionNVC, face);
                float3 radiance = _InputCubemap.SampleLevel(sampler_TrilinearClamp, direction, _InputLod);
                return float4(radiance * _BasisAtlas.Load(int3(texel, 0)), 0.0f);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Pack"

            HLSLPROGRAM
            #pragma fragment Frag

            Texture2D<float3> _ProjectedAtlas;
            float _IntensityMultiplier;
            float _ConventionDivisor;

            float4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float3 sh[kAmbientProbeSHCoefficientCount];
                for (uint coefficient = 0; coefficient < kAmbientProbeSHCoefficientCount; ++coefficient)
                {
                    sh[coefficient] = 0.0f;
                    for (uint face = 0; face < kAmbientProbeCubemapFaceCount; ++face)
                        sh[coefficient] += _ProjectedAtlas.Load(int3(AmbientProbe::AtlasTile(coefficient, face), kAmbientProbeAtlasReductionMip));
                }

                AmbientProbe::ConvolveRadianceToIrradiance(sh);
                AmbientProbe::ConvertToUnityFormat(sh, _ConventionDivisor);

                uint packedIdx = (uint)positionCS.x;
                float scale = positionCS.y < 1.0 ? _IntensityMultiplier : 1.0;
                return scale * AmbientProbe::PackCoefficient(packedIdx, sh);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
