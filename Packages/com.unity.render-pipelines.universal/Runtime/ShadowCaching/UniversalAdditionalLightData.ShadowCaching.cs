#if URP_SHADOW_CACHING
using System;
using System.ComponentModel;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Options for when URP renders the shadow map of a Light.
    /// </summary>
    public enum LightShadowUpdateMode
    {
        /// <summary>
        /// URP renders the shadow map every frame.
        /// </summary>
        EveryFrame = 0,

        /// <summary>
        /// URP renders the shadow map once, then reuses it until you call <see cref="UniversalAdditionalLightData.RequestShadowMapRendering()"/>.
        /// </summary>
        OnDemand = 1,

        /// <summary>
        /// Reserved.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        Automatic = 2,
    }

    /// <summary>
    /// Options for how URP spreads the rendering of a cached main light shadow map over frames after a request.
    /// </summary>
    public enum ShadowRefreshAmortization
    {
        /// <summary>
        /// URP renders every requested part of the shadow map in the next frames, as fast as it can.
        /// </summary>
        None = 0,

        /// <summary>
        /// URP renders the requested cascades one per frame, from the largest cascade to the smallest.
        /// </summary>
        PerCascade = 1,

        /// <summary>
        /// URP renders at most <see cref="UniversalAdditionalLightData.shadowRefreshTilesPerFrame"/> tiles per frame, from the largest cascade to the smallest.
        /// </summary>
        PerTile = 2,
    }

    public partial class UniversalAdditionalLightData
    {
        [SerializeField] LightShadowUpdateMode m_ShadowUpdateMode = LightShadowUpdateMode.EveryFrame;
        [SerializeField] bool m_CacheDynamicShadows = true;
        [SerializeField] ShadowRefreshAmortization m_ShadowRefreshAmortization = ShadowRefreshAmortization.None;
        [SerializeField] int m_ShadowRefreshTilesPerFrame = k_DefaultShadowRefreshTilesPerFrame;

        const int k_DefaultShadowRefreshTilesPerFrame = 16;
        const int k_MaxShadowCascades = 4;

        uint m_ShadowRenderingRequestCount;
        readonly uint[] m_ShadowCascadeRenderingRequestCounts = new uint[k_MaxShadowCascades];
        ShadowMapCacheBoundsRequests m_ShadowBoundsRequests;
        int m_ShadowCacheSettingsVersion;

        /// <summary>
        /// Controls whether the cached shadow map of this Light includes dynamic shadow casters.
        /// </summary>
        /// <remarks>
        /// This setting applies when <see cref="shadowUpdateMode"/> is <see cref="LightShadowUpdateMode.OnDemand"/>.
        /// When it is on, the cached shadow map holds every shadow caster.
        /// When it is off, the cached shadow map holds only the Renderers whose <see cref="Renderer.staticShadowCaster"/> is true, and URP draws the other shadow casters on top of it every frame.
        /// </remarks>
        public bool cacheDynamicShadows
        {
            get => m_CacheDynamicShadows;
            set
            {
                m_CacheDynamicShadows = value;
                MarkShadowCacheSettingsChanged();
            }
        }

        /// <summary>
        /// Controls when URP renders the shadow map of this Light. Supported for spot, point and directional lights.
        /// </summary>
        public LightShadowUpdateMode shadowUpdateMode
        {
            get => m_ShadowUpdateMode;
            set
            {
                if (m_ShadowUpdateMode == value)
                    return;
                m_ShadowUpdateMode = value;
                MarkShadowCacheSettingsChanged();
            }
        }

        /// <summary>
        /// Controls how URP spreads the rendering of the cached shadow map over frames after a request. Supported for the main directional light.
        /// </summary>
        /// <remarks>
        /// When this is not <see cref="ShadowRefreshAmortization.None"/>, URP keeps using the previous shadow map until it renders the requested parts again.
        /// Until URP renders a tile of a cascade, it uses the matching area of a larger cascade if URP has already rendered that area again.
        /// </remarks>
        public ShadowRefreshAmortization shadowRefreshAmortization
        {
            get => m_ShadowRefreshAmortization;
            set
            {
                m_ShadowRefreshAmortization = value;
                MarkShadowCacheSettingsChanged();
            }
        }

        /// <summary>
        /// The maximum number of shadow map tiles URP renders per frame when <see cref="shadowRefreshAmortization"/> is <see cref="ShadowRefreshAmortization.PerTile"/>.
        /// </summary>
        public int shadowRefreshTilesPerFrame
        {
            get => m_ShadowRefreshTilesPerFrame;
            set
            {
                m_ShadowRefreshTilesPerFrame = Mathf.Max(1, value);
                MarkShadowCacheSettingsChanged();
            }
        }

        /// <summary>
        /// Requests that URP renders one cascade of the cached shadow map of this Light again.
        /// </summary>
        /// <param name="cascadeIndex">The index of the cascade to render again, from 0 to 3.</param>
        /// <remarks>
        /// URP keeps using the previous content of the cascade until it renders the cascade again.
        /// To spread the cost over frames, request a different cascade each frame.
        /// For a spot or point Light, URP renders the whole shadow map again, the same as <see cref="RequestShadowMapRendering()"/>.
        /// </remarks>
        public void RequestShadowMapCascadeRendering(int cascadeIndex)
        {
            if (cascadeIndex < 0 || cascadeIndex >= k_MaxShadowCascades)
                throw new ArgumentOutOfRangeException(nameof(cascadeIndex), cascadeIndex, $"The cascade index must be from 0 to {k_MaxShadowCascades - 1}.");
            if (light == null || light.type != LightType.Directional)
            {
                RequestShadowMapRendering();
                return;
            }
            ++m_ShadowCascadeRenderingRequestCounts[cascadeIndex];
        }

        /// <summary>
        /// Requests that URP renders every cached part of the shadow map of this Light again.
        /// </summary>
        public void RequestShadowMapRendering()
        {
            ++m_ShadowRenderingRequestCount;
        }

        /// <summary>
        /// Requests that URP renders again the cached parts of this Light's shadow map that the given world-space bounds can affect.
        /// </summary>
        /// <param name="worldBounds">World-space bounds that enclose every shadow caster that changed. For an object that moved, include both its old and its new position.</param>
        /// <remarks>
        /// For a directional Light, URP renders again only the cached shadow map pages under the bounds, so a small change costs less than a full request.
        /// For a point Light, URP renders again only the cube map faces whose view the bounds intersect.
        /// For a spot Light, URP renders the whole shadow map again, the same as <see cref="RequestShadowMapRendering()"/>.
        /// Use <see cref="RequestShadowMapRendering()"/> for changes that bounds can't describe, such as material, skinning or vertex animation changes.
        /// </remarks>
        public void RequestShadowMapRendering(Bounds worldBounds)
        {
            if (light == null || (light.type != LightType.Directional && light.type != LightType.Point))
            {
                RequestShadowMapRendering();
                return;
            }
            m_ShadowBoundsRequests ??= new ShadowMapCacheBoundsRequests();
            m_ShadowBoundsRequests.Add(worldBounds);
        }

        internal uint shadowRenderingRequestCount => m_ShadowRenderingRequestCount;

        internal uint[] shadowCascadeRenderingRequestCounts => m_ShadowCascadeRenderingRequestCounts;

        internal ShadowMapCacheBoundsRequests shadowBoundsRequests => m_ShadowBoundsRequests;

        internal bool usesCachedShadows => m_ShadowUpdateMode == LightShadowUpdateMode.OnDemand;

        internal int shadowCacheSettingsVersion => m_ShadowCacheSettingsVersion;

        internal void MarkShadowCacheSettingsChanged()
        {
            ++m_ShadowCacheSettingsVersion;
        }

        void OnValidate()
        {
            MarkShadowCacheSettingsChanged();
        }
    }
}
#endif
