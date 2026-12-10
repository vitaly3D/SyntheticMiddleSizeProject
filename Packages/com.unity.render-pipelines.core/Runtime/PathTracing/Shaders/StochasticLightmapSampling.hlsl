#ifndef _PATHTRACING_STOCHASTICLIGHTMAPSAMPLING_HLSL_
#define _PATHTRACING_STOCHASTICLIGHTMAPSAMPLING_HLSL_

// Silence FXC's annoying "potentially uninitialized variable" warnings
#pragma warning (disable : 4000)

#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/RayQuery.hlsl"
#include "PathTracingCommon.hlsl"

UnifiedRT::Ray MakeUVRay(float2 origin)
{
    UnifiedRT::Ray uvRay;
    uvRay.direction = float3(0.0, 0.0, 1.0);
    uvRay.tMax = 0.0002;
    uvRay.tMin = 0.0;
    uvRay.origin = float3(origin, -0.0001);
    return uvRay;
};

UnifiedRT::Hit TraceUVRay(uint threadIndex, uint groupThreadIndex, UnifiedRT::RayTracingAccelStruct uvAccelStruct, UnifiedRT::Ray uvRay)
{
    UNIFIED_RT_RAY_QUERY_TYPE(UnifiedRT::kRayFlagForceOpaque) rayQuery;
    UNIFIED_RT_INIT_RAY_QUERY(UnifiedRT::kRayFlagForceOpaque, rayQuery, threadIndex, groupThreadIndex, uvAccelStruct, UnifiedRT::kRayFlagNone, 0xFFFFFFFF, uvRay);

    while (rayQuery.Proceed())
    {
    }

    UnifiedRT::Hit hit = UnifiedRT::Hit::Invalid();
    if (rayQuery.CommittedStatus() != UnifiedRT::kCommittedNothing)
    {
        hit.instanceID = rayQuery.CommittedInstanceID();
        hit.primitiveIndex = rayQuery.CommittedPrimitiveIndex();
        hit.hitDistance = rayQuery.CommittedRayT();
        hit.uvBarycentrics = rayQuery.CommittedTriangleBarycentrics();
        hit.isFrontFace = rayQuery.CommittedTriangleFrontFace();
    }

    return hit;
}

UnifiedRT::Hit LightmapSampleTexelOffset(
    float2 texelPos,
    float2 texelOffset,
    float2 resolution,
    float2 instanceScale,
    uint threadIndex, uint groupThreadIndex,
    UnifiedRT::RayTracingAccelStruct uvAccelStruct,
    half2 uvFallback)
{
    // No valid uv data for this texel?
    if (uvFallback.x < 0)
        return UnifiedRT::Hit::Invalid();

    // select a random point in the texel
    const float2 scaledResolution = resolution * instanceScale;
    const float2 texelSample = (texelPos + texelOffset) / scaledResolution;

    // shoot a random ray towards the texel
    const UnifiedRT::Ray uvRay = MakeUVRay(texelSample);
    UnifiedRT::Hit randomUVHit = TraceUVRay(threadIndex, groupThreadIndex, uvAccelStruct, uvRay);
    if (randomUVHit.IsValid())
    {
        return randomUVHit;
    }
    else
    {
        // use fallback uv
        const float2 fallbackUvSample = (texelPos + uvFallback) / scaledResolution;
        const UnifiedRT::Ray uvRay = MakeUVRay(fallbackUvSample);
        return TraceUVRay(threadIndex, groupThreadIndex, uvAccelStruct, uvRay);
    }
    return UnifiedRT::Hit::Invalid();
}

#endif
