#if URP_SHADOW_CACHING

using System;
using System.Collections.Generic;
using System.Globalization;
using NameAndTooltip = UnityEngine.Rendering.DebugUI.Widget.NameAndTooltip;

namespace UnityEngine.Rendering.Universal
{
    internal enum ShadowCachingAtlasViewer
    {
        None,
        AdditionalLights,
        MainLightStore,
    }

    [Serializable]
    internal class DebugDisplaySettingsShadowCaching : IDebugDisplaySettingsData, ISerializedDebugDisplaySettings
    {
        internal const int k_MaxAdditionalLightRows = 8;
        internal const float k_MinAtlasDepthRangeWidth = 0.001f;
        const string k_NoValue = "-";

        public ShadowCachingDebugState forceState { get; set; }
        public ShadowCachingAtlasViewer atlasViewer { get; set; }
        internal int additionalLightsPage { get; set; }

        float m_AtlasDepthRangeMin;
        float m_AtlasDepthRangeMax = 1.0f;
        int m_StoreViewerLevel;

        public float atlasDepthRangeMin
        {
            get => m_AtlasDepthRangeMin;
            set => m_AtlasDepthRangeMin = Mathf.Min(value, m_AtlasDepthRangeMax - k_MinAtlasDepthRangeWidth);
        }

        public float atlasDepthRangeMax
        {
            get => m_AtlasDepthRangeMax;
            set => m_AtlasDepthRangeMax = Mathf.Max(value, m_AtlasDepthRangeMin + k_MinAtlasDepthRangeWidth);
        }

        public int storeViewerLevel
        {
            get => m_StoreViewerLevel;
            set => m_StoreViewerLevel = Mathf.Clamp(value, 0, MainLightShadowMapCacheView.k_MaxCascades - 1);
        }

        internal static bool TryGetAtlasViewerTexture(DebugDisplaySettingsShadowCaching data, AdditionalLightShadowMapCache cache, MainLightShadowMapCache mainLightCache, out RTHandle atlas, out Vector4 dataRangeRemap)
        {
            atlas = null;
            dataRangeRemap = Vector4.zero;
            ShadowMapCacheAtlas source = data.atlasViewer switch
            {
                ShadowCachingAtlasViewer.AdditionalLights => cache?.atlas,
                ShadowCachingAtlasViewer.MainLightStore => mainLightCache?.pool,
                _ => null,
            };
            if (source == null || !source.isAllocated)
                return false;

            atlas = source.handle;
            dataRangeRemap = new Vector4(data.atlasDepthRangeMin, data.atlasDepthRangeMax, 0.0f, 1.0f);
            return true;
        }

        internal static ShadowCachingDebugState GetAdditionalLightState(in AdditionalLightShadowMapCacheDebugLight light, int frameIndex)
        {
            if (light.renderedFrame == frameIndex)
                return ShadowCachingDebugState.RecentlyRefreshed;
            return light.action == ShadowMapCacheSliceAction.Reuse ? ShadowCachingDebugState.Cached : ShadowCachingDebugState.Live;
        }

        internal static int GetAdditionalLightPageCount(AdditionalLightShadowMapCache cache)
        {
            int lightCount = cache?.ownerViewLights.Count ?? 0;
            return Mathf.Max(1, (lightCount + k_MaxAdditionalLightRows - 1) / k_MaxAdditionalLightRows);
        }

        static int GetShownAdditionalLightsPage(DebugDisplaySettingsShadowCaching data, AdditionalLightShadowMapCache cache)
        {
            return Mathf.Clamp(data.additionalLightsPage, 0, GetAdditionalLightPageCount(cache) - 1);
        }

        internal static ShadowCachingDebugState GetMainLightCascadeState(in MainLightShadowMapCacheDebugCascade cascade)
        {
            if (cascade.action == ShadowClipmapCascadeAction.RenderLive)
                return ShadowCachingDebugState.Live;
            return cascade.renderedThisFrame ? ShadowCachingDebugState.RecentlyRefreshed : ShadowCachingDebugState.Cached;
        }

        internal static string GetLastRefreshedText(in AdditionalLightShadowMapCacheDebugLight light, int frameIndex, double time)
        {
            return GetLastRefreshedText(light.renderedFrame, light.renderedTime, frameIndex, time);
        }

        internal static string GetLastRefreshedText(in MainLightShadowMapCacheDebugCascade cascade, int frameIndex, double time)
        {
            if (cascade.validPages == 0)
                return k_NoValue;
            return GetLastRefreshedText(cascade.renderedFrame, cascade.renderedTime, frameIndex, time);
        }

        static string GetLastRefreshedText(int renderedFrame, double renderedTime, int frameIndex, double time)
        {
            if (renderedFrame < 0)
                return k_NoValue;

            int frames = frameIndex - renderedFrame;
            string seconds = (time - renderedTime).ToString("0.0", CultureInfo.InvariantCulture);
            return frames == 1 ? $"1 frame, {seconds} s" : $"{frames} frames, {seconds} s";
        }

        internal static void RefreshAllOnDemandLights()
        {
            foreach (var lightData in Object.FindObjectsByType<UniversalAdditionalLightData>())
            {
                if (lightData.isActiveAndEnabled && lightData.usesCachedShadows)
                    lightData.RequestShadowMapRendering();
            }
        }

