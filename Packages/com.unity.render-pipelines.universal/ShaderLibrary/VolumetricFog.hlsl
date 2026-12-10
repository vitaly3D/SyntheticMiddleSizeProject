#ifndef UNIVERSAL_VOLUMETRIC_FOG_INCLUDED
#define UNIVERSAL_VOLUMETRIC_FOG_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/VolumeRendering.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"

#if !defined(SHADER_STAGE_COMPUTE)

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareExposureTexture.hlsl"

TEXTURE3D(_FogColumns);
TEXTURE2D_X(_MaxZMaskTexture);

float4 _DepthEncodingParams;
float4 _FogColumnGridSize;
float4 _FogColumnKnotParams; // x = knots per fog column

#endif // !defined(SHADER_STAGE_COMPUTE)

// Must match VolumetricFogDensityMode
#define VOLUMETRIC_FOG_DENSITY_MODE_CONSTANT 0
#define VOLUMETRIC_FOG_DENSITY_MODE_HEIGHT   1
#define VOLUMETRIC_FOG_DENSITY_MODE_TEXTURE  2

struct FogColumnSchedule
{
    float frontKnotsPerLogDepth;   // knots per unit of log depth up to knot minKnot
    float opaqueKnotsPerLogDepth;  // from there to knot maxKnot
    float behindKnotsPerLogDepth;  // and past it, up to knot lastKnot
    uint  minKnot;                 // the knot at the nearest opaque depth
    uint  maxKnot;                 // the knot at the farthest
    uint  lastKnot;                // the farthest knot short of infinity
    bool  endsAtInfinity;          // the knot after lastKnot sits at infinity, holding the fog to there
};

uint ZBinLogSlice(float linearEyeDepth, uint numSlices, float4 encodingParams)
{
    float e = saturate(EncodeLogarithmicDepthGeneralized(linearEyeDepth, encodingParams));
    return min((uint)(e * numSlices), numSlices - 1);
}

#define FOG_COLUMN_DENSITY_MAX_SUBTAPS 4

float4 SampleDensityTextureSegment(TEXTURE3D_PARAM(tex, samp), float3 uvwStart, float3 uvwEnd, float3 uvwAcross, float alongLength, float width)
{
    uint subTaps = clamp((uint)ceil(alongLength * rcp(max(width, FLT_EPS))), 1u, FOG_COLUMN_DENSITY_MAX_SUBTAPS);
    float3 uvwAlong = (uvwEnd - uvwStart) * rcp((float)subTaps);
    float4 sum = 0;
    UNITY_UNROLL
    for (uint i = 0; i < FOG_COLUMN_DENSITY_MAX_SUBTAPS; i++)
    {
        if (i >= subTaps)
            break;
        sum += tex.SampleGrad(samp, uvwStart + (i + 0.5) * uvwAlong, uvwAlong, uvwAcross);
    }
    return sum * rcp((float)subTaps);
}

FogColumnSchedule UnpackFogColumnSchedule(float4 texel, uint numKnots)
{
    uint knots = (uint)texel.w;
    FogColumnSchedule schedule;
    schedule.frontKnotsPerLogDepth = texel.x;
    schedule.opaqueKnotsPerLogDepth = texel.y;
    schedule.behindKnotsPerLogDepth = texel.z;
    schedule.minKnot = (knots & 255) + 1;
    schedule.maxKnot = schedule.minKnot + ((knots >> 8) & 255);
    schedule.lastKnot = schedule.maxKnot + (knots >> 16);
    schedule.endsAtInfinity = schedule.lastKnot < numKnots;
    return schedule;
}

uint FogSamplesBeforeKnot(uint knot, uint numKnots, uint numSamples)
{
    return knot * numSamples / numKnots;
}

#if defined(SHADER_STAGE_COMPUTE)
uint2 PackFogColumnDensity(float4 density, float ambientMultiplier)
{
    // 9-bit mantissas sharing a 5-bit exponent biased by 15, the exponent read from the largest channel's float bits
    float3 rgb = clamp(density.rgb, 0, 65408.0);
    float maxChannel = Max3(rgb.r, rgb.g, rgb.b);
    int exponent = max((int)((asuint(maxChannel) >> 23) & 0xFF) - 127, -16) + 16;
    float scale = exp2((float)(24 - exponent));
    if (maxChannel * scale + 0.5 >= 512)
    {
        exponent++;
        scale *= 0.5;
    }
    uint3 mantissa = (uint3)(rgb * scale + 0.5);
    uint rgb9e5 = mantissa.r | (mantissa.g << 9) | (mantissa.b << 18) | ((uint)exponent << 27);
    return uint2(rgb9e5, f32tof16(density.a) | (f32tof16(ambientMultiplier) << 16));
}

// RGB = mean scattering, A = mean extinction
float4 UnpackFogColumnDensity(uint2 packedValue)
{
    uint rgb9e5 = packedValue.x;
    float3 mantissa = (float3)(uint3(rgb9e5, rgb9e5 >> 9, rgb9e5 >> 18) & 0x1FF);
    return float4(mantissa * exp2((float)(rgb9e5 >> 27) - 24), f16tof32(packedValue.y));
}

float UnpackFogColumnAmbientMultiplier(uint2 packedValue)
{
    return f16tof32(packedValue.y >> 16);
}
#endif

