#ifndef _PATHTRACING_TRACERAYPATHTRACING_HLSL_
#define _PATHTRACING_TRACERAYPATHTRACING_HLSL_

#ifdef TERRAIN_RAY_MARCHING_ENABLED
    #if defined(_UNIFIEDRAYTRACING_RAYQUERYSOFTWARE_HLSL_) && !defined(UNIFIED_RT_ENABLE_RAY_QUERIES_PROCEDURAL_PRIMITIVES)
        #error "Include TraceRayPathTracing.hlsl before any other file that includes RayQuery.hlsl."
    #endif
    #define UNIFIED_RT_ENABLE_RAY_QUERIES_PROCEDURAL_PRIMITIVES
#endif

#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/RayQuery.hlsl"
#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/FetchGeometry.hlsl"
#include "PathTracingCommon.hlsl"
#include "PathTracingMaterials.hlsl"

#pragma warning(disable : 3557)

float3 LoadMaterialTransmission(UnifiedRT::InstanceData instanceInfo, float2 uv0)
{
    int materialIndex = instanceInfo.userMaterialID;
    PTMaterial matInfo = g_MaterialList[materialIndex];

    bool pointSampleTransmission = (matInfo.flags & 4) != 0;

    return saturate(SampleAtlas(g_TransmissionTextures, sampler_g_TransmissionTextures, matInfo.transmissionTextureIndex, uv0, matInfo.transmissionScale, matInfo.transmissionOffset, MaterialPool::GetTransmissionWrapMode(matInfo), pointSampleTransmission).rgb);
}

float3 LoadCandidateTransmission(UnifiedRT::Hit candidate)
{
    UnifiedRT::InstanceData instanceInfo = UnifiedRT::GetInstance(candidate.instanceID);
    UnifiedRT::HitGeomAttributes attributes = UnifiedRT::FetchHitGeomAttributes(candidate);
    return LoadMaterialTransmission(instanceInfo, attributes.uv0.xy);
}

#ifdef TERRAIN_RAY_MARCHING_ENABLED
bool IntersectTerrainTile(uint instanceID, uint tileIndex, float3 worldRayOrigin, float3 worldRayDirection, float rayTMin, float closestHitT, out float hitT, out float2 hitUv, out bool isFrontFace)
{
    bool hit = RayMarchTerrainTile(instanceID, tileIndex, worldRayOrigin, worldRayDirection, closestHitT, hitT, isFrontFace, hitUv);
    return hit && hitT < closestHitT && hitT >= rayTMin;
}
#endif

UnifiedRT::Hit TraceRayClosestHit(uint threadIndex, uint groupThreadIndex, UnifiedRT::RayTracingAccelStruct accelStruct, uint instanceMask, UnifiedRT::Ray ray, uint rayFlags)
{
    UNIFIED_RT_RAY_QUERY_TYPE(UnifiedRT::kRayFlagForceOpaque) rayQuery;
    UNIFIED_RT_INIT_RAY_QUERY(UnifiedRT::kRayFlagForceOpaque, rayQuery, threadIndex, groupThreadIndex, accelStruct, rayFlags, instanceMask, ray);

#ifdef TERRAIN_RAY_MARCHING_ENABLED
    float2 terrainHitUv = 0;
    bool terrainHitIsFrontFace = false;
    while (rayQuery.Proceed())
    {
        float hitT;
        float2 hitUv;
        bool isFrontFace;
        if (IntersectTerrainTile(rayQuery.CandidateInstanceID(), rayQuery.CandidatePrimitiveIndex(), rayQuery.WorldRayOrigin(), rayQuery.WorldRayDirection(), rayQuery.RayTMin(), rayQuery.CommittedRayT(), hitT, hitUv, isFrontFace))
        {
            terrainHitUv = hitUv;
            terrainHitIsFrontFace = isFrontFace;
            rayQuery.CommitProceduralPrimitiveHit(hitT);
        }
    }
#else
    while (rayQuery.Proceed())
    {
    }
#endif

    UnifiedRT::Hit hit = UnifiedRT::Hit::Invalid();
    const uint committedStatus = rayQuery.CommittedStatus();
    if (committedStatus != UnifiedRT::kCommittedNothing)
    {
        hit.instanceID = rayQuery.CommittedInstanceID();
        hit.primitiveIndex = rayQuery.CommittedPrimitiveIndex();
        hit.hitDistance = rayQuery.CommittedRayT();
        hit.uvBarycentrics = rayQuery.CommittedTriangleBarycentrics();
        hit.isFrontFace = rayQuery.CommittedTriangleFrontFace();
#ifdef TERRAIN_RAY_MARCHING_ENABLED
        if (committedStatus == UnifiedRT::kCommittedProceduralHit)
        {
            hit.uvBarycentrics = terrainHitUv;
            hit.isFrontFace = terrainHitIsFrontFace;
        }
#endif
    }

    return hit;
}

