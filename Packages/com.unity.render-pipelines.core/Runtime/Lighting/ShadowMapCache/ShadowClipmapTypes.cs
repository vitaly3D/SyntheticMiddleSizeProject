using System;

namespace UnityEngine.Rendering
{
    internal struct ShadowClipmapLevelGeometry : IEquatable<ShadowClipmapLevelGeometry>
    {
        public float texelSize;
        public int pageResolution;
        public int pagesPerSide;

        public int resolution => pageResolution * pagesPerSide;
        public float pageWorldSize => texelSize * pageResolution;
        public bool isValid => texelSize > 0.0f && pageResolution > 0 && pagesPerSide > 0;

        public bool Equals(ShadowClipmapLevelGeometry other)
        {
            return texelSize == other.texelSize && pageResolution == other.pageResolution && pagesPerSide == other.pagesPerSide;
        }

        public override bool Equals(object obj) => obj is ShadowClipmapLevelGeometry other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(texelSize, pageResolution, pagesPerSide);
    }

    internal struct ShadowClipmapDepthRange : IEquatable<ShadowClipmapDepthRange>
    {
        public float near;
        public float far;

        public bool isValid => far > near;

        public bool Contains(float min, float max) => isValid && min >= near && max <= far;

        public bool Equals(ShadowClipmapDepthRange other) => near == other.near && far == other.far;

        public override bool Equals(object obj) => obj is ShadowClipmapDepthRange other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(near, far);
    }

    internal struct ShadowClipmapCascade
    {
        public float sphereRadius;
        public float sphereDistance;
        public Vector3 sphereCentre;
        public float texelSize;
        public Vector2Int windowCentre;
    }

    internal struct ShadowClipmapLight
    {
        public EntityId lightId;
        public Quaternion rotation;
        public int cascadeCount;
        public int cascadeResolution;
        public int pageResolution;
        public int firstCachedLevel;
        public Hash128 casterHash;
        public uint requestCount;
        public ShadowMapCacheBoundsRequests boundsRequests;
        public int invalidationMarginTexels;
        public ShadowClipmapRefreshMode refreshMode;
        public int refreshPagesPerFrame;
        public uint[] levelRequestCounts;
    }

    internal enum ShadowClipmapRefreshMode
    {
        Immediate,
        PerLevel,
        PerPage,
    }

    internal struct ShadowClipmapOwner
    {
        public EntityId viewId;
        public Vector3 position;
        public Hash128 contentHash;
    }

    internal struct ShadowClipmapRegion
    {
        public int level;
        public RectInt virtualTexels;
    }

    [Flags]
    internal enum ShadowClipmapInvalidation
    {
        None = 0,
        FirstUse = 1 << 0,
        LightRotated = 1 << 1,
        CasterSettingsChanged = 1 << 2,
        ResolutionChanged = 1 << 3,
        GeometryChanged = 1 << 4,
        Requested = 1 << 6,
        StoreLost = 1 << 7,
        DepthRangeChanged = 1 << 5,
        OwnerContentChanged = 1 << 8,
        PoolResized = 1 << 9,
        BoundsRequested = 1 << 10,
    }

    internal enum ShadowClipmapCascadeAction
    {
        RenderLive,
        Compose,
    }

    internal enum ShadowClipmapLiveReason
    {
        None,
        NotRendered,
        LightRotating,
        NotCached,
        SettingsDiffer,
        ContentMismatch,
        TexelSizeDiffers,
        OutsideDepthRange,
        PagesMissing,
        LightChanged,
        StoreFormatDiffers,
        CascadeFitRemembered,
        LayerCullDistances,
        PoolExhausted,
    }
}