float FogKnotDepth(float knot, FogColumnSchedule schedule, float4 decodingParams)
{
    float minKnot = (float)schedule.minKnot;
    float maxKnot = (float)schedule.maxKnot;
    float logDepth = min(knot, minKnot) * rcp(schedule.frontKnotsPerLogDepth);
    if (knot > minKnot)
        logDepth += (min(knot, maxKnot) - minKnot) * rcp(schedule.opaqueKnotsPerLogDepth);
    if (knot > maxKnot)
        logDepth += (knot - maxKnot) * rcp(schedule.behindKnotsPerLogDepth);
    return DecodeLogarithmicDepthGeneralized(logDepth, decodingParams);
}

float FogKnotPosition(float logDepth, FogColumnSchedule schedule)
{
    float minKnot = (float)schedule.minKnot;
    float maxKnot = (float)schedule.maxKnot;
    float knotPosition = logDepth * schedule.frontKnotsPerLogDepth;
    if (knotPosition > minKnot)
    {
        float logDepthMin = minKnot * rcp(schedule.frontKnotsPerLogDepth);
        knotPosition = minKnot + (logDepth - logDepthMin) * schedule.opaqueKnotsPerLogDepth;
        if (knotPosition > maxKnot)
        {
            float logDepthMax = logDepthMin + (maxKnot - minKnot) * rcp(schedule.opaqueKnotsPerLogDepth);
            knotPosition = maxKnot + (logDepth - logDepthMax) * schedule.behindKnotsPerLogDepth;
        }
    }
    return knotPosition;
}

#if !defined(SHADER_STAGE_COMPUTE)

// RGB = radiance, A = opacity
float4 SampleFogColumns(float2 uv, float linearEyeDepth, bool toInfinity)
{
    uint numKnots = (uint)_FogColumnKnotParams.x;
    float2 texel = uv * _FogColumnGridSize.xy - 0.5;
    int2 baseColumn = (int2)floor(texel);
    float2 weights = frac(texel);
    // A column never needs to reach past the far end of the fog volume
    float logDepth = saturate(EncodeLogarithmicDepthGeneralized(linearEyeDepth, _DepthEncodingParams));

    float4 fogSum = 0;
    float weightSum = 0;
    UNITY_UNROLL
    for (int i = 0; i < 4; i++)
    {
        int2 offset = int2(i & 1, i >> 1);
        uint2 column = (uint2)clamp(baseColumn + offset, 0, (int2)_FogColumnGridSize.xy - 1);
        float bilinear = (offset.x ? weights.x : 1 - weights.x) * (offset.y ? weights.y : 1 - weights.y);
        FogColumnSchedule schedule = UnpackFogColumnSchedule(LOAD_TEXTURE2D_X(_MaxZMaskTexture, column), numKnots);

        float knotPosition = FogKnotPosition(logDepth, schedule);
        float weight = bilinear * saturate(1 - max(knotPosition - schedule.lastKnot, 0));
        knotPosition = min(knotPosition, (float)schedule.lastKnot);
        if (toInfinity)
        {
            knotPosition = numKnots;
            weight = schedule.endsAtInfinity ? bilinear : 0;
        }

        float3 uvw = float3((column + 0.5) * _FogColumnGridSize.zw, (knotPosition - 0.5) * rcp((float)numKnots));
        float4 fog = saturate(knotPosition) * SAMPLE_TEXTURE3D_LOD(_FogColumns, sampler_LinearClamp, uvw, 0);

        fogSum += weight * fog;
        weightSum += weight;
    }
    // The pixel's own column is always among the four, and reaches its depth, so the weights never all vanish
    return DelinearizeRGBA(fogSum * rcp(max(weightSum, FLT_EPS)));
}

half3 MixVolumetricFog(half3 color, half alpha, half blendMode, bool useAlphaPremultiply, float4 positionCS)
{
#if defined(_FOG_VOLUMETRIC)
    // positionCS.w is the fragment's linear eye depth for perspective projections; the fog
    // feature never runs for orthographic cameras.
    float4 fogSample = SampleFogColumns(GetNormalizedScreenSpaceUV(positionCS), positionCS.w, false);
    float3 fogRadiance = fogSample.rgb;
    float opacity = fogSample.a;

    // The fog stack accumulates unexposed radiance, while callers pass in their already
    // pre-exposed shaded color, so the in-scattering must be exposed here to match.
    fogRadiance *= GetPreExposureMultiplier();

    bool premultipliedBlend = blendMode == 1.0 || useAlphaPremultiply;

    if (blendMode == 2.0)
    {
        // Additive surfaces only add light on top of an already fogged background, so the fog's
        // in-scattering is already on screen; extinction alone fades them out.
        color *= half(1.0 - opacity);
    }
    else if (blendMode == 3.0)
    {
        // Multiplicative surfaces scale the background; deep fog fades the factor to 1.
        color = lerp(color, half3(1.0, 1.0, 1.0), half(opacity));
    }
    else if (premultipliedBlend)
    {
        // Blended One / OneMinusSrcAlpha, so scale the in-scattering by coverage here: the
        // (1 - alpha) share of the pixel shows background that was already fogged at its own
        // depth by the fullscreen pass.
        color = color * half(1.0 - opacity) + half3(fogRadiance) * alpha;
    }
    else
    {
        // Plain alpha: the blend unit multiplies this output by alpha, which supplies the same
        // coverage scaling on the in-scattering.
        color = color * half(1.0 - opacity) + half3(fogRadiance);
    }
#endif

    return color;
}

#endif // !defined(SHADER_STAGE_COMPUTE)

#endif
