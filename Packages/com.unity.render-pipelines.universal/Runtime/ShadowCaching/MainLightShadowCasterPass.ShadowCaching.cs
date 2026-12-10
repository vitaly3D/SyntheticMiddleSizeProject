#if URP_SHADOW_CACHING
using System.Collections.Generic;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal.Internal
{
    public partial class MainLightShadowCasterPass
    {
        internal static readonly ProfilingSampler s_RenderStoreSampler = new("Render Main Light Shadow Cache");
        internal static readonly ProfilingSampler s_CopyPagesSampler = new("Copy Main Light Shadow Cache Pages");
        internal static readonly ProfilingSampler s_ComposeSampler = new("Compose Main Light Shadow Cache");
        const string k_ScratchName = "_MainLightShadowCacheScratch";
        static readonly ShadowClipmapDepthRange k_UnitDepthRange = new() { near = 0.0f, far = 1.0f };

        readonly List<Vector4> m_ComposeRects = new();
        readonly List<Vector4> m_ComposeDepthRemaps = new();
        readonly List<Vector4> m_ComposeExtents = new();
        // One slice per region, written and uploaded when the store passes are recorded: each pass only binds its slice.
        ShadowCasterSliceArray m_StoreShadowCasterSlices;
        GraphicsBuffer m_StoreShadowCasterSliceBuffer;
        bool m_RendersCacheStoreWithoutShadows;

        class StorePassData
        {
            internal MainLightShadowMapCacheView view;
            internal RectInt virtualTexels;
            internal Vector4 shadowBias;
            internal float slopeScaleDepthBias;
            internal VisibleLight shadowLight;
            internal bool hasCasters;
            internal RendererListHandle rendererList;
            internal ShadowCasterSliceVariables shadowCasterSlice;
            internal GraphicsBuffer shadowCasterSliceBuffer;
            internal int shadowCasterSliceOffset;
            internal int shadowCasterSliceSize;
        }

        class PageCopyPassData
        {
            internal TextureHandle source;
            internal ShadowMapCachePageCopy pageCopy;
            internal Material material;
            internal Vector2Int viewportSize;
            internal readonly List<Vector4> rects = new();
            internal readonly List<Vector4> depthRemaps = new();
        }

        void RecordMainLightShadowMapCacheStore(RenderGraph renderGraph, MainLightShadowMapCacheView view, UniversalLightData lightData, UniversalShadowData shadowData, UniversalCameraData cameraData)
        {
            if (!view.rendersStore)
                return;
            view.MarkStoreRecorded();

            int shadowLightIndex = lightData.mainLightIndex;
            VisibleLight shadowLight = lightData.visibleLights[shadowLightIndex];
            float slopeScaleDepthBias = ShadowUtils.GetSlopeScaleDepthBias(ref shadowLight, shadowData, shadowLightIndex);
            bool useDepthClamp = ShadowUtils.ShouldUseShadowDepthClamp(true);
            ShadowClipmapState state = view.levels.state;
            ShadowClipmapPagePool pagePool = state.pagePool;
            int cascadeResolution = shadowData.mainLightShadowResolution;
            int pageResolution = MainLightShadowMapCache.k_PageResolution;
            TextureHandle pool = view.ImportPool(renderGraph);
            var poolSize = new Vector2Int(pagePool.slotsPerSide * pageResolution, pagePool.slotsPerSide * pageResolution);

            Vector3 cameraPosition = cameraData.worldSpaceCameraPos;
            Vector4 orthoParams = cameraData.GetOrthoParams();
            if (m_UseShadowCasterSliceBuffer)
                ShadowUtils.ReserveShadowCasterSlices(ref m_StoreShadowCasterSlices, ref m_StoreShadowCasterSliceBuffer, view.regions.Count, "Main Light Shadow Cache Caster Slices");

            for (int i = 0; i < view.regions.Count; ++i)
            {
                ShadowClipmapRegion region = view.regions[i];
                if (!view.HasStoreCull(region.level))
                    continue;

                ShadowClipmapLevel level = state.GetLevel(region.level);
                CullingResults cullingResults = view.GetStoreCullingResults(region.level);
                int storeLightIndex = view.GetStoreLightIndex(region.level);
                TextureHandle scratch = renderGraph.CreateTexture(new TextureDesc(region.virtualTexels.width, region.virtualTexels.height)
                {
                    format = m_ShadowmapDepthStencilFormat,
                    filterMode = FilterMode.Point,
                    name = k_ScratchName,
                });

                using (var builder = renderGraph.AddRasterRenderPass<StorePassData>(s_RenderStoreSampler.name, out var passData, s_RenderStoreSampler))
                {
                    passData.view = view;
                    passData.virtualTexels = region.virtualTexels;
                    float texelSize = level.geometry.texelSize;
                    ShadowClipmapDepthRange depthRange = ShadowClipmapManager.GetRegionDepthRange(state, region, view.storeCasterDepthRange, view.storeCastersKnown, out _);
                    passData.shadowLight = shadowLight;
                    passData.slopeScaleDepthBias = slopeScaleDepthBias;
                    Matrix4x4 windowProjection = ShadowClipmapMath.GetRegionProjection(new RectInt(0, 0, cascadeResolution, cascadeResolution), texelSize, k_UnitDepthRange);
                    passData.shadowBias = ShadowUtils.GetShadowBias(ref shadowLight, shadowLightIndex, shadowData, windowProjection, cascadeResolution);
                    passData.hasCasters = depthRange.isValid;
                    if (passData.hasCasters)
                    {
                        var settings = new ShadowDrawingSettings(cullingResults, storeLightIndex)
                        {
                            useRenderingLayerMaskTest = UniversalRenderPipeline.asset.useRenderingLayers,
                            sortShadowcastersByRenderQueue = GraphicsFormatUtility.IsStencilFormat(m_ShadowmapDepthStencilFormat),
                            objectsFilter = view.drawsDynamicCastersLive ? ShadowObjectsFilter.StaticOnly : ShadowObjectsFilter.AllObjects,
                            splitIndex = i,
                        };
                        passData.rendererList = renderGraph.CreateShadowRendererList(ref settings);
                        builder.UseRendererList(passData.rendererList);

                        Matrix4x4 regionProjection = ShadowClipmapMath.GetRegionProjection(region.virtualTexels, texelSize, depthRange);
                        ref ShadowCasterSliceVariables shadowCasterSlice = ref m_UseShadowCasterSliceBuffer ? ref m_StoreShadowCasterSlices.GetRef(i) : ref passData.shadowCasterSlice;
                        ShadowUtils.GetShadowCasterSliceVariables(cameraPosition, orthoParams, state.lightView, in regionProjection, shadowLight.localToWorldMatrix, passData.shadowBias, useDepthClamp, out shadowCasterSlice);
                        if (m_UseShadowCasterSliceBuffer)
                        {
                            passData.shadowCasterSliceBuffer = m_StoreShadowCasterSliceBuffer;
                            passData.shadowCasterSliceOffset = m_StoreShadowCasterSlices.GetOffset(i);
                            passData.shadowCasterSliceSize = m_StoreShadowCasterSlices.stride;
                        }
                        else
                        {
                            passData.shadowCasterSliceBuffer = null;
                        }
                    }

                    builder.SetRenderAttachmentDepth(scratch, AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (StorePassData data, RasterGraphContext context) => RenderStoreRegion(context.cmd, data));
                }

                using (var builder = renderGraph.AddRasterRenderPass<PageCopyPassData>(s_CopyPagesSampler.name, out var passData, s_CopyPagesSampler))
                {
                    passData.source = scratch;
                    passData.pageCopy = view.cache.pageCopy;
                    passData.material = view.cache.pageCopyMaterial;
                    passData.viewportSize = poolSize;
                    GetRegionPageCopies(state, region, passData.rects, passData.depthRemaps);

                    builder.UseTexture(scratch, AccessFlags.Read);
                    builder.SetRenderAttachmentDepth(pool, AccessFlags.ReadWrite);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (PageCopyPassData data, RasterGraphContext context) =>
                        data.pageCopy.Draw(context.cmd, data.material, ((RTHandle)data.source).rt, data.viewportSize, MainLightShadowMapCache.k_PageResolution, data.rects, data.depthRemaps));
                }
            }
            if (m_UseShadowCasterSliceBuffer)
                m_StoreShadowCasterSlices.Upload(m_StoreShadowCasterSliceBuffer);
        }

        static void RenderStoreRegion(RasterCommandBuffer cmd, StorePassData data)
        {
            cmd.SetViewport(new Rect(0, 0, data.virtualTexels.width, data.virtualTexels.height));
            cmd.ClearRenderTarget(RTClearFlags.DepthStencil, Color.black, 1.0f, 0);
            if (data.hasCasters)
            {
                ShadowUtils.SetupShadowCasterConstantBuffer(cmd, ref data.shadowLight, data.shadowBias);
                cmd.SetKeyword(ShaderGlobalKeywords.CastingPunctualLightShadow, false);
                cmd.SetGlobalDepthBias(1.0f, data.slopeScaleDepthBias);
                cmd.SetGlobalFloat(ShaderPropertyId.zClip, ShadowUtils.ShouldUseShadowDepthClamp(isDirectional: true) ? 0.0f : 1.0f);
                if (data.shadowCasterSliceBuffer != null)
                    cmd.SetGlobalConstantBuffer(data.shadowCasterSliceBuffer, ShaderPropertyId.shadowCasterSlice, data.shadowCasterSliceOffset, data.shadowCasterSliceSize);
                else
                    ShadowUtils.SetShadowCasterSliceGlobals(cmd, in data.shadowCasterSlice);
                cmd.DrawRendererList(data.rendererList);
                if (data.shadowCasterSliceBuffer != null)
                    cmd.SetGlobalConstantBuffer((GraphicsBuffer)null, ShaderPropertyId.shadowCasterSlice, 0, 0);
                cmd.SetGlobalFloat(ShaderPropertyId.zClip, 1.0f);
                cmd.SetGlobalDepthBias(0.0f, 0.0f);
            }
            data.view.RecordDrawnRegion();
        }

        void ComposeCachedCascade(RasterCommandBuffer cmd, PassData data, int cascadeIndex)
        {
            MainLightShadowMapCacheView view = data.cacheView;
            ShadowClipmapState state = view.levels.state;
            ref readonly ShadowSliceData slice = ref m_CascadeSlices[cascadeIndex];
            int copies = GetComposePages(state, cascadeIndex, view.GetWindow(cascadeIndex), view.GetWindowDepthRange(cascadeIndex), m_ComposeRects, m_ComposeDepthRemaps, m_ComposeExtents);
            cmd.SetGlobalDepthBias(0.0f, 0.0f);
            cmd.SetViewport(new Rect(slice.offsetX, slice.offsetY, slice.resolution, slice.resolution));
            using (new ProfilingScope(cmd, s_ComposeSampler))
                view.cache.pageCopy.Draw(cmd, view.cache.pageCopyMaterial, ((RTHandle)data.poolTexture).rt, new Vector2Int(slice.resolution, slice.resolution), MainLightShadowMapCache.k_PageResolution, m_ComposeRects, m_ComposeDepthRemaps, m_ComposeExtents);
            for (int i = 0; i < copies; ++i)
                view.RecordComposedPage();
        }

        internal static int GetRegionPageCopies(ShadowClipmapState state, in ShadowClipmapRegion region, List<Vector4> rects, List<Vector4> depthRemaps)
        {
            rects.Clear();
            depthRemaps.Clear();
            ShadowClipmapLevel level = state.GetLevel(region.level);
            int pageResolution = level.geometry.pageResolution;
            RectInt pages = ShadowClipmapMath.GetPageRange(region.virtualTexels, pageResolution);
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    int slot = level.GetPoolSlot(new Vector2Int(x, y));
                    if (slot < 0)
                        continue;
                    Vector2Int destination = state.pagePool.GetSlotTexel(slot, pageResolution);
                    rects.Add(new Vector4((x - pages.xMin) * pageResolution, (y - pages.yMin) * pageResolution, destination.x, destination.y));
                    depthRemaps.Add(ShadowMapCachePageCopy.k_IdentityDepthRemap);
                }
            }
            return rects.Count;
        }

        internal static int GetComposePages(ShadowClipmapState state, int level, RectInt window, in ShadowClipmapDepthRange windowDepthRange, List<Vector4> rects, List<Vector4> depthRemaps, List<Vector4> extents)
        {
            rects.Clear();
            depthRemaps.Clear();
            extents.Clear();
            ShadowClipmapLevel clipmapLevel = state.GetLevel(level);
            int pageResolution = clipmapLevel.geometry.pageResolution;
            var pageExtent = new Vector4(pageResolution, pageResolution, pageResolution, pageResolution);
            RectInt pages = ShadowClipmapMath.GetPageRange(window, pageResolution);
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    int slot = clipmapLevel.GetPoolSlot(page);
                    if (slot < 0)
                        continue;
                    if (ShadowClipmapManager.TryGetFallback(state, level, page, out int fallbackLevel, out RectInt fallbackPages))
                    {
                        AddFallbackCopies(state, level, page, window, windowDepthRange, fallbackLevel, fallbackPages, rects, depthRemaps, extents);
                        continue;
                    }
                    Vector2Int source = state.pagePool.GetSlotTexel(slot, pageResolution);
                    rects.Add(new Vector4(source.x, source.y, x * pageResolution - window.x, y * pageResolution - window.y));
                    Vector2 depthRemap = ShadowClipmapMath.GetDepthRemap(state.pagePool.GetDepthRange(slot), windowDepthRange);
                    depthRemaps.Add(new Vector4(depthRemap.x, depthRemap.y, 0.0f, 0.0f));
                    extents.Add(pageExtent);
                }
            }
            return rects.Count;
        }

        static void AddFallbackCopies(ShadowClipmapState state, int level, Vector2Int page, RectInt window, in ShadowClipmapDepthRange windowDepthRange, int fallbackLevel, RectInt fallbackPages, List<Vector4> rects, List<Vector4> depthRemaps, List<Vector4> extents)
        {
            ShadowClipmapLevelGeometry geometry = state.GetLevel(level).geometry;
            ShadowClipmapLevel coarse = state.GetLevel(fallbackLevel);
            ShadowClipmapLevelGeometry coarseGeometry = coarse.geometry;
            int coarsePageResolution = coarseGeometry.pageResolution;
            float pageWorldSize = geometry.pageWorldSize;
            float coarsePageWorldSize = coarseGeometry.pageWorldSize;
            var pageMin = new Vector2(page.x * pageWorldSize, page.y * pageWorldSize);
            var pageMax = new Vector2((page.x + 1) * pageWorldSize, (page.y + 1) * pageWorldSize);
            for (int y = fallbackPages.yMin; y < fallbackPages.yMax; ++y)
            {
                for (int x = fallbackPages.xMin; x < fallbackPages.xMax; ++x)
                {
                    var coarseMin = new Vector2(x * coarsePageWorldSize, y * coarsePageWorldSize);
                    var coarseMax = new Vector2((x + 1) * coarsePageWorldSize, (y + 1) * coarsePageWorldSize);
                    Vector2 min = Vector2.Max(pageMin, coarseMin);
                    Vector2 max = Vector2.Min(pageMax, coarseMax);
                    if (max.x <= min.x || max.y <= min.y)
                        continue;
                    int slot = coarse.GetPoolSlot(new Vector2Int(x, y));
                    Vector2Int source = state.pagePool.GetSlotTexel(slot, coarsePageResolution);
                    Vector2 sourceOffset = (min - coarseMin) / coarseGeometry.texelSize;
                    Vector2 destination = min / geometry.texelSize - window.position;
                    Vector2 destinationSize = (max - min) / geometry.texelSize;
                    Vector2 sourceSize = (max - min) / coarseGeometry.texelSize;
                    rects.Add(new Vector4(source.x + sourceOffset.x, source.y + sourceOffset.y, destination.x, destination.y));
                    Vector2 depthRemap = ShadowClipmapMath.GetDepthRemap(state.pagePool.GetDepthRange(slot), windowDepthRange);
                    depthRemaps.Add(new Vector4(depthRemap.x, depthRemap.y, 0.0f, 0.0f));
                    extents.Add(new Vector4(destinationSize.x, destinationSize.y, sourceSize.x, sourceSize.y));
                }
            }
        }
    }
}
#endif
