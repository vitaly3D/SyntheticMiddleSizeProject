#ifndef DYNAMIC_AMBIENT_PROBE_CONVOLUTION
#define DYNAMIC_AMBIENT_PROBE_CONVOLUTION

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/SphericalHarmonics.hlsl"

static const uint kAmbientProbeSHCoefficientCount = 9;
#define AMBIENT_PROBE_PACKED_FLOAT4_COUNT 7
static const uint kAmbientProbePackedFloat4Count = AMBIENT_PROBE_PACKED_FLOAT4_COUNT;
static const uint kAmbientProbeCubemapFaceCount = 6;

// Must match DynamicAmbientProbe.k_BasisFaceSize / k_AtlasTileGrid.
static const uint kAmbientProbeBasisFaceSize = 32;
static const uint kAmbientProbeAtlasTileGrid = 8;
static const uint kAmbientProbeAtlasReductionMip = 5;

namespace AmbientProbe
{
void ConvolveRadianceToIrradiance(inout float3 sh[kAmbientProbeSHCoefficientCount])
{
    sh[0] *= PI;
    for (uint i = 1; i < 4; ++i)
        sh[i] *= TWO_PI / 3.0f;
    for (uint j = 4; j < kAmbientProbeSHCoefficientCount; ++j)
        sh[j] *= PI / 4.0f;
}

void ConvertToUnityFormat(inout float3 sh[kAmbientProbeSHCoefficientCount], float conventionDivisor)
{
    for (uint i = 0; i < kAmbientProbeSHCoefficientCount; ++i)
        sh[i] *= kSHBasisCoef[i] / conventionDivisor;
}

float4 PackCoefficient(uint packedIdx, float3 sh[kAmbientProbeSHCoefficientCount])
{
    if (packedIdx < 3)
    {
        uint c = packedIdx;
        return float4(sh[3][c], sh[1][c], sh[2][c], sh[0][c] - sh[6][c]);
    }
    else if (packedIdx < 6)
    {
        uint c = packedIdx - 3;
        return float4(sh[4][c], sh[5][c], sh[6][c] * 3.0f, sh[7][c]);
    }
    else
    {
        return float4(sh[8], 1.0f);
    }
}

uint2 AtlasTile(uint coefficient, uint face)
{
    uint tileIdx = coefficient * kAmbientProbeCubemapFaceCount + face;
    return uint2(tileIdx % kAmbientProbeAtlasTileGrid, tileIdx / kAmbientProbeAtlasTileGrid);
}
}

#endif
