#if URP_SHADOW_CACHING
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Profiling;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.SceneManagement;

namespace UnityEngine.Rendering.Universal
{
    internal enum MainLightShadowMapCacheState
    {
        Active,
        NoCachedLight,
        MainLightShadowsOff,
        QuadViewReuse,
        MainLightNotCacheable,
        UnsupportedCascades,
        CascadeFitFailed,
        PageCopyUnavailable,
    }

    internal enum MainLightShadowMapCacheFit
    {
        Native,
        Remembered,
    }

    internal enum MainLightShadowMapCacheStoreCull
    {
        NotNeeded,
        Culled,
        NoCullingParameters,
        LightNotVisible,
    }

    internal struct MainLightShadowMapCacheStats
    {
        public MainLightShadowMapCacheStoreCull storeCull;
        public int liveCascades;
        public int composedCascades;
        public int culledCascades;
        public int storeCulls;
        public int renderedRegions;
        public long renderedRegionTexels;
        public int drawnRegions;
        public int composedPages;
        public int residentPages;
        public int budgetPages;
        public int evictions;
        public bool poolClamped;
        public int boundsInvalidatedPages;
    }

    internal struct MainLightShadowMapCacheDebugCascade
    {
        public ShadowClipmapCascadeAction action;
        public ShadowClipmapLiveReason liveReason;
        public bool renderedThisFrame;
        public int renderedFrame;
        public double renderedTime;
        public float texelSize;
        public int validPages;
        public int pages;
        public int residentWindowPages;
        public int windowPages;
    }

    internal sealed class MainLightShadowMapCacheView
    {
        public const int k_MaxCascades = ShadowClipmapState.k_MaxLevels;

        readonly ShadowClipmapCascadeAction[] m_Actions = new ShadowClipmapCascadeAction[k_MaxCascades];
        readonly ShadowClipmapLiveReason[] m_LiveReasons = new ShadowClipmapLiveReason[k_MaxCascades];
        readonly RectInt[] m_Windows = new RectInt[k_MaxCascades];
        readonly ShadowClipmapDepthRange[] m_WindowDepthRanges = new ShadowClipmapDepthRange[k_MaxCascades];
        readonly ShadowSliceData[] m_ComposedSlices = new ShadowSliceData[k_MaxCascades];
        TextureHandle m_PoolHandle;
        readonly CullingResults[] m_StoreCullingResults = new CullingResults[k_MaxCascades];
        readonly int[] m_StoreLightIndex = new int[k_MaxCascades];
        internal readonly List<ShadowClipmapRegion> regions = new(ShadowClipmapManager.k_MaxRegionsPerUpdate);
        MainLightShadowMapCacheStats m_Stats;

        public MainLightShadowMapCache cache { get; private set; }
        public MainLightShadowMapCacheLevels levels { get; private set; }
        public bool isActive => state == MainLightShadowMapCacheState.Active;
        public MainLightShadowMapCacheState state { get; private set; }
        public bool isOwner { get; private set; }
        public int frameIndex { get; private set; }
        public int cascadeCount { get; private set; }
        public int visibleLightIndex { get; private set; } = -1;
        public MainLightShadowMapCacheFit fit { get; private set; }
        public bool drawsDynamicCastersLive { get; private set; }
        public bool storeRecorded { get; private set; }
        public MainLightShadowMapCacheStats stats => m_Stats;
        public bool rendersStore => regions.Count > 0;
        public ShadowClipmapDepthRange storeCasterDepthRange { get; private set; }
        public bool storeCastersKnown { get; private set; }

        public bool HasStoreCull(int level) => m_StoreLightIndex[level] >= 0;
        public CullingResults GetStoreCullingResults(int level) => m_StoreCullingResults[level];
        public int GetStoreLightIndex(int level) => m_StoreLightIndex[level];

        public bool HasRegions(int level)
        {
            foreach (ShadowClipmapRegion region in regions)
            {
                if (region.level == level)
                    return true;
            }
            return false;
        }

        internal void MarkStoreRecorded() => storeRecorded = true;

        public bool IsComposed(int cascadeIndex)
        {
            return isActive && cascadeIndex >= 0 && cascadeIndex < cascadeCount && m_Actions[cascadeIndex] == ShadowClipmapCascadeAction.Compose;
        }

        public RectInt GetWindow(int cascadeIndex) => m_Windows[cascadeIndex];

        public ShadowClipmapDepthRange GetWindowDepthRange(int cascadeIndex) => m_WindowDepthRanges[cascadeIndex];

        public ShadowClipmapCascadeAction GetAction(int cascadeIndex) => m_Actions[cascadeIndex];

        public ShadowClipmapLiveReason GetLiveReason(int cascadeIndex) => m_LiveReasons[cascadeIndex];

        public ref readonly ShadowSliceData GetComposedSlice(int cascadeIndex) => ref m_ComposedSlices[cascadeIndex];

        internal void Begin(MainLightShadowMapCache owner, MainLightShadowMapCacheLevels cameraLevels, int frame)
        {
            cache = owner;
            levels = cameraLevels;
            frameIndex = frame;
            state = MainLightShadowMapCacheState.NoCachedLight;
            isOwner = false;
            cascadeCount = 0;
            visibleLightIndex = -1;
            fit = MainLightShadowMapCacheFit.Native;
            drawsDynamicCastersLive = false;
            storeRecorded = false;
            storeCasterDepthRange = default;
            storeCastersKnown = false;
            regions.Clear();
            for (int i = 0; i < k_MaxCascades; ++i)
            {
                m_StoreCullingResults[i] = default;
                m_StoreLightIndex[i] = -1;
            }
            m_Stats = default;
            Array.Clear(m_Actions, 0, m_Actions.Length);
            Array.Clear(m_LiveReasons, 0, m_LiveReasons.Length);
            m_PoolHandle = TextureHandle.nullHandle;
        }

        internal TextureHandle ImportPool(RenderGraph renderGraph)
        {
            if (!m_PoolHandle.IsValid())
                m_PoolHandle = levels.pool.Import(renderGraph);
            return m_PoolHandle;
        }

