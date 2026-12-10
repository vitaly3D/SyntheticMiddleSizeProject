namespace UnityEngine.Rendering
{
    internal static class ShadowMapCacheResolver
    {
        public static bool IsOwner(in ShadowMapCacheView view)
        {
            return view.cameraType == CameraType.Game || view.cameraType == CameraType.SceneView;
        }

        public static ShadowMapCacheSliceAction Resolve(in ShadowMapCacheView view, ShadowMapCacheEntry entry)
        {
            if (entry == null || !entry.hasSlot || !view.atlasCompatible || view.usesLayerCullDistances)
                return ShadowMapCacheSliceAction.RenderLive;

            if (IsOwner(view) && MustRenderToCache(view, entry))
                return ShadowMapCacheSliceAction.RenderToCache;

            return entry.contentValid && ContentMatchesView(view, entry) ? ShadowMapCacheSliceAction.Reuse : ShadowMapCacheSliceAction.RenderLive;
        }

        public static bool MustRenderToCache(in ShadowMapCacheView ownerView, ShadowMapCacheEntry entry)
        {
            if (entry.lightVolumeChangedInLastUpdate)
                return false;
            if (!entry.contentValid || entry.refreshRequested || entry.staleSliceMask != 0)
                return true;
            bool replacesTextureContent = entry.contentRenderedToTexture && !ownerView.rendersToTexture;
            return (entry.contentViewId == ownerView.viewId || replacesTextureContent) && !ContentMatchesView(ownerView, entry);
        }

        public static int GetSliceMaskToRender(in ShadowMapCacheView view, ShadowMapCacheEntry entry)
        {
            bool keepsCleanSlices = entry.contentValid
                && !entry.refreshRequested
                && entry.staleSliceMask != 0
                && entry.contentViewId == view.viewId
                && ContentMatchesView(view, entry);
            return keepsCleanSlices ? entry.staleSliceMask : (1 << entry.sliceCount) - 1;
        }

        public static bool ContentMatchesView(in ShadowMapCacheView view, ShadowMapCacheEntry entry)
        {
            return (view.cullingMask & entry.lightCullingMask) == entry.contentCullingMask;
        }

        public static ShadowMapCacheSliceAction Resolve(in ShadowMapCacheView view, ShadowMapCache state, EntityId lightId)
        {
            state.TryGetEntry(lightId, out ShadowMapCacheEntry entry);
            return Resolve(view, entry);
        }

        public static ShadowMapCacheLiveReason GetLiveReason(in ShadowMapCacheView view, ShadowMapCacheEntry entry)
        {
            if (entry == null)
                return ShadowMapCacheLiveReason.NotCached;
            if (!entry.hasSlot)
                return ShadowMapCacheLiveReason.NoSlot;
            if (!view.atlasCompatible)
                return ShadowMapCacheLiveReason.AtlasIncompatible;
            if (view.usesLayerCullDistances)
                return ShadowMapCacheLiveReason.LayerCullDistances;
            if (IsOwner(view) && MustRenderToCache(view, entry))
                return ShadowMapCacheLiveReason.None;
            if (!entry.contentValid)
                return entry.lightVolumeChangedInLastUpdate ? ShadowMapCacheLiveReason.LightChanged : ShadowMapCacheLiveReason.NotRenderedYet;
            return ContentMatchesView(view, entry) ? ShadowMapCacheLiveReason.None : ShadowMapCacheLiveReason.ContentMismatch;
        }

        public static ShadowMapCacheLiveReason GetLiveReason(in ShadowMapCacheView view, ShadowMapCache state, EntityId lightId)
        {
            state.TryGetEntry(lightId, out ShadowMapCacheEntry entry);
            return GetLiveReason(view, entry);
        }

        public static Matrix4x4 GetTileTransform(RectInt tile, int atlasWidth, int atlasHeight)
        {
            float oneOverWidth = 1.0f / atlasWidth;
            float oneOverHeight = 1.0f / atlasHeight;
            Matrix4x4 tileTransform = Matrix4x4.identity;
            tileTransform.m00 = tile.width * oneOverWidth;
            tileTransform.m11 = tile.height * oneOverHeight;
            tileTransform.m03 = tile.x * oneOverWidth;
            tileTransform.m13 = tile.y * oneOverHeight;
            return tileTransform;
        }
    }
}