        internal static string GetStateName(ShadowCachingDebugState state)
        {
            switch (state)
            {
                case ShadowCachingDebugState.Cached: return "Cached";
                case ShadowCachingDebugState.RecentlyRefreshed: return "Refreshed";
                case ShadowCachingDebugState.Live: return "Realtime";
                case ShadowCachingDebugState.Stale: return "Stale";
                default: return k_NoValue;
            }
        }

        internal static string GetStateColor(ShadowCachingDebugState state)
        {
            switch (state)
            {
                case ShadowCachingDebugState.Cached: return "#E69F00";
                case ShadowCachingDebugState.RecentlyRefreshed: return "#56B4E9";
                case ShadowCachingDebugState.Live: return "#0072B2";
                case ShadowCachingDebugState.Stale: return "#D55E00";
                default: return null;
            }
        }

        internal static string GetStateText(ShadowCachingDebugState state)
        {
            string color = GetStateColor(state);
            return color != null ? $"<color={color}>\u25CF</color> {GetStateName(state)}" : GetStateName(state);
        }

        internal static string GetCascadeStateSummary(IReadOnlyList<ShadowCachingDebugState> states)
        {
            var parts = new List<string>();
            var shown = new List<ShadowCachingDebugState>();
            var cascades = new List<int>();
            for (int i = 0; i < states.Count; ++i)
            {
                if (shown.Contains(states[i]))
                    continue;
                shown.Add(states[i]);
                cascades.Clear();
                for (int j = i; j < states.Count; ++j)
                {
                    if (states[j] == states[i])
                        cascades.Add(j);
                }
                string noun = cascades.Count == 1 ? "cascade" : "cascades";
                parts.Add($"{GetStateText(states[i])} ({noun} {FormatCascadeRanges(cascades)})");
            }
            return parts.Count > 0 ? string.Join(", ", parts) : k_NoValue;
        }

        static string FormatCascadeRanges(List<int> cascades)
        {
            var ranges = new List<string>();
            int start = 0;
            for (int i = 1; i <= cascades.Count; ++i)
            {
                if (i < cascades.Count && cascades[i] == cascades[i - 1] + 1)
                    continue;
                int first = cascades[start];
                int last = cascades[i - 1];
                ranges.Add(first == last ? first.ToString(CultureInfo.InvariantCulture) : $"{first}-{last}");
                start = i;
            }
            return string.Join(", ", ranges);
        }