        internal void Activate(int lightIndex, int cascades, bool owner, MainLightShadowMapCacheFit cascadeFit, bool dynamicCastersLive)
        {
            visibleLightIndex = lightIndex;
            fit = cascadeFit;
            drawsDynamicCastersLive = dynamicCastersLive;
            state = MainLightShadowMapCacheState.Active;
            isOwner = owner;
            cascadeCount = cascades;
        }

        internal void RecordStoreCullFailure(MainLightShadowMapCacheStoreCull reason) => m_Stats.storeCull = reason;

        internal void SetStoreCulling(CullingResults cullingResults, int lightIndex, in ShadowClipmapDepthRange casterDepthRange, bool castersKnown)
        {
            storeCasterDepthRange = casterDepthRange;
            storeCastersKnown = castersKnown;
            m_Stats.storeCull = MainLightShadowMapCacheStoreCull.Culled;
            ++m_Stats.storeCulls;
            foreach (ShadowClipmapRegion region in regions)
            {
                m_StoreCullingResults[region.level] = cullingResults;
                m_StoreLightIndex[region.level] = lightIndex;
                ++m_Stats.renderedRegions;
                m_Stats.renderedRegionTexels += (long)region.virtualTexels.width * region.virtualTexels.height;
            }
        }

        internal void SetCascade(int cascadeIndex, ShadowClipmapLiveReason liveReason, RectInt window, in ShadowClipmapDepthRange windowDepthRange, in ShadowSliceData composedSlice)
        {
            m_WindowDepthRanges[cascadeIndex] = windowDepthRange;
            ShadowClipmapCascadeAction action = liveReason == ShadowClipmapLiveReason.None ? ShadowClipmapCascadeAction.Compose : ShadowClipmapCascadeAction.RenderLive;
            m_Actions[cascadeIndex] = action;
            m_LiveReasons[cascadeIndex] = liveReason;
            m_Windows[cascadeIndex] = window;
            m_ComposedSlices[cascadeIndex] = composedSlice;
            if (action == ShadowClipmapCascadeAction.Compose)
                ++m_Stats.composedCascades;
            else
                ++m_Stats.liveCascades;
        }

        internal MainLightShadowMapCacheView Inactive(MainLightShadowMapCacheState reason)
        {
            state = reason;
            return this;
        }

        internal void RecordCulledCascades(int count) => m_Stats.culledCascades += count;

        internal void RecordDrawnRegion() => ++m_Stats.drawnRegions;

        internal void RecordComposedPage() => ++m_Stats.composedPages;

        internal void RecordPool(ShadowClipmapPagePool pool, int evictions, int boundsInvalidatedPages)
        {
            m_Stats.residentPages = pool.residentCount;
            m_Stats.budgetPages = pool.capacity;
            m_Stats.poolClamped = pool.clamped;
            m_Stats.evictions = evictions;
            m_Stats.boundsInvalidatedPages = boundsInvalidatedPages;
        }

    }

    internal sealed class MainLightShadowMapCacheLevels : IDisposable
    {
        public ShadowClipmapState state { get; } = new();
        public ShadowMapCacheAtlas pool { get; } = new();
        public bool lightUpdatePending { get; set; }
        public Vector4[] rememberedFit { get; } = new Vector4[ShadowClipmapState.k_MaxLevels];
        public float[] rememberedTexelSizes { get; } = new float[ShadowClipmapState.k_MaxLevels];
        public Hash128 rememberedFitKey { get; set; }
        public bool hasRememberedFit { get; set; }
        public int[] renderedFrameByLevel { get; } = new int[ShadowClipmapState.k_MaxLevels];
        public double[] renderedTimeByLevel { get; } = new double[ShadowClipmapState.k_MaxLevels];

        public long GetStoreMemory()
        {
            return pool.isAllocated ? Profiler.GetRuntimeMemorySizeLong(pool.handle.rt) : 0;
        }

        public void Release()
        {
            pool.Release();
            state.Clear();
        }

        public void Dispose()
        {
            pool.Dispose();
        }
    }

    internal sealed class MainLightShadowMapCache : IDisposable
    {
        internal const int k_PageResolution = 128;
        internal const int k_BorderTexels = 8;
        internal const int k_CullingMarginTexels = 8;
        internal const int k_DefaultPoolBudgetWindows = 2;
        internal const float k_StoreColumnHalfDepth = 10000.0f;
        const string k_PoolName = "_MainLightShadowCachePagePool";

        readonly MainLightShadowMapCacheLevels m_GameLevels = new();
        readonly MainLightShadowMapCacheLevels m_SceneViewLevels = new();
        MainLightShadowMapCacheLevels m_Levels;
        MainLightShadowMapCacheLevels m_OwnerViewLevels;
        int m_LastGameOwnerViewFrame = int.MinValue;
        bool m_ViewDescribesOwner;
        readonly MainLightShadowMapCacheView m_View = new();
        readonly ShadowMapCacheLightTracker m_LightTracker;
        Light m_Light;
        UniversalAdditionalLightData m_LightData;
        bool m_HasCacheableLight;
        int m_FrameIndex;
        readonly Camera[] m_CullingCameras = new Camera[ShadowClipmapState.k_MaxLevels];
        readonly List<MainLightShadowMapCacheDebugCascade> m_OwnerViewCascades = new(ShadowClipmapState.k_MaxLevels);
        double m_FrameTime;
        int m_FrameDepth;
        Material m_PageCopyMaterial;
        readonly ShadowMapCachePageCopy m_PageCopy = new();

        public MainLightShadowMapCache(ShadowMapCacheLightTracker lightTracker)
        {
            m_LightTracker = lightTracker;
            m_Levels = m_GameLevels;
            m_OwnerViewLevels = m_GameLevels;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single)
                return;
            m_GameLevels.state.Clear();
            m_SceneViewLevels.state.Clear();
        }

