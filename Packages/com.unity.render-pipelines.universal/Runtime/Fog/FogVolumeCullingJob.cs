#if VOLUMETRIC_FOG

using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace UnityEngine.Rendering.Universal
{
    struct FogVolumeProperties
    {
        public float4 scattering;
        public float3 densityTextureTiling;
        public float3 densityTextureScrollSpeed;
        public int blendPriority;
        public EntityId entityId;
        public FogVolumeDensityMode densityMode;
        public FogVolumeBlendMode blendMode;
        public bool overrideAmbientMultiplier;
        public float ambientMultiplier;
#if UNITY_EDITOR
        public ulong sceneCullingMask;
#endif
    }

    // Must match k_FogVolumeFlag* in VolumeVoxelization.compute.
    [Flags]
    enum FogVolumeFlags : uint
    {
        DensityTexture = 1,
        OverrideAmbientMultiplier = 2,
    }

    // Must match FogVolumeData in VolumeVoxelization.compute.
    struct FogVolumeData
    {
        public float4 axisX;
        public float4 axisY;
        public float4 axisZ;
        public float4 center;
        public float4 scattering;
        public float4 columnBounds; // Screen rect in fog columns: xy = bottom-left corner, zw = top-right corner
        public float3 densityTextureTiling;
        public uint flags; // Bits 0-1 = FogVolumeFlags, bits 2+ = FogVolumeBlendMode; completes a 16-byte row with densityTextureTiling
        public float3 densityTextureScrollSpeed;
        public float ambientMultiplier; // 16-byte boundary
    }

    struct FogVolumeSortKey : IComparable<FogVolumeSortKey>
    {
        public int blendPriority;
        public EntityId entityId;
        public int fogVolumeIndex;

        public int CompareTo(FogVolumeSortKey other)
        {
            // Blend priority, ascending
            int result = blendPriority.CompareTo(other.blendPriority);

            // EntityId, ascending (tie-break)
            if (result == 0)
                result = entityId.CompareTo(other.entityId);

            return result;
        }
    }

    struct FogVolumeBox
    {
        public float3 center;
        public float3x3 halfAxes;
        public float3x3 worldToLocal;

        public FogVolumeBox(in float4x4 localToWorld)
        {
            center = localToWorld.c3.xyz;
            halfAxes = 0.5f * math.float3x3(localToWorld.c0.xyz, localToWorld.c1.xyz, localToWorld.c2.xyz);
            worldToLocal = math.inverse(halfAxes);
        }

        public float3 GetCorner(int index)
        {
            float3 signs = math.select(math.float3(-1.0f), math.float3(1.0f), (index & math.int3(1, 2, 4)) != 0);
            return center + math.mul(halfAxes, signs);
        }

        public bool IsBehindPlane(float4 plane)
        {
            float radius = math.csum(math.abs(math.mul(plane.xyz, halfAxes)));
            return math.dot(plane.xyz, center) + plane.w < -radius;
        }

        public float GetDistance(float3 point)
        {
            float3 offset = point - center;
            float3 pointLS = math.mul(worldToLocal, offset);
            float3 excess = pointLS - math.clamp(pointLS, -1.0f, 1.0f);
            if (math.all(excess == 0.0f))
                return 0.0f;

            // Exact for orthogonal axes and never overestimates for sheared ones.
            float3 direction = math.normalize(math.mul(halfAxes, excess));
            return math.max(0.0f, math.dot(direction, offset) - math.csum(math.abs(math.mul(direction, halfAxes))));
        }
    }

    [BurstCompile]
    struct FogVolumeCullingJob : IJob
    {
        const float k_MinHalfExtent = 0.0005f;

        [ReadOnly] public NativeArray<FogVolumeBox> boxes;
        [ReadOnly] public NativeArray<FogVolumeProperties> properties;
        [ReadOnly] public NativeArray<int> layers;
        public int numFogVolumes;

        public int cullingMask;
#if UNITY_EDITOR
        public ulong sceneCullingMask;
#endif
        public float4x4 worldToClip;
        public float3 cameraPosition;
        public float3 cameraForward;
        public float farDepth;
        public float2 numColumns;

        public NativeArray<FogVolumeSortKey> sortKeys;
        public NativeArray<FogVolumeData> fogVolumeData;
        public NativeReference<int> numVisible;

        public void Execute()
        {
            var rows = math.transpose(worldToClip);
            var left = rows.c3 + rows.c0;
            var right = rows.c3 - rows.c0;
            var bottom = rows.c3 + rows.c1;
            var top = rows.c3 - rows.c1;

            int count = 0;
            for (int i = 0; i < numFogVolumes; ++i)
            {
                if ((cullingMask & (1 << layers[i])) == 0)
                    continue;

#if UNITY_EDITOR
                if ((sceneCullingMask & properties[i].sceneCullingMask) == 0)
                    continue;
#endif

                var box = boxes[i];

                if (math.abs(math.determinant(box.halfAxes)) < k_MinHalfExtent * k_MinHalfExtent * k_MinHalfExtent)
                    continue;

                if (box.IsBehindPlane(left) ||
                    box.IsBehindPlane(right) ||
                    box.IsBehindPlane(bottom) ||
                    box.IsBehindPlane(top))
                    continue;

                float nearestDepth = math.dot(box.center - cameraPosition, cameraForward) -
                    math.csum(math.abs(math.mul(cameraForward, box.halfAxes)));
                if (nearestDepth >= farDepth)
                    continue;

                sortKeys[count++] = new FogVolumeSortKey
                {
                    blendPriority = properties[i].blendPriority,
                    entityId = properties[i].entityId,
                    fogVolumeIndex = i,
                };
            }

            sortKeys.GetSubArray(0, count).Sort();

            for (int i = 0; i < count; ++i)
            {
                int fogVolumeIndex = sortKeys[i].fogVolumeIndex;
                fogVolumeData[i] = ConvertToGPUData(boxes[fogVolumeIndex], properties[fogVolumeIndex]);
            }

            numVisible.Value = count;
        }

        FogVolumeData ConvertToGPUData(in FogVolumeBox box, in FogVolumeProperties fogVolumeProperties)
        {
            float2 ndcMin = float.MaxValue;
            float2 ndcMax = float.MinValue;
            bool coversScreen = box.GetDistance(cameraPosition) == 0.0f;

            for (int corner = 0; corner < 8; ++corner)
            {
                float3 cornerWS = box.GetCorner(corner);
                float4 cornerCS = math.mul(worldToClip, math.float4(cornerWS, 1.0f));
                if (cornerCS.w <= 0.0f)
                {
                    coversScreen = true;
                    continue;
                }

                float2 cornerNDC = cornerCS.xy / cornerCS.w;
                ndcMin = math.min(ndcMin, cornerNDC);
                ndcMax = math.max(ndcMax, cornerNDC);
            }

            // Fog columns run up the screen from its bottom left corner, as _FogColumnCoordToViewDirWS lays them out
            float2 columnMin = 0.0f;
            float2 columnMax = numColumns;
            if (!coversScreen)
            {
                columnMin = math.max((ndcMin * 0.5f + 0.5f) * numColumns - 1.0f, 0.0f);
                columnMax = math.min((ndcMax * 0.5f + 0.5f) * numColumns + 1.0f, numColumns);
            }

            var worldToLocalRows = math.transpose(box.worldToLocal);

            return new FogVolumeData
            {
                axisX = math.float4(worldToLocalRows.c0, 0.0f),
                axisY = math.float4(worldToLocalRows.c1, 0.0f),
                axisZ = math.float4(worldToLocalRows.c2, 0.0f),
                center = math.float4(box.center, 0.0f),
                scattering = fogVolumeProperties.scattering,
                columnBounds = math.float4(columnMin, columnMax),
                densityTextureTiling = fogVolumeProperties.densityTextureTiling,
                flags = (fogVolumeProperties.densityMode == FogVolumeDensityMode.Texture ? (uint)FogVolumeFlags.DensityTexture : 0u)
                    | (fogVolumeProperties.overrideAmbientMultiplier ? (uint)FogVolumeFlags.OverrideAmbientMultiplier : 0u)
                    | ((uint)fogVolumeProperties.blendMode << 2),
                densityTextureScrollSpeed = fogVolumeProperties.densityTextureScrollSpeed,
                ambientMultiplier = fogVolumeProperties.ambientMultiplier,
            };
        }
    }
}

#endif