        internal static string GetMegabytesText(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        internal static string GetActionName(ShadowMapCacheSliceAction action)
        {
            switch (action)
            {
                case ShadowMapCacheSliceAction.Reuse: return "Reuse";
                case ShadowMapCacheSliceAction.RenderToCache: return "Render to Cache";
                default: return "Render Live";
            }
        }

        internal static string GetLiveReasonName(ShadowMapCacheLiveReason reason)
        {
            switch (reason)
            {
                case ShadowMapCacheLiveReason.NotCached: return "Not Cached";
                case ShadowMapCacheLiveReason.NoSlot: return "No Slot";
                case ShadowMapCacheLiveReason.AtlasIncompatible: return "Atlas Mismatch";
                case ShadowMapCacheLiveReason.LightChanged: return "Light Changed";
                case ShadowMapCacheLiveReason.NotRenderedYet: return "Not Rendered Yet";
                case ShadowMapCacheLiveReason.ContentMismatch: return "Content Mismatch";
                case ShadowMapCacheLiveReason.ResolutionDiffers: return "Size Differs";
                case ShadowMapCacheLiveReason.CullingPending: return "Cull Pending";
                case ShadowMapCacheLiveReason.LayerCullDistances: return "Layer Cull Distances";
                default: return k_NoValue;
            }
        }

        internal static string GetMainLightLiveReasonName(ShadowClipmapLiveReason reason)
        {
            switch (reason)
            {
                case ShadowClipmapLiveReason.NotRendered: return "Not Rendered";
                case ShadowClipmapLiveReason.LightRotating: return "Light Rotating";
                case ShadowClipmapLiveReason.NotCached: return "Not Cached";
                case ShadowClipmapLiveReason.SettingsDiffer: return "Settings Differ";
                case ShadowClipmapLiveReason.ContentMismatch: return "Content Mismatch";
                case ShadowClipmapLiveReason.TexelSizeDiffers: return "Texel Size Differs";
                case ShadowClipmapLiveReason.PagesMissing: return "Pages Missing";
                case ShadowClipmapLiveReason.LightChanged: return "Light Changed";
                case ShadowClipmapLiveReason.StoreFormatDiffers: return "Format Differs";
                case ShadowClipmapLiveReason.CascadeFitRemembered: return "Remembered Fit";
                case ShadowClipmapLiveReason.LayerCullDistances: return "Layer Cull Distances";
                case ShadowClipmapLiveReason.PoolExhausted: return "Pool Exhausted";
                default: return k_NoValue;
            }
        }

        internal static string GetMainLightStatusName(MainLightShadowMapCacheState state)
        {
            switch (state)
            {
                case MainLightShadowMapCacheState.Active: return "Active";
                case MainLightShadowMapCacheState.NoCachedLight: return "No Cached Light";
                case MainLightShadowMapCacheState.MainLightShadowsOff: return "Shadows Off";
                case MainLightShadowMapCacheState.QuadViewReuse: return "Quad View Reuse";
                case MainLightShadowMapCacheState.MainLightNotCacheable: return "Not Cacheable";
                case MainLightShadowMapCacheState.UnsupportedCascades: return "Unsupported Cascades";
                case MainLightShadowMapCacheState.CascadeFitFailed: return "Cascade Fit Failed";
                default: return k_NoValue;
            }
        }

        internal static class Strings
        {
            public static readonly NameAndTooltip MainLight = new() { name = "Main Light", tooltip = "The main light shadow cache, as the camera that writes the cache saw it this frame." };
            public static readonly NameAndTooltip MainLightName = new() { name = "Light", tooltip = "The main light." };
            public static readonly NameAndTooltip MainLightUpdateMode = new() { name = "Update Mode", tooltip = "When the main light renders its shadow. On Demand caches the shadow. Every Frame renders it live." };
            public static readonly NameAndTooltip MainLightState = new() { name = "State", tooltip = "The cache state of each cascade of the main light." };
            public static readonly NameAndTooltip MainLightTileSize = new() { name = "Tile Size", tooltip = "The size of one cascade, in texels, and the size of the main light shadow atlas." };
            public static readonly NameAndTooltip MainLightLastRenderedFrame = new() { name = "Last Rendered Frame", tooltip = "The last frame in which part of the main light cache was rendered, and how many frames ago that was." };
            public static readonly NameAndTooltip MainLightPendingRequest = new() { name = "Pending Request", tooltip = "Whether the main light has a Request Shadow Map Rendering call that the cache has not handled yet." };
            public static readonly NameAndTooltip MainLightRotationSinceRefresh = new() { name = "Light Rotation Since Refresh", tooltip = "The angle between the light rotation now and the rotation the cache was rendered with. Any rotation renders the cascades live until the cache renders again." };
            public static readonly NameAndTooltip MainLightMemory = new() { name = "Memory", tooltip = "The GPU memory of the main light cache levels. The Scene view keeps its own levels." };
            public static readonly NameAndTooltip RequestShadowMapRendering = new() { name = "Request Shadow Map Rendering", tooltip = "Render the cached shadow of the main light again." };
            public static readonly NameAndTooltip MainLightCascades = new() { name = "Cascades", tooltip = "Each shadow cascade of the main light. Each cascade is composed from one cache level." };
            public static readonly NameAndTooltip CascadeColumn = new() { name = "Cascade", tooltip = "The index of the shadow cascade." };
            public static readonly NameAndTooltip CascadeActionColumn = new() { name = "Action", tooltip = "What the camera did with the cascade this frame: Copy from Store or Render Live." };
            public static readonly NameAndTooltip CascadeStateColumn = new() { name = "State", tooltip = "The cache state of the cascade. Refreshed means part of the cache level was rendered in the current frame." };
            public static readonly NameAndTooltip CascadeReasonColumn = new() { name = "Reason", tooltip = "Why the cascade renders live this frame. A dash means the cascade is copied from the cache." };
            public static readonly NameAndTooltip TexelSizeColumn = new() { name = "Texel Size", tooltip = "The size of one texel of the cache level, in meters." };
            public static readonly NameAndTooltip PagesColumn = new() { name = "Pages", tooltip = "The number of pages of the cache level that hold a shadow, and the number of pages in the level." };
            public static readonly NameAndTooltip WindowPagesColumn = new() { name = "Window Pages", tooltip = "The number of pages under the cascade window that hold a shadow, and the number of pages under the window." };
            public static readonly NameAndTooltip CascadeLastRefreshedColumn = new() { name = "Last Refreshed", tooltip = "How many frames and seconds ago part of the cache level was last rendered. A dash means the level holds no shadow." };
            public static readonly NameAndTooltip StoreViewerLevel = new() { name = "Cache Level", tooltip = "The main light cache level to display. Each level holds one cascade." };
            public static readonly NameAndTooltip AdditionalLights = new() { name = "Additional Lights", tooltip = "Each additional light with shadows that the camera that writes the cache saw this frame." };
            public static readonly NameAndTooltip AdditionalLightsPage = new() { name = "Page", tooltip = "The page of the Additional Lights table to show. Each page lists up to eight lights." };
            public static readonly NameAndTooltip LightColumn = new() { name = "Light", tooltip = "The name of the light." };
            public static readonly NameAndTooltip StateColumn = new() { name = "State", tooltip = "The cache state of the light's shadow. Refreshed means the shadow was rendered into the cache in the current frame." };
            public static readonly NameAndTooltip ActionColumn = new() { name = "Action", tooltip = "The action the camera took with the shadow of the light this frame: Reuse, Render to Cache, or Render Live." };
            public static readonly NameAndTooltip ReasonColumn = new() { name = "Reason", tooltip = "Why the shadow renders live this frame. A dash means the shadow does not render live." };
            public static readonly NameAndTooltip TileColumn = new() { name = "Tile", tooltip = "The size of one cached shadow tile, in texels, and the number of tiles the light uses." };
            public static readonly NameAndTooltip LastRefreshedColumn = new() { name = "Last Refreshed", tooltip = "How many frames and seconds ago the shadow was last rendered into the cache. A dash means the cache holds no shadow for the light." };
            public static readonly NameAndTooltip MakeLive = new() { name = "Make Live", tooltip = "Set the Update Mode of the light to Every Frame. The shadow then renders live." };
            public static readonly NameAndTooltip MakeOnDemand = new() { name = "Make On Demand", tooltip = "Set the Update Mode of the light to On Demand. The shadow is then cached." };
            public static readonly NameAndTooltip Refresh = new() { name = "Refresh", tooltip = "Render the cached shadow of the light again." };
            public static readonly NameAndTooltip RefreshAllOnDemand = new() { name = "Refresh All On Demand", tooltip = "Render the cached shadow of every On Demand light again." };
            public static readonly NameAndTooltip AtlasViewerFoldout = new() { name = "Atlas Viewer" };
            public static readonly NameAndTooltip AtlasViewer = new() { name = "Atlas", tooltip = "Use the drop-down to select a shadow map cache atlas to display in the corner of the view." };
            public static readonly NameAndTooltip MapSize = new() { name = "Map Size", tooltip = "Set the size of the atlas viewer in the view as a percentage of the screen." };
            public static readonly NameAndTooltip AtlasDepthRangeMin = new() { name = "Depth Range Min", tooltip = "The shadow depth that displays as black. This increases contrast in the atlas viewer." };
            public static readonly NameAndTooltip AtlasDepthRangeMax = new() { name = "Depth Range Max", tooltip = "The shadow depth that displays as white. This increases contrast in the atlas viewer." };
            public static readonly NameAndTooltip Stats = new() { name = "Stats", tooltip = "What the camera that writes the cache did in its last complete frame." };
            public static readonly NameAndTooltip Advanced = new() { name = "Advanced" };
            public static readonly NameAndTooltip ForceState = new() { name = "Force State", tooltip = "Use the drop-down to paint all surfaces within the main light's shadow distance with the color of one cache state." };
        }

        internal static class WidgetFactory
        {
            internal static DebugUI.Widget CreateForceState(DebugDisplaySettingsShadowCaching data) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.ForceState,
                autoEnum = typeof(ShadowCachingDebugState),
                getter = () => (int)data.forceState,
                setter = (value) => data.forceState = (ShadowCachingDebugState)value,
                getIndex = () => (int)data.forceState,
                setIndex = (value) => data.forceState = (ShadowCachingDebugState)value
            };

            internal static DebugUI.Widget CreateRefreshAllOnDemand() => new DebugUI.Button
            {
                nameAndTooltip = Strings.RefreshAllOnDemand,
                action = RefreshAllOnDemandLights,
            };

            internal static DebugUI.Widget CreateAtlasViewer(DebugDisplaySettingsShadowCaching data) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.AtlasViewer,
                autoEnum = typeof(ShadowCachingAtlasViewer),
                getter = () => (int)data.atlasViewer,
                setter = (value) => data.atlasViewer = (ShadowCachingAtlasViewer)value,
                getIndex = () => (int)data.atlasViewer,
                setIndex = (value) => data.atlasViewer = (ShadowCachingAtlasViewer)value
            };