        internal int firstCachedCascade { get; set; }
        internal int poolBudgetWindows { get; set; } = k_DefaultPoolBudgetWindows;

        internal ShadowMapCachePageCopy pageCopy => m_PageCopy;

        internal Material pageCopyMaterial
        {
            get
            {
                if (m_PageCopyMaterial == null && SystemInfo.supportsInstancing && GraphicsSettings.TryGetRenderPipelineSettings<ShadowMapCacheRuntimeResources>(out var resources)
                    && resources.pageCopyPS != null && resources.pageCopyPS.isSupported)
                    m_PageCopyMaterial = CoreUtils.CreateEngineMaterial(resources.pageCopyPS);
                return m_PageCopyMaterial;
            }
        }

        internal static int GetPoolBudgetPages(int budgetWindows, int cachedLevels, int cascadeResolution)
        {
            int windowPagesPerSide = cascadeResolution / k_PageResolution + 1;
            return budgetWindows > 0 ? budgetWindows * cachedLevels * windowPagesPerSide * windowPagesPerSide : 0;
        }

        internal ShadowClipmapState state => m_OwnerViewLevels.state;
        internal MainLightShadowMapCacheLevels gameLevels => m_GameLevels;
        internal MainLightShadowMapCacheLevels sceneViewLevels => m_SceneViewLevels;
        internal MainLightShadowMapCacheStats ownerViewStats { get; private set; }
        internal MainLightShadowMapCacheView lastView => m_View;
        internal Light cachedLight => m_Light;
        internal bool hasCacheableLight => m_HasCacheableLight;
        internal IReadOnlyList<MainLightShadowMapCacheDebugCascade> ownerViewCascades => m_OwnerViewCascades;
        internal MainLightShadowMapCacheState ownerViewState { get; private set; } = MainLightShadowMapCacheState.NoCachedLight;
        internal EntityId ownerViewLightId { get; private set; }
        internal int ownerViewFrameIndex { get; private set; }
        internal double ownerViewTime { get; private set; }
        internal Func<double> clock { get; set; } = () => Time.realtimeSinceStartupAsDouble;

        internal ShadowMapCacheAtlas pool => m_OwnerViewLevels.pool;

        internal bool isFrameOpen => m_FrameDepth > 0;
        internal bool isDisposed { get; private set; }

