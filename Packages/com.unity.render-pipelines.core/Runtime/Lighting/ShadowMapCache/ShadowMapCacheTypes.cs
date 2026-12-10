using System;

namespace UnityEngine.Rendering
{
    internal struct ShadowMapCacheLight
    {
        public EntityId lightId;
        public int sliceCount;
        public int resolution;
        public Hash128 lightVolumeHash;
        public Hash128 shadowSettingsHash;
        public uint requestCount;
        public int cullingMask;
        public ShadowMapCacheBoundsRequests boundsRequests;
    }

    internal sealed class ShadowMapCacheBoundsRequests
    {
        public const int k_Capacity = 16;

        readonly Bounds[] m_Bounds = new Bounds[k_Capacity];

        public uint count { get; private set; }

        public void Add(Bounds worldBounds)
        {
            m_Bounds[count % k_Capacity] = worldBounds;
            ++count;
        }

        public Bounds Get(uint index) => m_Bounds[index % k_Capacity];
    }

    internal struct ShadowMapCacheFrame
    {
        public int frameIndex;
        public int atlasSize;
        public uint atlasGeneration;
        public long budgetTexels;
        public int minBlockSize;
    }

    internal struct ShadowMapCacheSlice
    {
        public Matrix4x4 viewMatrix;
        public Matrix4x4 projectionMatrix;
        public Matrix4x4 shadowMapTransform;
    }

    internal enum ShadowMapCacheLightStatus
    {
        NoSlot,
        Invalid,
        Valid,
        RefreshRequested,
    }

    [Flags]
    internal enum ShadowMapCacheInvalidation
    {
        None = 0,
        FirstUse = 1 << 0,
        LightVolumeChanged = 1 << 1,
        ShadowSettingsChanged = 1 << 2,
        ResolutionChanged = 1 << 3,
        AtlasLost = 1 << 4,
        Requested = 1 << 5,
        Evicted = 1 << 6,
        ContentViewLost = 1 << 7,
        BoundsRequested = 1 << 8,
    }

    internal struct ShadowMapCacheLightDecision
    {
        public EntityId lightId;
        public ShadowMapCacheLightStatus status;
        public ShadowMapCacheInvalidation invalidation;
    }

    internal enum ShadowMapCacheSliceAction
    {
        RenderLive,
        RenderToCache,
        Reuse,
    }

    internal enum ShadowMapCacheLiveReason
    {
        None,
        NotCached,
        NoSlot,
        AtlasIncompatible,
        LightChanged,
        NotRenderedYet,
        ContentMismatch,
        ResolutionDiffers,
        CullingPending,
        LayerCullDistances,
    }

    internal struct ShadowMapCacheView
    {
        public EntityId viewId;
        public CameraType cameraType;
        public bool rendersToTexture;
        public bool atlasCompatible;
        public int cullingMask;
        public bool usesLayerCullDistances;
    }

    internal static class ShadowMapCacheLayerCulling
    {
        const int k_LayerCount = 32;

        public static bool UsesLayerCullDistances(Camera camera)
        {
            Span<float> layerCullDistances = stackalloc float[k_LayerCount];
            CameraBridge.GetLayerCullDistances(camera, layerCullDistances);
            return UsesLayerCullDistances(layerCullDistances);
        }

        public static bool UsesLayerShadowCullDistances(Light light)
        {
            Span<float> layerShadowCullDistances = stackalloc float[k_LayerCount];
            LightBridge.GetLayerShadowCullDistances(light, layerShadowCullDistances);
            return UsesLayerCullDistances(layerShadowCullDistances);
        }

        public static bool UsesLayerCullDistances(ReadOnlySpan<float> layerCullDistances)
        {
            foreach (float distance in layerCullDistances)
            {
                if (distance != 0.0f)
                    return true;
            }
            return false;
        }
    }
}