            internal static DebugUI.Widget CreateStoreViewerLevel(DebugDisplaySettingsShadowCaching data) => new DebugUI.IntField
            {
                nameAndTooltip = Strings.StoreViewerLevel,
                getter = () => data.storeViewerLevel,
                setter = value => data.storeViewerLevel = value,
                min = () => 0,
                max = () => MainLightShadowMapCacheView.k_MaxCascades - 1,
                isHiddenCallback = () => data.atlasViewer != ShadowCachingAtlasViewer.MainLightStore
            };

            internal static DebugUI.Widget CreateMainLightName(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightName,
                getter = () => GetMainLightName(cache()),
            };

            internal static DebugUI.Widget CreateMainLightUpdateMode(Func<MainLightShadowMapCache> cache) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.MainLightUpdateMode,
                autoEnum = typeof(LightShadowUpdateMode),
                getter = () => GetMainLightData(cache()) is UniversalAdditionalLightData lightData ? (int)lightData.shadowUpdateMode : 0,
                setter = value =>
                {
                    if (GetMainLightData(cache()) is UniversalAdditionalLightData lightData)
                        lightData.shadowUpdateMode = (LightShadowUpdateMode)value;
                },
                getIndex = () => GetMainLightData(cache()) is UniversalAdditionalLightData lightData ? (int)lightData.shadowUpdateMode : 0,
                setIndex = _ => { },
                isHiddenCallback = () => GetMainLightData(cache()) == null,
            };

            internal static DebugUI.Widget CreateMainLightState(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightState,
                getter = () => GetMainLightStateSummary(cache()),
            };

            internal static DebugUI.Widget CreateMainLightTileSize(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightTileSize,
                getter = () => GetMainLightTileSizeText(cache()),
            };