        internal int cullingCameraCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < m_CullingCameras.Length; ++i)
                {
                    if (m_CullingCameras[i] != null)
                        ++count;
                }
                return count;
            }
        }

        public void BeginFrame(int frameIndex, UniversalRenderPipelineAsset asset)
        {
            if (m_FrameDepth == 0)
                Plan(frameIndex, asset);
            ++m_FrameDepth;
        }

        public void EndFrame()
        {
            if (m_FrameDepth > 0)
                --m_FrameDepth;
        }

        public void Plan(int frameIndex, UniversalRenderPipelineAsset asset)
        {
            m_FrameIndex = frameIndex;
            m_FrameTime = clock();
            m_GameLevels.lightUpdatePending = true;
            m_SceneViewLevels.lightUpdatePending = true;
            m_Light = null;
            m_LightData = null;
            m_HasCacheableLight = false;
            if (asset == null || !asset.supportsMainLightShadows)
            {
                ReleaseStore();
                return;
            }

            m_LightTracker.Update(asset);
            m_HasCacheableLight = m_LightTracker.HasMainLightCacheableLight();
            if (!m_HasCacheableLight)
            {
                ReleaseStore();
                return;
            }

            ReleaseDestroyedOwner(m_GameLevels, false);
            ReleaseDestroyedOwner(m_SceneViewLevels, true);
            ReleaseIfStoredLightStoppedCaching(m_GameLevels);
            ReleaseIfStoredLightStoppedCaching(m_SceneViewLevels);
        }

        void ReleaseIfStoredLightStoppedCaching(MainLightShadowMapCacheLevels levels)
        {
            if (levels.state.hasLight && !m_LightTracker.IsMainLightCacheable(levels.state.lightId))
                levels.Release();
        }

        static void ReleaseDestroyedOwner(MainLightShadowMapCacheLevels levels, bool releasesStore)
        {
            ShadowClipmapState state = levels.state;
            if (!state.hasOwner || Resources.EntityIdToObject(state.ownerViewId) as Camera != null)
                return;
            ShadowClipmapManager.ReleaseOwnership(state, state.ownerViewId);
            if (releasesStore)
                levels.Release();
        }

        internal static bool IsCacheable(UniversalAdditionalLightData lightData)
        {
            if (lightData == null || !lightData.usesCachedShadows)
                return false;
            Light light = lightData.light;
            return ShadowMapCacheInputs.CastsRealtimeShadows(light) && IsCacheable(light.type, light.useShadowMatrixOverride, lightData);
        }

        internal static bool IsCacheable(LightType type, bool useShadowMatrixOverride, UniversalAdditionalLightData lightData)
        {
            return type == LightType.Directional
                && !useShadowMatrixOverride
                && !ShadowMapCacheLayerCulling.UsesLayerShadowCullDistances(lightData.light);
        }

        void ReleaseStore()
        {
            m_GameLevels.Release();
            m_SceneViewLevels.Release();
        }

        public MainLightShadowMapCacheView ResolveCamera(UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, ref CullingResults cullResults, ref ScriptableRenderContext context)
        {
            if (m_ViewDescribesOwner)
                ownerViewStats = m_View.stats;
            MainLightShadowMapCacheView view = ResolveCameraView(cameraData, lightData, shadowData, ref cullResults, ref context);
            bool ownerCapable = view.isOwner || (!view.isActive && cameraData.camera != null && ShadowMapCacheResolver.IsOwner(ShadowMapCacheInputs.BuildView(cameraData, true)));
            m_ViewDescribesOwner = ownerCapable && DescribesOwnerView(cameraData.cameraType);
            if (m_ViewDescribesOwner)
                RecordOwnerView(view, lightData);
            return view;
        }

        bool DescribesOwnerView(CameraType cameraType)
        {
            if (cameraType != CameraType.SceneView)
            {
                m_LastGameOwnerViewFrame = m_FrameIndex;
                return true;
            }
            return m_FrameIndex > m_LastGameOwnerViewFrame + 1;
        }

        void RecordOwnerView(MainLightShadowMapCacheView view, UniversalLightData lightData)
        {
            ownerViewState = view.state;
            m_OwnerViewLevels = m_Levels;
            ownerViewFrameIndex = m_FrameIndex;
            ownerViewTime = m_FrameTime;
            int mainLightIndex = lightData.mainLightIndex;
            Light mainLight = mainLightIndex >= 0 ? lightData.visibleLights[mainLightIndex].light : null;
            ownerViewLightId = mainLight != null ? mainLight.GetEntityId() : default;
            m_OwnerViewCascades.Clear();
            for (int i = 0; i < view.cascadeCount; ++i)
            {
                ShadowClipmapLevel level = m_Levels.state.GetLevel(i);
                m_OwnerViewCascades.Add(new MainLightShadowMapCacheDebugCascade
                {
                    action = view.GetAction(i),
                    liveReason = view.GetLiveReason(i),
                    renderedThisFrame = view.HasRegions(i),
                    renderedFrame = m_Levels.renderedFrameByLevel[i],
                    renderedTime = m_Levels.renderedTimeByLevel[i],
                    texelSize = level.geometry.texelSize,
                    validPages = level.validPageCount,
                    pages = level.geometry.pagesPerSide * level.geometry.pagesPerSide,
                    residentWindowPages = CountValidPages(level, level.ClipToRing(level.windowPages)),
                    windowPages = level.ClipToRing(level.windowPages).width * level.ClipToRing(level.windowPages).height,
                });
            }
        }

        static int CountValidPages(ShadowClipmapLevel level, RectInt pages)
        {
            int count = 0;
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    if (level.IsPageValid(new Vector2Int(x, y)))
                        ++count;
                }
            }
            return count;
        }

        MainLightShadowMapCacheView ResolveCameraView(UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, ref CullingResults cullResults, ref ScriptableRenderContext context)
        {
            AbandonUnrecordedStoreRender();
            m_Levels = cameraData.cameraType == CameraType.SceneView ? m_SceneViewLevels : m_GameLevels;
            m_View.Begin(this, m_Levels, m_FrameIndex);
            if (!m_HasCacheableLight)
                return m_View.Inactive(MainLightShadowMapCacheState.NoCachedLight);
            if (!shadowData.supportsMainLightShadows)
                return m_View.Inactive(MainLightShadowMapCacheState.MainLightShadowsOff);
            if (shadowData.useCachedShadowMap)
                return m_View.Inactive(MainLightShadowMapCacheState.QuadViewReuse);

            int mainLightIndex = lightData.mainLightIndex;
            Light mainLight = mainLightIndex >= 0 ? lightData.visibleLights[mainLightIndex].light : null;
            if (mainLight == null || !mainLight.TryGetComponent(out UniversalAdditionalLightData mainLightData) || !IsCacheable(mainLightData))
                return m_View.Inactive(MainLightShadowMapCacheState.MainLightNotCacheable);
            m_Light = mainLight;
            m_LightData = mainLightData;

            int cascadeCount = shadowData.mainLightShadowCascadesCount;
            int cascadeResolution = shadowData.mainLightShadowResolution;
            if (cascadeCount < 1 || cascadeCount > MainLightShadowMapCacheView.k_MaxCascades || cascadeResolution <= 2 * k_BorderTexels)
                return m_View.Inactive(MainLightShadowMapCacheState.UnsupportedCascades);
            if (pageCopyMaterial == null)
                return m_View.Inactive(MainLightShadowMapCacheState.PageCopyUnavailable);

            Camera camera = cameraData.camera;
            Vector3 cameraPosition = cameraData.worldSpaceCameraPos;
            ShadowMapCacheView viewInput = ShadowMapCacheInputs.BuildView(cameraData, true);
            bool ownerCapable = camera != null && ShadowMapCacheResolver.IsOwner(viewInput) && ShadowClipmapManager.CanClaimOwnership(m_Levels.state, viewInput.viewId, viewInput.rendersToTexture, m_FrameIndex);
            Span<ShadowClipmapCascade> cascades = stackalloc ShadowClipmapCascade[MainLightShadowMapCacheView.k_MaxCascades];
            MainLightShadowMapCacheFit fit = MainLightShadowMapCacheFit.Native;
            for (int i = 0; i < cascadeCount && fit == MainLightShadowMapCacheFit.Native; ++i)
            {
                if (!ShadowUtils.ExtractDirectionalLightMatrix(ref cullResults, shadowData, mainLightIndex, i, shadowData.mainLightRenderTargetWidth, shadowData.mainLightRenderTargetHeight, cascadeResolution, m_Light.shadowNearPlane, out Vector4 sphere, out ShadowSliceData slice))
                    fit = MainLightShadowMapCacheFit.Remembered;
                else
                    cascades[i] = LiveCascadeInput(sphere, slice, cascadeResolution, cameraPosition);
            }

            if (ownerCapable)
            {
                Hash128 fitKey = ComputeFitKey(camera, cameraData, shadowData, m_Light, cascadeCount);
                if (fit == MainLightShadowMapCacheFit.Native)
                    RememberFit(camera, fitKey, cascades.Slice(0, cascadeCount));
                else if (!TryRecallFit(camera, fitKey, cameraPosition, cascades.Slice(0, cascadeCount)))
                    return m_View.Inactive(MainLightShadowMapCacheState.CascadeFitFailed);
            }
            else if (fit != MainLightShadowMapCacheFit.Native)
            {
                return m_View.Inactive(MainLightShadowMapCacheState.CascadeFitFailed);
            }

            bool stencil = (cameraData.renderer as UniversalRenderer)?.shadowmapStencil ?? false;
            GraphicsFormat depthStencilFormat = ShadowUtils.GetShadowmapDepthStencilFormat(shadowData.mainLightShadowmapDepthBits, stencil);
            Hash128 contentHash = ComputeContentHash(camera, m_Light);
            bool owner = ownerCapable && ShadowClipmapManager.TryClaimOwnership(m_Levels.state, viewInput.viewId, viewInput.rendersToTexture, m_FrameIndex);
            m_View.Activate(mainLightIndex, cascadeCount, owner, fit, !m_LightData.cacheDynamicShadows);
            ShadowClipmapLight lightInput = BuildLightInput(m_Light, m_LightData, cascadeCount, cascadeResolution, UniversalRenderPipeline.asset, shadowData.supportsSoftShadows);
            lightInput.firstCachedLevel = firstCachedCascade;

            int evictionsBefore = m_Levels.state.pagePool.evictions;
            if (owner)
            {
                ShadowClipmapState levelsState = m_Levels.state;
                levelsState.poolBudgetPages = GetPoolBudgetPages(poolBudgetWindows, cascadeCount - Mathf.Min(firstCachedCascade, cascadeCount), cascadeResolution);
                levelsState.maxPoolSlotsPerSide = SystemInfo.maxTextureSize / k_PageResolution;
                if (m_Levels.lightUpdatePending)
                {
                    m_Levels.lightUpdatePending = false;
                    ShadowClipmapManager.UpdateLight(lightInput, m_Levels.state);
                }

                var ownerInput = new ShadowClipmapOwner
                {
                    viewId = viewInput.viewId,
                    position = cameraPosition,
                    contentHash = contentHash,
                };
                ShadowClipmapManager.PlaceLevels(ownerInput, cascades.Slice(0, cascadeCount), k_BorderTexels, m_Levels.state);
                AllocateStore(cascadeCount, depthStencilFormat);
                ShadowClipmapManager.CollectRegions(m_Levels.state, m_View.regions);
                if (m_View.regions.Count > 0)
                {
                    int finestLevel = cascadeCount;
                    foreach (ShadowClipmapRegion region in m_View.regions)
                        finestLevel = Mathf.Min(finestLevel, region.level);
                    float lodOrthoSize = GetLodOrthoSize(camera, GetCascadeNearDistance(finestLevel, cascadeCount, shadowData.mainLightShadowCascadesSplit, cameraData.maxShadowDistance, camera.nearClipPlane));
                    MainLightShadowMapCacheStoreCull result;
                    CullingResults storeCullingResults;
                    int storeLightIndex;
                    float ownerDepth = ShadowClipmapMath.ToLightSpace(m_Levels.state.lightView, cameraPosition).z;
                    var column = new ShadowClipmapDepthRange { near = ownerDepth - k_StoreColumnHalfDepth, far = ownerDepth + k_StoreColumnHalfDepth };
                    using (s_StoreCullMarker.Auto())
                        result = TryCullStore(camera, ref context, finestLevel, lodOrthoSize, m_View.regions, column, out storeCullingResults, out storeLightIndex);
                    if (result == MainLightShadowMapCacheStoreCull.Culled)
                    {
                        bool hasCasterBounds = storeCullingResults.GetShadowCasterBounds(storeLightIndex, out Bounds casterBounds);
                        ShadowClipmapDepthRange casterDepthRange = hasCasterBounds
                            ? ShadowClipmapMath.GetCasterDepthRange(m_Levels.state.lightView, casterBounds, GetCasterDepthMargin(m_View.regions))
                            : default;
                        bool castersKnown = UniversalRenderPipeline.asset == null || UniversalRenderPipeline.asset.gpuResidentDrawerMode == GPUResidentDrawerMode.Disabled;
                        m_View.SetStoreCulling(storeCullingResults, storeLightIndex, casterDepthRange, castersKnown);
                        ShadowClipmapManager.CommitRendered(m_Levels.state, ownerInput, m_View.regions, 0, m_View.regions.Count, casterDepthRange, castersKnown);
                        foreach (ShadowClipmapRegion region in m_View.regions)
                        {
                            m_Levels.renderedFrameByLevel[region.level] = m_FrameIndex;
                            m_Levels.renderedTimeByLevel[region.level] = m_FrameTime;
                        }
                    }
                    else
                    {
                        m_View.RecordStoreCullFailure(result);
                        m_View.regions.Clear();
                    }
                }
            }

            m_View.RecordPool(m_Levels.state.pagePool, m_Levels.state.pagePool.evictions - evictionsBefore, owner ? m_Levels.state.boundsInvalidatedPages : 0);
            bool usesReversedZBuffer = SystemInfo.usesReversedZBuffer;
            bool lightIsCurrent = ShadowClipmapManager.IsCurrent(lightInput, m_Levels.state);
            for (int i = 0; i < cascadeCount; ++i)
            {
                ShadowClipmapLiveReason liveReason = ShadowClipmapResolver.GetLiveReason(m_Levels.state, i, cascades[i], cascadeResolution, k_BorderTexels, contentHash, out RectInt window);
                if (liveReason == ShadowClipmapLiveReason.None)
                    liveReason = GetComposeBlocker(viewInput.usesLayerCullDistances, lightIsCurrent, m_Levels.pool.depthStencilFormat == depthStencilFormat, fit);

                ShadowSliceData slice = default;
                ShadowClipmapDepthRange windowDepthRange = default;
                if (liveReason == ShadowClipmapLiveReason.None)
                {
                    windowDepthRange = ShadowClipmapResolver.GetWindowDepthRange(m_Levels.state, i, cascades[i], k_BorderTexels);
                    ShadowClipmapResolver.GetWindowMatrices(m_Levels.state, i, window, windowDepthRange, usesReversedZBuffer, out slice.viewMatrix, out slice.projectionMatrix, out slice.shadowTransform);
                    slice.offsetX = (i % 2) * cascadeResolution;
                    slice.offsetY = (i / 2) * cascadeResolution;
                    slice.resolution = cascadeResolution;
                    if (cascadeCount > 1)
                        ShadowUtils.ApplySliceTransform(ref slice, shadowData.mainLightRenderTargetWidth, shadowData.mainLightRenderTargetHeight);
                }
                m_View.SetCascade(i, liveReason, window, windowDepthRange, slice);
            }

            return m_View;
        }

        static ShadowClipmapLiveReason GetComposeBlocker(bool usesLayerCullDistances, bool lightIsCurrent, bool storeFormatMatches, MainLightShadowMapCacheFit fit)
        {
            if (usesLayerCullDistances)
                return ShadowClipmapLiveReason.LayerCullDistances;
            if (!lightIsCurrent)
                return ShadowClipmapLiveReason.LightChanged;
            if (!storeFormatMatches)
                return ShadowClipmapLiveReason.StoreFormatDiffers;
            return fit != MainLightShadowMapCacheFit.Native ? ShadowClipmapLiveReason.CascadeFitRemembered : ShadowClipmapLiveReason.None;
        }

        static ShadowClipmapCascade LiveCascadeInput(Vector4 sphere, in ShadowSliceData slice, int cascadeResolution, Vector3 cameraPosition)
        {
            float texelSize = 2.0f / (slice.projectionMatrix.m00 * cascadeResolution);
            var windowCentre = new Vector2Int(Mathf.RoundToInt(-slice.viewMatrix.m03 / texelSize), Mathf.RoundToInt(-slice.viewMatrix.m13 / texelSize));
            return CascadeInput(new Vector3(sphere.x, sphere.y, sphere.z), sphere.w, texelSize, windowCentre, cameraPosition);
        }

        static ShadowClipmapCascade CascadeInput(Vector3 centre, float radius, float texelSize, Vector2Int windowCentre, Vector3 cameraPosition)
        {
            return new ShadowClipmapCascade
            {
                sphereCentre = centre,
                sphereRadius = radius,
                sphereDistance = Vector3.Distance(centre, cameraPosition),
                texelSize = texelSize,
                windowCentre = windowCentre,
            };
        }

        internal static Hash128 ComputeFitKey(Camera camera, UniversalCameraData cameraData, UniversalShadowData shadowData, Light light, int cascadeCount)
        {
            var hash = new Hash128();
            EntityId cameraId = camera.GetEntityId();
            hash.Append(ref cameraId);
            Matrix4x4 projection = camera.projectionMatrix;
            hash.Append(ref projection);
            hash.Append(cameraData.maxShadowDistance);
            hash.Append(cascadeCount);
            hash.Append(shadowData.mainLightShadowResolution);
            Vector3 split = shadowData.mainLightShadowCascadesSplit;
            hash.Append(ref split);
            hash.Append(light.shadowNearPlane);
            return hash;
        }

        void RememberFit(Camera camera, Hash128 fitKey, ReadOnlySpan<ShadowClipmapCascade> cascades)
        {
            Matrix4x4 worldToCamera = camera.worldToCameraMatrix;
            for (int i = 0; i < cascades.Length; ++i)
            {
                Vector3 local = worldToCamera.MultiplyPoint3x4(cascades[i].sphereCentre);
                m_Levels.rememberedFit[i] = new Vector4(local.x, local.y, local.z, cascades[i].sphereRadius);
                m_Levels.rememberedTexelSizes[i] = cascades[i].texelSize;
            }
            m_Levels.rememberedFitKey = fitKey;
            m_Levels.hasRememberedFit = true;
        }

        bool TryRecallFit(Camera camera, Hash128 fitKey, Vector3 cameraPosition, Span<ShadowClipmapCascade> cascades)
        {
            if (!m_Levels.hasRememberedFit || m_Levels.rememberedFitKey != fitKey)
                return false;
            Matrix4x4 cameraToWorld = camera.cameraToWorldMatrix;
            Matrix4x4 lightView = ShadowClipmapMath.GetLightView(m_Light.transform.rotation);
            for (int i = 0; i < cascades.Length; ++i)
            {
                Vector4 remembered = m_Levels.rememberedFit[i];
                Vector3 centre = cameraToWorld.MultiplyPoint3x4(remembered);
                float texelSize = m_Levels.rememberedTexelSizes[i];
                cascades[i] = CascadeInput(centre, remembered.w, texelSize, ShadowClipmapMath.GetWindowCentre(lightView, centre, texelSize), cameraPosition);
            }
            return true;
        }

        void AbandonUnrecordedStoreRender()
        {
            if (m_View.cache == this && m_View.rendersStore && !m_View.storeRecorded)
                AbandonStoreRender(m_View);
        }

        void AllocateStore(int cascadeCount, GraphicsFormat depthStencilFormat)
        {
            ShadowClipmapPagePool pagePool = m_Levels.state.pagePool;
            ShadowMapCacheAtlas pool = m_Levels.pool;
            if (pagePool.slotsPerSide == 0)
            {
                pool.Release();
                return;
            }
            pool.EnsureTextureAllocated(pagePool.slotsPerSide * k_PageResolution, depthStencilFormat, FilterMode.Point, k_PoolName, ShadowSamplingMode.None);
            for (int i = 0; i < cascadeCount; ++i)
            {
                ShadowClipmapLevel level = m_Levels.state.GetLevel(i);
                if (level.isValid)
                    level.SetStoreGeneration(pool.generation);
            }
        }

        float GetCasterDepthMargin(List<ShadowClipmapRegion> regions)
        {
            float margin = 0.0f;
            foreach (ShadowClipmapRegion region in regions)
                margin = Mathf.Max(margin, k_BorderTexels * m_Levels.state.GetLevel(region.level).geometry.texelSize);
            return margin;
        }

        MainLightShadowMapCacheStoreCull TryCullStore(Camera owner, ref ScriptableRenderContext context, int cameraSlot, float lodOrthoSize, List<ShadowClipmapRegion> regions, in ShadowClipmapDepthRange column, out CullingResults storeCullingResults, out int storeLightIndex)
        {
            storeCullingResults = default;
            storeLightIndex = -1;
            if (owner == null)
                return MainLightShadowMapCacheStoreCull.NoCullingParameters;
            Quaternion rotation = m_Levels.state.rotation;
            GetStoreCullingBox(regions, column, out Vector2 boxMin, out Vector2 boxMax, out float near, out float far);
            Camera cullingCamera = GetCullingCamera(cameraSlot);
            PlaceCullingCamera(cullingCamera, owner, rotation, boxMin, boxMax, near, far);
            if (!cullingCamera.TryGetCullingParameters(out ScriptableCullingParameters cullingParameters))
                return MainLightShadowMapCacheStoreCull.NoCullingParameters;
            ConfigureStoreCulling(ref cullingParameters, cullingCamera, rotation, boxMin, boxMax, near, far, lodOrthoSize);

            bool useViewFrustum = m_Light.useViewFrustumForShadowCasterCull;
            m_Light.useViewFrustumForShadowCasterCull = true;
            try
            {
                storeCullingResults = context.Cull(ref cullingParameters);
                NativeArray<VisibleLight> visibleLights = storeCullingResults.visibleLights;
                for (int i = 0; i < visibleLights.Length; ++i)
                {
                    if (visibleLights[i].light == m_Light)
                    {
                        storeLightIndex = i;
                        break;
                    }
                }
                if (storeLightIndex < 0)
                    return MainLightShadowMapCacheStoreCull.LightNotVisible;

                var splits = new NativeArray<ShadowSplitData>(regions.Count, Allocator.Temp);
                Span<Plane> planes = stackalloc Plane[ShadowClipmapMath.k_RegionCullingPlaneCount];
                for (int i = 0; i < regions.Count; ++i)
                {
                    ShadowClipmapRegion region = regions[i];
                    ShadowClipmapLevel level = m_Levels.state.GetLevel(region.level);
                    float texelSize = level.geometry.texelSize;
                    var split = new ShadowSplitData { shadowCascadeBlendCullingFactor = 1.0f, cullingSphere = Vector4.zero };
                    int count = ShadowClipmapMath.GetRegionCullingPlanes(rotation, region.virtualTexels, texelSize, column.far, k_CullingMarginTexels * texelSize, planes);
                    split.cullingPlaneCount = count;
                    for (int p = 0; p < count; ++p)
                        split.SetCullingPlane(p, planes[p]);
                    splits[i] = split;
                }

                var perLightInfos = new NativeArray<LightShadowCasterCullingInfo>(visibleLights.Length, Allocator.Temp);
                perLightInfos[storeLightIndex] = new LightShadowCasterCullingInfo
                {
                    splitRange = new RangeInt(0, regions.Count),
                    projectionType = BatchCullingProjectionType.Orthographic,
                };
                context.CullShadowCasters(storeCullingResults, new ShadowCastersCullingInfos { splitBuffer = splits, perLightInfos = perLightInfos });
                return MainLightShadowMapCacheStoreCull.Culled;
            }
            finally
            {
                m_Light.useViewFrustumForShadowCasterCull = useViewFrustum;
            }
        }

        void GetStoreCullingBox(List<ShadowClipmapRegion> regions, in ShadowClipmapDepthRange column, out Vector2 boxMin, out Vector2 boxMax, out float near, out float far)
        {
            boxMin = new Vector2(float.MaxValue, float.MaxValue);
            boxMax = new Vector2(float.MinValue, float.MinValue);
            near = column.near;
            far = column.far;
            foreach (ShadowClipmapRegion region in regions)
            {
                ShadowClipmapLevel level = m_Levels.state.GetLevel(region.level);
                float texelSize = level.geometry.texelSize;
                float margin = k_CullingMarginTexels * texelSize;
                boxMin = Vector2.Min(boxMin, new Vector2(region.virtualTexels.xMin * texelSize - margin, region.virtualTexels.yMin * texelSize - margin));
                boxMax = Vector2.Max(boxMax, new Vector2(region.virtualTexels.xMax * texelSize + margin, region.virtualTexels.yMax * texelSize + margin));
            }
        }

        internal static float GetCascadeNearDistance(int cascadeIndex, int cascadeCount, Vector3 splitRatios, float shadowDistance, float cameraNear)
        {
            if (cascadeIndex == 0 || cascadeCount <= 1)
                return cameraNear;
            float ratio = cascadeIndex == 1 ? splitRatios.x : cascadeIndex == 2 ? splitRatios.y : splitRatios.z;
            return Mathf.Max(cameraNear, ratio * shadowDistance);
        }

        internal static float GetLodOrthoSize(Camera owner, float cascadeNearDistance)
        {
            if (owner.orthographic)
                return owner.orthographicSize;
            return cascadeNearDistance * Mathf.Tan(0.5f * owner.fieldOfView * Mathf.Deg2Rad);
        }

        Camera GetCullingCamera(int levelIndex)
        {
            if (m_CullingCameras[levelIndex] != null)
                return m_CullingCameras[levelIndex];
            var gameObject = new GameObject("MainLightShadowMapCacheCulling") { hideFlags = HideFlags.HideAndDontSave };
            Camera camera = gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            m_CullingCameras[levelIndex] = camera;
            return camera;
        }

        static void PlaceCullingCamera(Camera cullingCamera, Camera owner, Quaternion rotation, Vector2 boxMin, Vector2 boxMax, float near, float far)
        {
            Vector2 centre = (boxMin + boxMax) * 0.5f;
            Vector2 halfSize = (boxMax - boxMin) * 0.5f;
            Transform transform = cullingCamera.transform;
            transform.SetPositionAndRotation(rotation * new Vector3(centre.x, centre.y, near - k_CullingCameraBackOff), rotation);
            cullingCamera.orthographicSize = Mathf.Max(halfSize.y, k_MinOrthographicSize);
            cullingCamera.aspect = Mathf.Max(halfSize.x, k_MinOrthographicSize) / cullingCamera.orthographicSize;
            cullingCamera.nearClipPlane = k_CullingCameraNear;
            cullingCamera.farClipPlane = far - near + 2.0f * k_CullingCameraBackOff;
            cullingCamera.cullingMask = owner.cullingMask;
            cullingCamera.layerCullDistances = s_NoLayerCullDistances;
        }

        static void ConfigureStoreCulling(ref ScriptableCullingParameters cullingParameters, Camera cullingCamera, Quaternion rotation, Vector2 boxMin, Vector2 boxMax, float near, float far, float lodOrthoSize)
        {
            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            Vector3 forward = rotation * Vector3.forward;

            CameraProperties cameraProperties = cullingParameters.cameraProperties;
            float far0 = cameraProperties.GetShadowCullingPlane(5).distance;
            cameraProperties.SetShadowCullingPlane(0, new Plane(right, -boxMin.x));
            cameraProperties.SetShadowCullingPlane(1, new Plane(-right, boxMax.x));
            cameraProperties.SetShadowCullingPlane(2, new Plane(up, -boxMin.y));
            cameraProperties.SetShadowCullingPlane(3, new Plane(-up, boxMax.y));
            cameraProperties.SetShadowCullingPlane(4, new Plane(forward, -near));
            cameraProperties.SetShadowCullingPlane(5, new Plane(-forward, far));
            cullingParameters.cameraProperties = cameraProperties;
            cullingParameters.shadowDistance = cullingCamera.farClipPlane + (far - far0);
            cullingParameters.shadowNearPlaneOffset = 0.0f;

            cullingParameters.cullingPlaneCount = 6;
            for (int i = 0; i < 6; ++i)
                cullingParameters.SetCullingPlane(i, new Plane(Vector3.up, -k_RejectAllDistance));

            cullingParameters.cullingOptions = CullingOptions.NeedsLighting | CullingOptions.ShadowCasters | CullingOptions.DisablePerObjectCulling;
            cullingParameters.maximumVisibleLights = -1;

            Vector3 origin = rotation * new Vector3((boxMin.x + boxMax.x) * 0.5f, (boxMin.y + boxMax.y) * 0.5f, near);
            cullingParameters.origin = origin;
            LODParameters lodParameters = cullingParameters.lodParameters;
            lodParameters.isOrthographic = true;
            lodParameters.orthoSize = lodOrthoSize;
            lodParameters.cameraPosition = origin;
            cullingParameters.lodParameters = lodParameters;
        }

        internal static void AbandonStoreRender(MainLightShadowMapCacheView view)
        {
            foreach (ShadowClipmapRegion region in view.regions)
                view.levels.state.GetLevel(region.level).Invalidate(ShadowClipmapInvalidation.StoreLost);
            view.regions.Clear();
        }

        static readonly ProfilerMarker s_StoreCullMarker = new(ProfilerCategory.Render, k_StoreCullMarkerName);
        internal const string k_StoreCullMarkerName = "MainLightShadowMapCache.StoreCull";
        const float k_RejectAllDistance = 1e9f;
        const float k_CullingCameraBackOff = 1.0f;
        const float k_CullingCameraNear = 0.1f;
        const float k_MinOrthographicSize = 0.01f;
        const int k_LayerCount = 32;
        static readonly float[] s_NoLayerCullDistances = new float[k_LayerCount];

        internal static Hash128 ComputeContentHash(Camera camera, Light light)
        {
            var hash = new Hash128();
            hash.Append((camera != null ? camera.cullingMask : ~0) & light.cullingMask);
            return hash;
        }

        internal static ShadowClipmapLight BuildLightInput(Light light, UniversalAdditionalLightData lightData, int cascadeCount, int cascadeResolution, UniversalRenderPipelineAsset asset, bool supportsSoftShadows)
        {
            return new ShadowClipmapLight
            {
                lightId = light.GetEntityId(),
                rotation = light.transform.rotation,
                cascadeCount = cascadeCount,
                cascadeResolution = cascadeResolution,
                pageResolution = k_PageResolution,
                casterHash = ComputeCasterHash(light, lightData, asset, supportsSoftShadows),
                requestCount = lightData.shadowRenderingRequestCount,
                boundsRequests = lightData.shadowBoundsRequests,
                invalidationMarginTexels = k_BorderTexels + Mathf.CeilToInt(asset != null ? ShadowUtils.GetSoftShadowBiasKernelRadius(light, asset.supportsSoftShadows, asset.softShadowKernelRadiusPercent, cascadeResolution, asset) : 1.0f),
                refreshMode = ToRefreshMode(lightData.shadowRefreshAmortization),
                refreshPagesPerFrame = lightData.shadowRefreshTilesPerFrame,
                levelRequestCounts = lightData.shadowCascadeRenderingRequestCounts,
            };
        }

        static ShadowClipmapRefreshMode ToRefreshMode(ShadowRefreshAmortization amortization)
        {
            return amortization switch
            {
                ShadowRefreshAmortization.PerCascade => ShadowClipmapRefreshMode.PerLevel,
                ShadowRefreshAmortization.PerTile => ShadowClipmapRefreshMode.PerPage,
                _ => ShadowClipmapRefreshMode.Immediate,
            };
        }

        internal static Hash128 ComputeCasterHash(Light light, UniversalAdditionalLightData lightData, UniversalRenderPipelineAsset asset, bool supportsSoftShadows)
        {
            return asset != null ? ShadowMapCacheInputs.ComputeShadowSettingsHash(light, lightData, asset, supportsSoftShadows) : default;
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            isDisposed = true;
            m_GameLevels.Dispose();
            m_SceneViewLevels.Dispose();
            CoreUtils.Destroy(m_PageCopyMaterial);
            m_PageCopyMaterial = null;
            for (int i = 0; i < m_CullingCameras.Length; ++i)
            {
                if (m_CullingCameras[i] != null)
                    CoreUtils.Destroy(m_CullingCameras[i].gameObject);
                m_CullingCameras[i] = null;
            }
        }
    }
}
#endif
