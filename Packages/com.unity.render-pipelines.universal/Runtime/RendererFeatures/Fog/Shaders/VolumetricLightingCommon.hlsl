#ifndef VOLUMETRIC_LIGHTING_COMMON_HLSL
#define VOLUMETRIC_LIGHTING_COMMON_HLSL

#if defined(SUPPORT_LOCAL_LIGHTS_SHADOWS)
    #define SUPPORT_LOCAL_LIGHTS
    #define _ADDITIONAL_LIGHT_SHADOWS
#endif

#if defined(SUPPORT_LOCAL_LIGHTS)
    #define _CLUSTER_LIGHT_LOOP
    // The local light shadows and cookies are sampled at taps shared along each column
    #if defined(SUPPORT_LOCAL_LIGHTS_SHADOWS) || defined(_LIGHT_COOKIES)
        #define SUPPORT_LOCAL_LIGHTS_TAPS
    #endif
#endif

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/VolumeRendering.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Shadow/ShadowMoments.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RealtimeLights.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VolumetricFog.hlsl"

#define GROUP_SIZE 8

// ---------------------------------------------------------------------------
// Constants
// ---------------------------------------------------------------------------
CBUFFER_START(FogColumnConstants)
    float4x4 _FogColumnCoordToViewDirWS;
    float4   _DepthDecodingParams;
    float4   _FogColumnGridSize; // (w, h, 1/w, 1/h)
    float4   _CameraPositionWS; // xyz = world-space camera position
    uint     _FogColumnNumKnots; // knots per fog column; the light Z-bins have a log slice per knot
    float    _CameraNearPlane;
    uint     _NumLocalTaps; // local light shadow and cookie taps per column, 0 turns both off
    uint     _LocalTapMaxLights; // the tapped lights a column holds, at most LOCAL_TAP_MAX_LIGHTS
    uint     _LocalTapMaxTaps; // the taps a column holds, at most LOCAL_TAP_MAX_TAPS
CBUFFER_END

// ---------------------------------------------------------------------------
// Resources
// ---------------------------------------------------------------------------
TEXTURE2D_X(_MaxZMaskTexture); // the per-column knot schedules, see UnpackFogColumnSchedule

#if defined(SUPPORT_LOCAL_LIGHTS)
StructuredBuffer<uint> _SliceZBins;

struct SliceClusterIterator
{
    uint tileWordsOffset;
    // The log slices the segment spans; a sub-slice of a cut column can straddle two
    uint logSliceLo;
    uint logSliceHi;
    uint tileMask;
    // Next light index in the low 16 bits, the max light index in the high 16 bits.
    uint entityIndexNextMax;
};

bool SliceClusterNext(inout SliceClusterIterator it, out uint entityIndex)
{
    uint maxIndex = it.entityIndexNextMax >> 16;
    [loop] while (it.tileMask == 0 && (it.entityIndexNextMax & 0xFFFF) <= maxIndex)
    {
        uint wordIndex = (it.entityIndexNextMax & 0xFFFF) >> 5;
        uint sliceWord = 0;
        for (uint logSlice = it.logSliceLo; logSlice <= it.logSliceHi; logSlice++)
            sliceWord |= _SliceZBins[logSlice * (1 + URP_FP_WORDS_PER_TILE) + 1 + wordIndex];
        it.tileMask = LoadTileWord(it.tileWordsOffset + wordIndex) & sliceWord
            & (0xFFFFFFFFu << (it.entityIndexNextMax & 0x1F)) & (0xFFFFFFFFu >> (31 - min(31, maxIndex - wordIndex * 32)));
        it.entityIndexNextMax = (it.entityIndexNextMax + 32) & ~31;
    }
    bool hasNext = it.tileMask != 0;
    uint bitIndex = firstbitlow(it.tileMask);
    it.tileMask ^= (1u << bitIndex);
    entityIndex = ((it.entityIndexNextMax - 32) & (0xFFFFu & ~31)) + bitIndex;
    return hasNext;
}
#endif

#if defined(SUPPORT_LOCAL_LIGHTS_TAPS)
#define LOCAL_TAP_MAX_LIGHTS 8
#define LOCAL_TAP_MAX_TAPS 63
// Size the column's words for the lights and taps the frame can need, which LocalLightTapsPass bounds on the CPU
#define LOCAL_TAP_FIRST_WORD (1 + 2 * _LocalTapMaxLights)
#define LOCAL_TAP_WORDS (LOCAL_TAP_FIRST_WORD + _LocalTapMaxTaps)

// Per-column words, laid out by the LocalLightTaps kernel and read by the lighting kernel. n: light with a shadow or a
// cookie crossed by the column, t: tap, both in light index order.
//   0             tapped light count
//   1+2n          [31:26 end cut | 25:20 start cut | 19:14 tap count | 13:8 first tap | 7:0 light index]
//   2+2n          [31:16 angle per tap (half) | 15:0 start angle (half)]
//   FIRST_WORD+t  [31:24 weight (log) | 23:0 shadow visibility times cookie, 8 bits per channel]
// A light's taps are equiangular about the perpendicular from the light to the ray, on a grid anchored at the light's
// own range entry and sized by its own range, so that neighbouring columns lay the same taps over the same light however
// their knots and depth ranges differ. A column fetches only the taps that fall within it, and cuts the first and last
// of them to its ends, which the start and end cuts hold as 63rds of those taps. The grid has the finer of the shadow
// and cookie sample counts; the coarser is sampled over groups of a power of two taps, aligned to the grid, and held.
// The words of a thread group's columns are stored together, each word's lanes contiguous, so that a wave reads a word
// from consecutive addresses.