            internal static DebugUI.Widget CreateMainLightLastRenderedFrame(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightLastRenderedFrame,
                getter = () => GetMainLightLastRenderedFrameText(cache()),
            };

            internal static DebugUI.Widget CreateMainLightPendingRequest(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightPendingRequest,
                getter = () => GetMainLightPendingRequestText(cache()),
            };

            internal static DebugUI.Widget CreateMainLightRotationSinceRefresh(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightRotationSinceRefresh,
                getter = () => GetMainLightRotationSinceRefreshText(cache()),
            };

            internal static DebugUI.Widget CreateMainLightMemory(Func<MainLightShadowMapCache> cache) => new DebugUI.Value
            {
                nameAndTooltip = Strings.MainLightMemory,
                getter = () => GetMainLightMemoryText(cache()),
            };

            internal static DebugUI.Widget CreateMainLightRequestRendering(Func<MainLightShadowMapCache> cache) => CreateLightButton(() => GetMainLightData(cache()), Strings.RequestShadowMapRendering, LightShadowUpdateMode.OnDemand, lightData => lightData.RequestShadowMapRendering());

            static Light GetMainLight(MainLightShadowMapCache cache)
            {
                return cache != null ? Resources.EntityIdToObject(cache.ownerViewLightId) as Light : null;
            }

            static string GetMainLightName(MainLightShadowMapCache cache)
            {
                Light light = GetMainLight(cache);
                return light != null ? light.name : "-";
            }

            static UniversalAdditionalLightData GetMainLightData(MainLightShadowMapCache cache)
            {
                return cache != null ? GetLightData(cache.ownerViewLightId) : null;
            }

            static string GetMainLightStateSummary(MainLightShadowMapCache cache)
            {
                int rowCount = GetMainLightCascadeRowCount(cache);
                var states = new ShadowCachingDebugState[rowCount];
                for (int i = 0; i < rowCount; ++i)
                    states[i] = TryGetCascade(cache, i, out var cascade) ? GetMainLightCascadeState(cascade) : ShadowCachingDebugState.Live;
                return GetCascadeStateSummary(states);
            }

            static string GetMainLightTileSizeText(MainLightShadowMapCache cache)
            {
                UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
                int cascadeResolution = cache != null ? cache.state.cascadeResolution : 0;
                if (cascadeResolution <= 0 || asset == null)
                    return k_NoValue;
                int atlasWidth = asset.mainLightShadowmapResolution;
                int atlasHeight = asset.shadowCascadeCount == 2 ? atlasWidth >> 1 : atlasWidth;
                return $"{cascadeResolution}\u00D7{cascadeResolution} per cascade ({atlasWidth}\u00D7{atlasHeight} atlas)";
            }

            static string GetMainLightLastRenderedFrameText(MainLightShadowMapCache cache)
            {
                int lastFrame = -1;
                for (int i = 0; cache != null && i < cache.ownerViewCascades.Count; ++i)
                {
                    MainLightShadowMapCacheDebugCascade cascade = cache.ownerViewCascades[i];
                    if (cascade.validPages > 0)
                        lastFrame = Mathf.Max(lastFrame, cascade.renderedFrame);
                }
                if (lastFrame < 0)
                    return k_NoValue;
                int framesAgo = cache.ownerViewFrameIndex - lastFrame;
                return $"{lastFrame} ({framesAgo} {(framesAgo == 1 ? "frame" : "frames")} ago)";
            }

            static string GetMainLightPendingRequestText(MainLightShadowMapCache cache)
            {
                UniversalAdditionalLightData lightData = GetMainLightData(cache);
                if (lightData == null || lightData.shadowUpdateMode != LightShadowUpdateMode.OnDemand || !cache.state.hasLight)
                    return k_NoValue;
                return lightData.shadowRenderingRequestCount != cache.state.requestCount ? "Yes" : "None";
            }

            static string GetMainLightRotationSinceRefreshText(MainLightShadowMapCache cache)
            {
                Light light = GetMainLight(cache);
                if (light == null || !cache.state.hasLight || !cache.state.hasContent)
                    return k_NoValue;
                return Quaternion.Angle(cache.state.rotation, light.transform.rotation).ToString("0.0", CultureInfo.InvariantCulture) + "\u00B0";
            }

            static string GetMainLightMemoryText(MainLightShadowMapCache cache)
            {
                if (cache == null)
                    return k_NoValue;
                long game = cache.gameLevels.GetStoreMemory();
                long sceneView = cache.sceneViewLevels.GetStoreMemory();
                if (sceneView == 0)
                    return GetMegabytesText(game);
                return $"{GetMegabytesText(game + sceneView)} (Game {GetMegabytesText(game)}, Scene view {GetMegabytesText(sceneView)})";
            }

            internal static DebugUI.Widget CreateMainLightCascadesTable(Func<MainLightShadowMapCache> cache)
            {
                var table = new DebugUI.Table
                {
                    nameAndTooltip = Strings.MainLightCascades,
                    displayRowNames = false,
                };
                for (int rowIndex = 0; rowIndex < MainLightShadowMapCacheView.k_MaxCascades; ++rowIndex)
                    table.children.Add(CreateMainLightCascadeRow(cache, rowIndex));
                return table;
            }