#ifdef TRANSMISSION_ENABLED
static const uint kShadowRayQueryFlags = UnifiedRT::kRayFlagAcceptFirstHitAndEndSearch;
#else
static const uint kShadowRayQueryFlags = UnifiedRT::kRayFlagAcceptFirstHitAndEndSearch | UnifiedRT::kRayFlagForceOpaque;
#endif

bool TraceShadowRay(uint threadIndex, uint groupThreadIndex, UnifiedRT::RayTracingAccelStruct accelStruct, uint instanceMask, UnifiedRT::Ray ray, uint rayFlags, out float3 transmission)
{
    transmission = 1.0f;

    UNIFIED_RT_RAY_QUERY_TYPE(kShadowRayQueryFlags) rayQuery;
    UNIFIED_RT_INIT_RAY_QUERY(kShadowRayQueryFlags, rayQuery, threadIndex, groupThreadIndex, accelStruct, rayFlags, instanceMask, ray);

    while (rayQuery.Proceed())
    {
#ifdef TRANSMISSION_ENABLED
        const bool isNonOpaqueTriangle = rayQuery.CandidateType() == UnifiedRT::kCandidateNonOpaqueTriangle;
#else
        const bool isNonOpaqueTriangle = false;
#endif
        if (isNonOpaqueTriangle)
        {
            UnifiedRT::Hit candidate;
            candidate.instanceID = rayQuery.CandidateInstanceID();
            candidate.primitiveIndex = rayQuery.CandidatePrimitiveIndex();
            candidate.uvBarycentrics = rayQuery.CandidateTriangleBarycentrics();
            candidate.hitDistance = rayQuery.CandidateTriangleRayT();
            candidate.isFrontFace = rayQuery.CandidateTriangleFrontFace();

            // With proper support for IOR, the probability of refraction should be based on the materials fresnel.
            // We don't have this information, so we base it on average transmission color, which matches the old baker.
            // Additionally, we should divide the contribution of the ray by the probability of choosing either reflection or refraction,
            // but we intentionally don't do this, since the old baker didn't do it either.
            const float3 candidateTransmission = LoadCandidateTransmission(candidate);
            if (all(candidateTransmission < 0.000001f))
                rayQuery.CommitNonOpaqueTriangleHit();
            else
                transmission *= candidateTransmission;
        }
#ifdef TERRAIN_RAY_MARCHING_ENABLED
        else
        {
            float hitT;
            float2 hitUv;
            bool isFrontFace;
            if (IntersectTerrainTile(rayQuery.CandidateInstanceID(), rayQuery.CandidatePrimitiveIndex(), rayQuery.WorldRayOrigin(), rayQuery.WorldRayDirection(), rayQuery.RayTMin(), rayQuery.CommittedRayT(), hitT, hitUv, isFrontFace))
                rayQuery.CommitProceduralPrimitiveHit(hitT);
        }
#endif
    }

    return rayQuery.CommittedStatus() != UnifiedRT::kCommittedNothing;
}

#endif // _PATHTRACING_TRACERAYPATHTRACING_HLSL_