uint LocalTapColumnBase(uint2 groupId, uint threadInGroup)
{
    uint groupsPerRow = ((uint)_FogColumnGridSize.x + GROUP_SIZE - 1) / GROUP_SIZE;
    return (groupId.y * groupsPerRow + groupId.x) * (LOCAL_TAP_WORDS * GROUP_SIZE * GROUP_SIZE) + threadInGroup;
}

uint LocalTapWordIndex(uint word, uint columnBase)
{
    return columnBase + word * (GROUP_SIZE * GROUP_SIZE);
}

// A tap's weight in a step's average: the phase at the tap's middle, which is how the step's integral weights the angle
// the tap covers. The weights only matter relative to each other across a light's taps, and the phase spans a few
// orders of magnitude, so the byte holds log2 over [-8, 4]
uint PackLocalTapWeight(float weight)
{
    return (uint)(saturate((log2(max(weight, 0.00390625)) + 8) * (1.0 / 12.0)) * 255 + 0.5);
}

float UnpackLocalTapWeight(uint packedValue)
{
    return exp2((float)packedValue * (12.0 / 255.0) - 8);
}
#endif

// ---------------------------------------------------------------------------
// Columns
// ---------------------------------------------------------------------------
// A fog column's ray and extent, which the taps and the lighting kernels lay out alike
struct FogColumn
{
    float3 rayOriginWS;
    float3 rayDirWS;
    float unitPlaneDist; // the distance along the ray per unit of eye depth
    float columnWidthPerDist; // the width of a column per meter of distance along the ray
    FogColumnSchedule schedule;
    // The column's extent along the ray, short of infinity
    float tNear;
    float tFar;
#if defined(SUPPORT_LOCAL_LIGHTS)
    uint tileWordsOffset;
#endif
};

FogColumn LoadFogColumn(uint2 columnCoord)
{
    /*
     * Side view in view space, camera looking along +z:
     *
     *          z = 1   z = d
     *            │       │
     * camera ●───┼───────┼────►  +z (center pixel)
     *         ╲  │       │
     *          ╲ │       │
     *           ╲│       │
     *            ● ←─────┼──── unitPlaneHit = (x, y, 1) in view space
     *            │╲      │
     *            │ ╲     │
     *            │  ╲    │
     *            │   ╲   │
     *            │    ╲  │
     *            │     ╲ │
     *            │      ╲│
     *            │       ●  ← t0
     */
    float2 centerCoord = columnCoord + float2(0.5, 0.5);
    // Where the ray intersects with the z = 1 plane in view-space
    float3 unitPlaneHit = mul(-float4(centerCoord, 1, 1), _FogColumnCoordToViewDirWS).xyz;
    FogColumn column;
    column.unitPlaneDist = length(unitPlaneHit);
    float rcpUnitPlaneDist = rcp(column.unitPlaneDist);
    column.columnWidthPerDist = length(_FogColumnCoordToViewDirWS[0].xyz) * rcpUnitPlaneDist;
    column.rayOriginWS = _CameraPositionWS.xyz;
    column.rayDirWS = unitPlaneHit * rcpUnitPlaneDist;
    // Where the column's knots sit along the ray, see FogColumnSchedule
    column.schedule = UnpackFogColumnSchedule(LOAD_TEXTURE2D_X(_MaxZMaskTexture, columnCoord), _FogColumnNumKnots);
    column.tNear = _CameraNearPlane * column.unitPlaneDist;
    column.tFar = FogKnotDepth(column.schedule.lastKnot, column.schedule, _DepthDecodingParams) * column.unitPlaneDist;
#if defined(SUPPORT_LOCAL_LIGHTS)
    uint2 tileCoord = uint2(centerCoord * _FogColumnGridSize.zw * URP_FP_TILE_SCALE);
    column.tileWordsOffset = (tileCoord.y * URP_FP_TILE_COUNT_X + tileCoord.x) * URP_FP_WORDS_PER_TILE;
#endif
    return column;
}

#if defined(SUPPORT_LOCAL_LIGHTS)
// Drop the perpendicular from a light to the column's ray, softening the light to a sphere.
void LightRayPerpendicular(FogColumn column, float3 lightPositionWS, out float3 originToLight, out float tClosest, out float DSq)
{
    originToLight = lightPositionWS - column.rayOriginWS;
    tClosest = dot(originToLight, column.rayDirWS);
    float rayToLightSq = max(dot(originToLight, originToLight) - tClosest * tClosest, 0);
    float emissionRadius = 0.2836 * column.columnWidthPerDist * clamp(tClosest, column.tNear, column.tFar);
    DSq = max(rayToLightSq + emissionRadius * emissionRadius, FLT_MIN);
}

// Project a spot's axis onto the plane of the light and the ray.
void SpotAxisInRayPlane(FogColumn column, float3 spotAxis, float3 originToLight, float tClosest, float rcpD, out float axisInPlane, out float axisTheta)
{
    float axisAcross = dot(spotAxis, tClosest * column.rayDirWS - originToLight) * rcpD;
    float axisAlong = dot(spotAxis, column.rayDirWS);
    axisInPlane = sqrt(axisAcross * axisAcross + axisAlong * axisAlong);
    axisTheta = FastAtan2(axisAlong, axisAcross);
}
#endif

#endif