            static DebugUI.Table.Row CreateMainLightCascadeRow(Func<MainLightShadowMapCache> cache, int rowIndex)
            {
                string cascadeName = rowIndex.ToString(CultureInfo.InvariantCulture);
                return new DebugUI.Table.Row
                {
                    displayName = string.Empty,
                    isHiddenCallback = () => rowIndex >= GetMainLightCascadeRowCount(cache()),
                    children =
                    {
                        new DebugUI.Value { nameAndTooltip = Strings.CascadeColumn, getter = () => cascadeName },
                        new DebugUI.Value { nameAndTooltip = Strings.CascadeActionColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) && cascade.action == ShadowClipmapCascadeAction.Compose ? "Copy from Store" : "Render Live" },
                        new DebugUI.Value { nameAndTooltip = Strings.CascadeStateColumn, getter = () => GetStateText(TryGetCascade(cache(), rowIndex, out var cascade) ? GetMainLightCascadeState(cascade) : ShadowCachingDebugState.Live) },
                        new DebugUI.Value { nameAndTooltip = Strings.CascadeReasonColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) ? GetMainLightLiveReasonName(cascade.liveReason) : GetMainLightInactiveReason(cache()) },
                        new DebugUI.Value { nameAndTooltip = Strings.TexelSizeColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) && cascade.pages > 0 ? cascade.texelSize.ToString("0.000", CultureInfo.InvariantCulture) + " m" : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.PagesColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) && cascade.pages > 0 ? $"{cascade.validPages} / {cascade.pages}" : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.WindowPagesColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) && cascade.windowPages > 0 ? $"{cascade.residentWindowPages} / {cascade.windowPages}" : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.CascadeLastRefreshedColumn, getter = () => TryGetCascade(cache(), rowIndex, out var cascade) ? GetLastRefreshedText(cascade, cache().ownerViewFrameIndex, cache().ownerViewTime) : k_NoValue },
                    }
                };
            }

            static int GetMainLightCascadeRowCount(MainLightShadowMapCache cache)
            {
                if (cache == null)
                    return 0;
                if (cache.ownerViewState == MainLightShadowMapCacheState.Active)
                    return cache.ownerViewCascades.Count;
                if (GetMainLight(cache) == null || cache.ownerViewState == MainLightShadowMapCacheState.MainLightShadowsOff)
                    return 0;
                UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;
                return asset != null ? Mathf.Clamp(asset.shadowCascadeCount, 0, MainLightShadowMapCacheView.k_MaxCascades) : 0;
            }

            static string GetMainLightInactiveReason(MainLightShadowMapCache cache)
            {
                if (GetMainLightData(cache) is UniversalAdditionalLightData lightData && lightData.shadowUpdateMode == LightShadowUpdateMode.EveryFrame)
                    return "Every Frame";
                return cache != null ? GetMainLightStatusName(cache.ownerViewState) : k_NoValue;
            }

            static bool TryGetCascade(MainLightShadowMapCache cache, int rowIndex, out MainLightShadowMapCacheDebugCascade cascade)
            {
                if (cache != null && cache.ownerViewState == MainLightShadowMapCacheState.Active && rowIndex < cache.ownerViewCascades.Count)
                {
                    cascade = cache.ownerViewCascades[rowIndex];
                    return true;
                }
                cascade = default;
                return false;
            }

            internal static DebugUI.Widget CreateMainLightStats(Func<MainLightShadowMapCache> cache) => new DebugUI.Foldout
            {
                displayName = "Main Light",
                opened = true,
                children =
                {
                    CreateStat("Copied Cascades", () => cache()?.ownerViewStats.composedCascades),
                    CreateStat("Live Cascades", () => cache()?.ownerViewStats.liveCascades),
                    CreateStat("Culled Cascades", () => cache()?.ownerViewStats.culledCascades),
                    CreateStat("Store Culls", () => cache()?.ownerViewStats.storeCulls),
                    CreateStat("Rendered Regions", () => cache()?.ownerViewStats.renderedRegions),
                    CreateStat("Rendered Region Texels", () => cache()?.ownerViewStats.renderedRegionTexels),
                    CreateStat("Drawn Regions", () => cache()?.ownerViewStats.drawnRegions),
                    CreateStat("Composed Pages", () => cache()?.ownerViewStats.composedPages),
                    CreateStat("Resident Pages", () => cache()?.ownerViewStats.residentPages),
                    CreateStat("Budget Pages", () => cache()?.ownerViewStats.budgetPages),
                    CreateStat("Evictions", () => cache()?.ownerViewStats.evictions),
                    new DebugUI.Value { displayName = "Pool Clamped to Max Texture Size", getter = () => cache() is MainLightShadowMapCache c ? (c.ownerViewStats.poolClamped ? "Yes" : "No") : k_NoValue },
                    CreateStat("Pages Invalidated by Bounds", () => cache()?.ownerViewStats.boundsInvalidatedPages),
                }
            };

            internal static DebugUI.Widget CreateAdditionalLightStats(Func<AdditionalLightShadowMapCache> cache) => new DebugUI.Foldout
            {
                displayName = "Additional Lights",
                opened = true,
                children =
                {
                    CreateStat("Reused Slices", () => cache()?.ownerViewStats.reusedSlices),
                    CreateStat("Rendered to Cache Slices", () => cache()?.ownerViewStats.renderedToCacheSlices),
                    CreateStat("Live Slices", () => cache()?.ownerViewStats.liveSlices),
                    CreateStat("Culled Slices", () => cache()?.ownerViewStats.culledSlices),
                    CreateStat("Drawn Slices", () => cache()?.ownerViewStats.drawnSlices),
                    CreateStat("Atlas Render Target Binds", () => cache()?.ownerViewStats.atlasRenderTargetBinds),
                }
            };

            static DebugUI.Value CreateStat(string name, Func<long?> getter) => new DebugUI.Value
            {
                displayName = name,
                getter = () => getter() is long value ? value.ToString(CultureInfo.InvariantCulture) : k_NoValue,
            };

            internal static DebugUI.Widget CreateMapSize(DebugDisplaySettingsShadowCaching data) => new DebugUI.IntField
            {
                nameAndTooltip = Strings.MapSize,
                getter = () => UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings.fullScreenDebugModeOutputSizeScreenPercent,
                setter = value => UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings.fullScreenDebugModeOutputSizeScreenPercent = value,
                incStep = 10,
                incStepMult = 50,
                min = () => 0,
                max = () => 100,
                isHiddenCallback = () => data.atlasViewer == ShadowCachingAtlasViewer.None
            };

            internal static DebugUI.Widget CreateAtlasDepthRangeMin(DebugDisplaySettingsShadowCaching data) => new DebugUI.FloatField
            {
                nameAndTooltip = Strings.AtlasDepthRangeMin,
                getter = () => data.atlasDepthRangeMin,
                setter = value => data.atlasDepthRangeMin = value,
                min = () => 0.0f,
                max = () => 1.0f,
                isHiddenCallback = () => data.atlasViewer == ShadowCachingAtlasViewer.None
            };

            internal static DebugUI.Widget CreateAtlasDepthRangeMax(DebugDisplaySettingsShadowCaching data) => new DebugUI.FloatField
            {
                nameAndTooltip = Strings.AtlasDepthRangeMax,
                getter = () => data.atlasDepthRangeMax,
                setter = value => data.atlasDepthRangeMax = value,
                min = () => 0.0f,
                max = () => 1.0f,
                isHiddenCallback = () => data.atlasViewer == ShadowCachingAtlasViewer.None
            };

            internal static DebugUI.Widget CreateAdditionalLightsPage(DebugDisplaySettingsShadowCaching data, Func<AdditionalLightShadowMapCache> cache) => new DebugUI.IntField
            {
                nameAndTooltip = Strings.AdditionalLightsPage,
                getter = () => GetShownAdditionalLightsPage(data, cache()) + 1,
                setter = value => data.additionalLightsPage = value - 1,
                min = () => 1,
                max = () => GetAdditionalLightPageCount(cache()),
                isHiddenCallback = () => GetAdditionalLightPageCount(cache()) <= 1,
            };

            internal static DebugUI.Widget CreateAdditionalLightsTable(DebugDisplaySettingsShadowCaching data, Func<AdditionalLightShadowMapCache> cache)
            {
                var table = new DebugUI.Table
                {
                    nameAndTooltip = Strings.AdditionalLights,
                    displayRowNames = false,
                };
                for (int rowIndex = 0; rowIndex < k_MaxAdditionalLightRows; ++rowIndex)
                    table.children.Add(CreateAdditionalLightRow(data, cache, rowIndex));
                return table;
            }

            static DebugUI.Table.Row CreateAdditionalLightRow(DebugDisplaySettingsShadowCaching data, Func<AdditionalLightShadowMapCache> cache, int rowIndex)
            {
                return new DebugUI.Table.Row
                {
                    displayName = string.Empty,
                    isHiddenCallback = () => !TryGetAdditionalLight(data, cache(), rowIndex, out _),
                    children =
                    {
                        new DebugUI.Value { nameAndTooltip = Strings.LightColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) ? GetLightName(light.lightId) : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.StateColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) ? GetStateText(GetAdditionalLightState(light, cache().ownerViewFrameIndex)) : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.ActionColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) ? GetActionName(light.action) : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.ReasonColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) ? GetLiveReasonName(light.liveReason) : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.TileColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) && light.sliceCount > 0 ? $"{light.resolution} x{light.sliceCount}" : k_NoValue },
                        new DebugUI.Value { nameAndTooltip = Strings.LastRefreshedColumn, getter = () => TryGetAdditionalLight(data, cache(), rowIndex, out var light) ? GetLastRefreshedText(light, cache().ownerViewFrameIndex, cache().ownerViewTime) : k_NoValue },
                        new DebugUI.Container
                        {
                            children =
                            {
                                CreateLightButton(() => GetAdditionalLightData(data, cache(), rowIndex), Strings.MakeLive, LightShadowUpdateMode.OnDemand, lightData => lightData.shadowUpdateMode = LightShadowUpdateMode.EveryFrame),
                                CreateLightButton(() => GetAdditionalLightData(data, cache(), rowIndex), Strings.MakeOnDemand, LightShadowUpdateMode.EveryFrame, lightData => lightData.shadowUpdateMode = LightShadowUpdateMode.OnDemand),
                            }
                        },
                        CreateLightButton(() => GetAdditionalLightData(data, cache(), rowIndex), Strings.Refresh, LightShadowUpdateMode.OnDemand, lightData => lightData.RequestShadowMapRendering()),
                    }
                };
            }

            static DebugUI.Button CreateLightButton(Func<UniversalAdditionalLightData> getLightData, NameAndTooltip nameAndTooltip, LightShadowUpdateMode shownInMode, Action<UniversalAdditionalLightData> action) => new DebugUI.Button
            {
                nameAndTooltip = nameAndTooltip,
                isHiddenCallback = () => getLightData() is not UniversalAdditionalLightData lightData || lightData.shadowUpdateMode != shownInMode,
                action = () =>
                {
                    if (getLightData() is UniversalAdditionalLightData lightData)
                        action(lightData);
                },
            };

            static UniversalAdditionalLightData GetAdditionalLightData(DebugDisplaySettingsShadowCaching data, AdditionalLightShadowMapCache cache, int rowIndex)
            {
                return TryGetAdditionalLight(data, cache, rowIndex, out var light) ? GetLightData(light.lightId) : null;
            }

            static UniversalAdditionalLightData GetLightData(EntityId lightId)
            {
                return Resources.EntityIdToObject(lightId) is Light sceneLight && sceneLight.TryGetComponent(out UniversalAdditionalLightData lightData) ? lightData : null;
            }

            static bool TryGetAdditionalLight(DebugDisplaySettingsShadowCaching data, AdditionalLightShadowMapCache cache, int rowIndex, out AdditionalLightShadowMapCacheDebugLight light)
            {
                int lightIndex = GetShownAdditionalLightsPage(data, cache) * k_MaxAdditionalLightRows + rowIndex;
                if (cache != null && lightIndex < cache.ownerViewLights.Count)
                {
                    light = cache.ownerViewLights[lightIndex];
                    return true;
                }
                light = default;
                return false;
            }

            static string GetLightName(EntityId lightId)
            {
                return Resources.EntityIdToObject(lightId) is Light light ? light.name : k_NoValue;
            }
        }

        [DisplayInfo(name = "Shadow Caching", order = 5)]
        internal class SettingsPanel : DebugDisplaySettingsPanel<DebugDisplaySettingsShadowCaching>
        {
            public SettingsPanel(DebugDisplaySettingsShadowCaching data)
                : base(data)
            {
                AddWidget(new DebugUI.Foldout
                {
                    nameAndTooltip = Strings.MainLight,
                    opened = true,
                    children =
                    {
                        WidgetFactory.CreateMainLightName(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightUpdateMode(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightState(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightTileSize(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightLastRenderedFrame(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightPendingRequest(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightRotationSinceRefresh(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightMemory(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightRequestRendering(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateMainLightCascadesTable(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache)
                    }
                });
                AddWidget(new DebugUI.Foldout
                {
                    nameAndTooltip = Strings.AdditionalLights,
                    opened = true,
                    children =
                    {
                        WidgetFactory.CreateAdditionalLightsTable(data, () => UniversalRenderPipeline.defaultRendererAdditionalLightShadowMapCache),
                        WidgetFactory.CreateAdditionalLightsPage(data, () => UniversalRenderPipeline.defaultRendererAdditionalLightShadowMapCache),
                        WidgetFactory.CreateRefreshAllOnDemand()
                    }
                });
                AddWidget(new DebugUI.Foldout
                {
                    nameAndTooltip = Strings.AtlasViewerFoldout,
                    opened = false,
                    children =
                    {
                        WidgetFactory.CreateAtlasViewer(data),
                        WidgetFactory.CreateStoreViewerLevel(data),
                        WidgetFactory.CreateMapSize(data),
                        WidgetFactory.CreateAtlasDepthRangeMin(data),
                        WidgetFactory.CreateAtlasDepthRangeMax(data)
                    }
                });
                AddWidget(new DebugUI.Foldout
                {
                    nameAndTooltip = Strings.Stats,
                    opened = false,
                    children =
                    {
                        WidgetFactory.CreateMainLightStats(() => UniversalRenderPipeline.defaultRendererMainLightShadowMapCache),
                        WidgetFactory.CreateAdditionalLightStats(() => UniversalRenderPipeline.defaultRendererAdditionalLightShadowMapCache)
                    }
                });
                AddWidget(new DebugUI.Foldout
                {
                    nameAndTooltip = Strings.Advanced,
                    opened = false,
                    children =
                    {
                        WidgetFactory.CreateForceState(data)
                    }
                });
            }
        }

        public bool AreAnySettingsActive => forceState != ShadowCachingDebugState.None || atlasViewer != ShadowCachingAtlasViewer.None;

        IDebugDisplaySettingsPanelDisposable IDebugDisplaySettingsData.CreatePanel()
        {
            return new SettingsPanel(this);
        }
    }
}

#endif
