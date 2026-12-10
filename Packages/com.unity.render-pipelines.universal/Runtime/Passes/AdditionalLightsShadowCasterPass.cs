using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine.Experimental.Rendering;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.Rendering.RenderGraphModule;
using Unity.Scripting.LifecycleManagement;

namespace UnityEngine.Rendering.Universal.Internal
{
    /// <summary>
    /// Renders a shadow map atlas for additional shadow-casting Lights.
    /// </summary>
    public partial class AdditionalLightsShadowCasterPass : ScriptableRenderPass
    {
        // Internal
        internal RTHandle m_AdditionalLightsShadowmapHandle;
        internal int m_RenderTargetWidth;
        internal int m_RenderTargetHeight;
        internal ShadowSliceData[] m_AdditionalLightsShadowSlices;
        internal Vector4[] m_AdditionalLightIndexToShadowParams; // per-additional-light shadow info passed to the lighting shader (x: shadowStrength, y: softShadows, z: light type, w: perLightFirstShadowSliceIndex)
        internal readonly List<short> m_ShadowSliceToAdditionalLightIndex = new(); // For each shadow slice, store the "additional light indices" of the punctual light that casts it

        // Private
        private GraphicsFormat shadowmapDepthStencilFormat;
        private ShadowPassMode m_ShadowPassMode;
        private bool m_SetKeywordForEmptyShadowmap;
        private bool m_IssuedMessageAboutShadowSlicesTooMany;
        private bool m_IssuedMessageAboutShadowMapsRescale;
        private bool m_IssuedMessageAboutShadowMapsTooBig;
        private bool m_IssuedMessageAboutRemovedShadowSlices;
        private static bool m_IssuedMessageAboutPointLightHardShadowResolutionTooSmall;
        private static bool m_IssuedMessageAboutPointLightSoftShadowResolutionTooSmall;

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        static void ResetStaticsOnLoad()
        {
            m_IssuedMessageAboutPointLightHardShadowResolutionTooSmall = false;
            m_IssuedMessageAboutPointLightSoftShadowResolutionTooSmall = false;
            s_EmptyAdditionalShadowFadeParams = default;
            s_EmptyAdditionalLightIndexToShadowParams = new[] { c_DefaultShadowParams };
        }
#endif

        private readonly bool m_UsePersistentConstantBuffer;
        private readonly bool m_UseShadowCasterSliceBuffer;
        private readonly int m_MaxVisibleAdditionalLights;
        private float m_MaxShadowDistanceSq;
        private float m_CascadeBorder;
        private bool[] m_VisibleLightIndexToIsCastingShadows;                          // maps a "global" visible light index (index to lightData.visibleLights) to a shadow casting state (Is the light casting shadows or not?)
        private short[] m_VisibleLightIndexToAdditionalLightIndex;                     // maps a "global" visible light index (index to lightData.visibleLights) to an "additional light index" (index to arrays _AdditionalLightsPosition, _AdditionalShadowParams, ...), or -1 if it is not an additional light (i.e if it is the main light)
        private short[] m_AdditionalLightIndexToVisibleLightIndex;                     // maps additional light index (index to arrays _AdditionalLightsPosition, _AdditionalShadowParams, ...) to its "global" visible light index (index to lightData.visibleLights)
        private Vector4[] m_ExtraForwardAdditionalLightIndexToShadowParams;            // same as m_AdditionalLightIndexToShadowParams, but always indexed by visible light index. m_AdditionalLightIndexToShadowParams is indexed by shadowcasting light index when using deferred rendering.
        private bool m_NeedExtraForwardShadowParamsCopy;                               // do we need to populate m_ExtraForwardAdditionalLightIndexToShadowParams?
        private short[] m_AdditionalLightIndexToForwardLightIndex;                     // maps an additional light index back to its forward light index, so the extra forward copies can be filled outside the light loop
        private UniversalAdditionalLightData[] m_AdditionalLightIndexToAdditionalLightData; // the component the light loop already fetched, reused when the atlas layout is known
        private Vector4[] m_AdditionalLightIndexToPCSSParams;                          // per-additional-light PCSS info (x: softness, y: min filter radius, z: blocker sample count, w: filter sample count)
        private Vector4[] m_AdditionalLightIndexToPCSSZParams;                         // per-additional-light blocker depth linearization
        private Vector4[] m_ExtraForwardAdditionalLightIndexToPCSSParams;              // same as m_AdditionalLightIndexToPCSSParams, indexed like m_ExtraForwardAdditionalLightIndexToShadowParams
        private Vector4[] m_ExtraForwardAdditionalLightIndexToPCSSZParams;             // same as m_AdditionalLightIndexToPCSSZParams, indexed like m_ExtraForwardAdditionalLightIndexToShadowParams
        private Vector4[] m_AdditionalLightShadowSliceIndexToPCSSAtlas;                // per-shadow-slice atlas tile rectangle in UV, which the PCSS blocker search needs because it reads raw depth
        private bool m_AnyAdditionalLightPCSS;                                         // does any shadow casting additional light take the PCSS path this frame?
        private bool m_AnyAdditionalLightSoftShadowKernelRadius;                       // does any shadow casting additional light take the Kernel Radius path this frame?
        private int m_PCSSTemporalFrameIndex;                                          // seeds the PCSS sample rotation
        private Vector4[] m_AdditionalLightReceiverNormalBiases;                       // per-additional-light world-space receiver normal bias, four lights packed per Vector4 to keep the uniform budget low (all zero in caster mode)
        private Vector4[] m_ExtraForwardAdditionalLightReceiverNormalBiases;           // same as m_AdditionalLightReceiverNormalBiases, but indexed like m_ExtraForwardAdditionalLightIndexToShadowParams
        private bool m_ReceiverNormalBiasesCleared;                                    // lets caster mode clear the arrays once instead of every frame
        private Vector4[] m_AdditionalLightSoftShadowKernelRadii;                      // per-additional-light soft shadow kernel radius in shadow-map texels
        private Vector4[] m_ExtraForwardAdditionalLightSoftShadowKernelRadii;          // same as m_AdditionalLightSoftShadowKernelRadii, but indexed like m_ExtraForwardAdditionalLightIndexToShadowParams
        private Matrix4x4[] m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix;     // per-shadow-slice info passed to the lighting shader
        private readonly List<byte> m_GlobalShadowSliceIndexToPerLightShadowSliceIndex = new(); // For each shadow slice, store its "per-light shadow slice index" in the punctual light that casts it (can be up to 5 for point lights)
        private readonly Dictionary<int, ulong> m_ShadowRequestsHashes = new();                 // used to keep track of changes in the shadow requests and shadow atlas configuration (per camera)
#if URP_SHADOW_CACHING
        private struct ShadowMapCacheCommit
        {
            public EntityId lightId;
            public int firstGlobalShadowSliceIndex;
            public int sliceCount;
        }

        private AdditionalLightShadowMapCacheView m_ShadowMapCacheView;
        private bool m_UsesShadowMapCacheAtlas;
        private readonly List<ShadowMapCacheSliceAction> m_GlobalShadowSliceCacheActions = new();
        private readonly List<ShadowMapCacheSlice> m_GlobalShadowSliceCacheSlices = new();
        private readonly List<ShadowMapCacheCommit> m_ShadowMapCacheCommits = new();
        private readonly ShadowMapCacheSlice[] m_ShadowMapCacheCommitScratch = new ShadowMapCacheSlice[ShadowMapCacheEntry.k_MaxSlices];
        private readonly List<bool> m_GlobalShadowSliceDrawsDynamicCastersLive = new();
        private readonly List<bool> m_GlobalShadowSliceCachesStaticCastersOnly = new();
        private readonly List<RectInt> m_GlobalShadowSliceCacheTiles = new();
        private bool m_AnySliceDrawsDynamicCastersLive;
        [NoAutoStaticsCleanup] private static readonly ProfilingSampler s_CopyCachedStaticShadowsSampler = new("Copy Cached Static Shadows");
        [NoAutoStaticsCleanup] private static readonly ProfilingSampler s_DrawDynamicShadowCastersSampler = new("Draw Dynamic Shadow Casters");
#endif
        [NoAutoStaticsCleanup] private static readonly ProfilingSampler s_ProfilingSetupSampler = new("Setup Additional Shadows");
        [NoAutoStaticsCleanup] private static readonly ProfilingSampler s_SetKeywordsSampler = new("Set Additional Light Shadow Keywords");
        private RenderTextureDescriptor m_AdditionalLightShadowDescriptor;

        // Constants and Statics
        // Magic numbers used to identify light type when rendering shadow receiver.
        // Keep in sync with AdditionalLightRealtimeShadow code in com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl
        private const float k_LightTypeIdentifierInShadowParams_Spot = 0;
        private const float k_LightTypeIdentifierInShadowParams_Point = 1;
        private const string k_AdditionalLightShadowMapTextureName = "_AdditionalLightsShadowmapTexture";

        // Persistent constant buffer backing store (non-SSBO mode).
        // Keep in sync with CBUFFER_START(AdditionalLightShadows) in com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl
        private const int k_WorldToShadowChannel = 0;
        private const int k_ShadowParamsChannel = 4;
        private const int k_AdditionalLightShadowsChannelCount = k_ShadowParamsChannel + 1; // 4 (matrix) + 1 (shadow params), then the packed receiver normal biases and soft shadow kernel radii
        private const int k_ReceiverNormalBiasesPerVector = 4;
        private const int k_SoftShadowKernelRadiiPerVector = 4;
        private readonly int m_ReceiverNormalBiasOffset;
        private readonly int m_SoftShadowKernelRadiusOffset;
        private readonly int m_AdditionalLightShadowsBufferLength;
        private const string k_AdditionalLightShadowsCBName = "Additional Light Shadows Buffer";
        private const string k_EmptyAdditionalLightShadowsCBName = "Empty Additional Light Shadows Buffer";
        private const string k_ExtraForwardAdditionalLightShadowsCBName = "Extra Forward Additional Light Shadows Buffer";

        // Keep in sync with _AdditionalLightsPCSSData in com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl
        private const int k_PCSSParamsChannel = 0;
        private const int k_PCSSZParamsChannel = 1;
        private const int k_PCSSAtlasChannel = 2;
        private const int k_AdditionalLightPCSSChannelCount = k_PCSSAtlasChannel + 1; // params + z params + atlas
        private const string k_AdditionalLightPCSSBufferName = "Additional Light PCSS Buffer";
        private const string k_ExtraForwardAdditionalLightPCSSBufferName = "Extra Forward Additional Light PCSS Buffer";

        private NativeArray<Vector4> m_AdditionalLightPCSSScratch; // write-only on CPU, just used to upload _AdditionalLightsPCSSData without allocating
        private PersistentConstantBufferData m_AdditionalLightShadowsData;
        private GraphicsBuffer m_AdditionalLightShadowsBuffer;
        private PersistentConstantBufferData m_ExtraForwardAdditionalLightShadowsData; // only used with deferred renderer, see m_ExtraForwardAdditionalLightIndexToShadowParams
        private GraphicsBuffer m_ExtraForwardAdditionalLightShadowsBuffer;
        private GraphicsBuffer m_EmptyAdditionalLightShadowsBuffer;
        private GraphicsBuffer m_AdditionalLightPCSSBuffer; // created on every device that supports PCSS, only uploaded on frames where a light takes the PCSS path
        private GraphicsBuffer m_ExtraForwardAdditionalLightPCSSBuffer; // same as m_ExtraForwardAdditionalLightShadowsBuffer, for _AdditionalLightsPCSSData
        private ShadowCasterSliceArray m_ShadowCasterSlices;
        private GraphicsBuffer m_ShadowCasterSliceBuffer;
#if URP_SHADOW_CACHING
        // Not m_ShadowCasterSliceBuffer: each pass uploads its slices before any of the frame's binds execute.
        private ShadowCasterSliceArray m_DynamicShadowCasterSlices;
        private GraphicsBuffer m_DynamicShadowCasterSliceBuffer;
#endif

        // x is used in RenderAdditionalShadowMapAtlas to skip shadow map rendering for non-shadow-casting lights.
        // w is perLightFirstShadowSliceIndex, used in Lighting shader to find if Additional light casts shadows.
        private static readonly Vector4 c_DefaultShadowParams = new (0, 0, 0, -1);

        // zw are sample counts the shader divides by, so unused slots hold 1
        private static readonly Vector4 c_DefaultPCSSParams = new (0, 0, 1, 1);
        private static Vector4 s_EmptyAdditionalShadowFadeParams;
        private static bool s_ReceiverNormalBiasGlobalCleared;
        private static Vector4[] s_EmptyAdditionalLightIndexToShadowParams;
        private bool m_EmptyModeShadowParamsComputed;

        // Classes
        private static class AdditionalShadowsConstantBuffer
        {
            public static readonly int _AdditionalLightsWorldToShadow = Shader.PropertyToID("_AdditionalLightsWorldToShadow");
            public static readonly int _AdditionalShadowParams = Shader.PropertyToID("_AdditionalShadowParams");
            public static readonly int _AdditionalShadowReceiverNormalBias = Shader.PropertyToID("_AdditionalShadowReceiverNormalBias");
            public static readonly int _AdditionalShadowSoftShadowKernelRadius = Shader.PropertyToID("_AdditionalShadowSoftShadowKernelRadius");
            public static readonly int _AdditionalShadowFadeParams = Shader.PropertyToID("_AdditionalShadowFadeParams");
            public static readonly int _AdditionalLightsShadowmapID = Shader.PropertyToID(k_AdditionalLightShadowMapTextureName);
            public static readonly int _AdditionalLightShadowsBufferID = Shader.PropertyToID("AdditionalLightShadows");
            public static readonly int _AdditionalLightsPCSSData = Shader.PropertyToID("_AdditionalLightsPCSSData");
        }

        private class PassData
        {
            internal int shadowmapID;
            internal ShadowPassMode mode;
            internal bool usePersistentConstantBuffer;
            internal bool useShadowCasterSliceBuffer;
            internal bool stripShadowsOffVariants;
            internal TextureHandle shadowmapTexture;
            internal Vector3 cameraPosition;
            internal Vector4 orthoParams;
            internal UniversalLightData lightData;
            internal UniversalShadowData shadowData;
            internal AdditionalLightsShadowCasterPass pass;
            internal readonly RendererListHandle[] shadowRendererListsHdl = new RendererListHandle[ShaderOptions.k_MaxVisibleLightCountDesktop];
#if URP_SHADOW_CACHING
            internal TextureHandle shadowMapCacheAtlas;
            internal TextureHandle cachedStaticShadowCopy;
#endif
        }

        /// <summary>
        /// Creates a new <c>AdditionalLightsShadowCasterPass</c> instance.
        /// </summary>
        /// <param name="evt">The <c>RenderPassEvent</c> to use.</param>
        /// <seealso cref="RenderPassEvent"/>
        public AdditionalLightsShadowCasterPass(RenderPassEvent evt)
            : this(evt, RenderingUtils.usePersistentConstantBuffer)
        {
        }

        internal AdditionalLightsShadowCasterPass(RenderPassEvent evt, bool usePersistentConstantBuffer)
        {
            profilingSampler = new ProfilingSampler("Draw Additional Lights Shadowmap");
            renderPassEvent = evt;

            m_UsePersistentConstantBuffer = usePersistentConstantBuffer;
            // The PCSS data is only uploaded on the persistent constant buffer path
            Debug.Assert(m_UsePersistentConstantBuffer || !ShadowUtils.isPCSSSupported, "PCSS needs the persistent constant buffer path.");
            m_UseShadowCasterSliceBuffer = ShadowUtils.useShadowCasterSliceBuffer;
            m_MaxVisibleAdditionalLights = UniversalRenderPipeline.maxVisibleAdditionalLights;
            m_ReceiverNormalBiasOffset = m_MaxVisibleAdditionalLights * k_AdditionalLightShadowsChannelCount;
            m_SoftShadowKernelRadiusOffset = m_ReceiverNormalBiasOffset + GetReceiverNormalBiasVectorCount(m_MaxVisibleAdditionalLights);
            m_AdditionalLightShadowsBufferLength = m_SoftShadowKernelRadiusOffset + GetSoftShadowKernelRadiusVectorCount(m_MaxVisibleAdditionalLights);

            // Pre-allocated a fixed size. CommandBuffer.SetGlobal* does allow this data to grow.
            const int maxMainLights = 1;
            int maxVisibleLights = m_MaxVisibleAdditionalLights + maxMainLights;
            int maxAdditionalLightShadowParams = Math.Min(maxVisibleLights, m_MaxVisibleAdditionalLights);

            // These array sizes should be as big as ScriptableCullingParameters.maximumVisibleLights (that is defined during ScriptableRenderer.SetupCullingParameters).
            // We initialize these array sizes with the number of visible lights allowed by the UniversalRenderer.
            // The number of visible lights can become much higher when using the Deferred rendering path, we resize the arrays during Setup() if required.
            m_AdditionalLightIndexToVisibleLightIndex = new short[maxAdditionalLightShadowParams];
            m_VisibleLightIndexToAdditionalLightIndex = new short[maxVisibleLights];
            m_VisibleLightIndexToIsCastingShadows = new bool[maxVisibleLights];
            m_AdditionalLightIndexToShadowParams = new Vector4[maxAdditionalLightShadowParams];
            m_AdditionalLightIndexToForwardLightIndex = new short[maxAdditionalLightShadowParams];
            m_AdditionalLightIndexToAdditionalLightData = new UniversalAdditionalLightData[maxAdditionalLightShadowParams];
            m_AdditionalLightReceiverNormalBiases = new Vector4[GetReceiverNormalBiasVectorCount(maxAdditionalLightShadowParams)];
            m_AdditionalLightSoftShadowKernelRadii = new Vector4[GetSoftShadowKernelRadiusVectorCount(maxAdditionalLightShadowParams)];

            s_EmptyAdditionalLightIndexToShadowParams = new Vector4[maxAdditionalLightShadowParams];
            Array.Fill(s_EmptyAdditionalLightIndexToShadowParams, c_DefaultShadowParams);

            m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix = new Matrix4x4[m_MaxVisibleAdditionalLights];

            // Full size, PackPCSSBuffer copies whole arrays
            m_AdditionalLightIndexToPCSSParams = new Vector4[m_MaxVisibleAdditionalLights];
            m_AdditionalLightIndexToPCSSZParams = new Vector4[m_MaxVisibleAdditionalLights];
            m_AdditionalLightShadowSliceIndexToPCSSAtlas = new Vector4[m_MaxVisibleAdditionalLights];

            EnsureBuffersCreated();
        }

        /// <summary>
        /// Ensures persistent constant buffers are created. Called lazily from Setup
        /// in case buffers were destroyed (e.g., domain reload, graphics device reset).
        /// </summary>
        private void EnsureBuffersCreated()
        {
            if (!m_UsePersistentConstantBuffer)
                return;

            int length = m_AdditionalLightShadowsBufferLength;
            if (length <= 0)
                return;

            int pcssLength = m_MaxVisibleAdditionalLights * k_AdditionalLightPCSSChannelCount;

            if (m_NeedExtraForwardShadowParamsCopy && m_ExtraForwardAdditionalLightShadowsBuffer == null)
            {
                m_ExtraForwardAdditionalLightShadowsData = new PersistentConstantBufferData(length);
                m_ExtraForwardAdditionalLightShadowsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, length, UnsafeUtility.SizeOf<Vector4>())
                {
                    name = k_ExtraForwardAdditionalLightShadowsCBName
                };
                m_ExtraForwardAdditionalLightShadowsData.InvalidateUpload();
            }

            // Created and bound on every device that supports PCSS, even when the asset disables PCSS: with _SHADOWS_PCSS
            // converted to a dynamic branch, every Lit variant keeps the read, and Metal and Vulkan skip the draws of a
            // shader whose structured buffer isn't bound. The global binding covers the frames where this pass doesn't run.
            if (m_AdditionalLightPCSSBuffer == null && ShadowUtils.isPCSSSupported)
            {
                m_AdditionalLightPCSSScratch = new NativeArray<Vector4>(pcssLength, Allocator.Persistent);

                m_AdditionalLightPCSSBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pcssLength, UnsafeUtility.SizeOf<Vector4>())
                {
                    name = k_AdditionalLightPCSSBufferName
                };
                Shader.SetGlobalBuffer(AdditionalShadowsConstantBuffer._AdditionalLightsPCSSData, m_AdditionalLightPCSSBuffer);
            }

            if (m_NeedExtraForwardShadowParamsCopy && m_AdditionalLightPCSSBuffer != null && m_ExtraForwardAdditionalLightPCSSBuffer == null)
            {
                m_ExtraForwardAdditionalLightPCSSBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, pcssLength, UnsafeUtility.SizeOf<Vector4>())
                {
                    name = k_ExtraForwardAdditionalLightPCSSBufferName
                };
            }

            if (m_AdditionalLightShadowsBuffer != null)
                return;

            m_AdditionalLightShadowsData = new PersistentConstantBufferData(length);
            m_AdditionalLightShadowsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, length, UnsafeUtility.SizeOf<Vector4>())
            {
                name = k_AdditionalLightShadowsCBName
            };
            m_AdditionalLightShadowsData.InvalidateUpload();

            m_EmptyAdditionalLightShadowsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, length, UnsafeUtility.SizeOf<Vector4>())
            {
                name = k_EmptyAdditionalLightShadowsCBName
            };

            // Pre-fill with empty shadow params (matrices are zeroed, params set to default)
            var emptyData = new NativeArray<Vector4>(length, Allocator.Temp, NativeArrayOptions.ClearMemory);
            int shadowParamsOffset = m_MaxVisibleAdditionalLights * k_ShadowParamsChannel;

            int copyLength = Math.Min(m_MaxVisibleAdditionalLights, s_EmptyAdditionalLightIndexToShadowParams.Length);
            NativeArray<Vector4>.Copy(s_EmptyAdditionalLightIndexToShadowParams, 0, emptyData, shadowParamsOffset, copyLength);

            m_EmptyAdditionalLightShadowsBuffer.SetData(emptyData);
            emptyData.Dispose();
        }

        internal bool useShadowCasterSliceBuffer => m_UseShadowCasterSliceBuffer;

        /// <summary>
        /// Cleans up resources used by the pass.
        /// </summary>
        public void Dispose()
        {
            ReleaseRenderTargets();
            m_ShadowCasterSlices.Dispose();
            ShadowUtils.ReleaseShadowCasterSliceBuffer(ref m_ShadowCasterSliceBuffer);
#if URP_SHADOW_CACHING
            m_DynamicShadowCasterSlices.Dispose();
            ShadowUtils.ReleaseShadowCasterSliceBuffer(ref m_DynamicShadowCasterSliceBuffer);
#endif

            if (m_UsePersistentConstantBuffer)
            {
                if (m_AdditionalLightPCSSScratch.IsCreated)
                    m_AdditionalLightPCSSScratch.Dispose();

                Shader.SetGlobalConstantBuffer(AdditionalShadowsConstantBuffer._AdditionalLightShadowsBufferID, (ComputeBuffer)null, 0, 0);
                Shader.SetGlobalBuffer(AdditionalShadowsConstantBuffer._AdditionalLightsPCSSData, (GraphicsBuffer)null);

                m_AdditionalLightShadowsBuffer?.Dispose();
                m_AdditionalLightShadowsBuffer = null;
                m_AdditionalLightShadowsData.Dispose();

                m_ExtraForwardAdditionalLightShadowsBuffer?.Dispose();
                m_ExtraForwardAdditionalLightShadowsBuffer = null;
                m_ExtraForwardAdditionalLightShadowsData.Dispose();

                m_EmptyAdditionalLightShadowsBuffer?.Dispose();
                m_EmptyAdditionalLightShadowsBuffer = null;

                m_AdditionalLightPCSSBuffer?.Dispose();
                m_AdditionalLightPCSSBuffer = null;

                m_ExtraForwardAdditionalLightPCSSBuffer?.Dispose();
                m_ExtraForwardAdditionalLightPCSSBuffer = null;
            }
        }

        internal void ReleaseRenderTargets()
        {
            m_AdditionalLightsShadowmapHandle?.Release();
        }

        // Returns the guard angle that must be added to a frustum angle covering a projection map of resolution sliceResolutionInTexels,
        // in order to also cover a guard band of size guardBandSizeInTexels around the projection map.
        // Formula illustrated in https://i.ibb.co/wpW5Mnf/Calc-Guard-Angle.png
        internal static float CalcGuardAngle(float frustumAngleInDegrees, float guardBandSizeInTexels, float sliceResolutionInTexels)
        {
            float frustumAngle = frustumAngleInDegrees * Mathf.Deg2Rad;
            float halfFrustumAngle = frustumAngle / 2;
            float tanHalfFrustumAngle = Mathf.Tan(halfFrustumAngle);

            float halfSliceResolution = sliceResolutionInTexels / 2;
            float halfGuardBand = guardBandSizeInTexels / 2;
            float factorBetweenAngleTangents = 1 + halfGuardBand / halfSliceResolution;

            float tanHalfGuardAnglePlusHalfFrustumAngle = tanHalfFrustumAngle * factorBetweenAngleTangents;

            float halfGuardAnglePlusHalfFrustumAngle = Mathf.Atan(tanHalfGuardAnglePlusHalfFrustumAngle);
            float halfGuardAngleInRadian = halfGuardAnglePlusHalfFrustumAngle - halfFrustumAngle;

            float guardAngleInRadian = 2 * halfGuardAngleInRadian;
            float guardAngleInDegree = guardAngleInRadian * Mathf.Rad2Deg;

            return guardAngleInDegree;
        }

        // Returns the guard angle that must be added to a point light shadow face frustum angle
        // in order to avoid shadows missing at the boundaries between cube faces.
        internal static float GetPointLightShadowFrustumFovBiasInDegrees(int shadowSliceResolution, bool shadowFiltering, float receiverBiasTexels, float filterWideningTexels)
        {
            // Commented-out code below uses the theoretical formula to compute the required guard angle based on the number of additional
            // texels that the projection should cover. It is close to HDRP's HDShadowUtils.CalcGuardAnglePerspective method.
            // However, due to precision issues or other filtering performed at lighting for example, this formula also still requires a fudge factor.
            // Since we only handle a fixed number of resolutions, we use empirical values instead.
#if false
            float fudgeFactor = 1.5f;
            return fudgeFactor * CalcGuardAngle(90, shadowFiltering ? 5 : 1, shadowSliceResolution);
#endif

            float fovBias = 4.00f;

            // Empirical value found to remove gaps between point light shadow faces in test scenes.
            // We can see that the guard angle is roughly proportional to the inverse of resolution https://docs.google.com/spreadsheets/d/1QrIZJn18LxVKq2-K1XS4EFRZcZdZOJTTKKhDN8Z1b_s
            if (shadowSliceResolution <= ShadowUtils.kMinimumPunctualLightHardShadowResolution)
            {
                if (!m_IssuedMessageAboutPointLightHardShadowResolutionTooSmall)
                {
                    Debug.LogWarning("Too many additional punctual lights shadows, increase shadow atlas size or remove some shadowed lights");
                    m_IssuedMessageAboutPointLightHardShadowResolutionTooSmall = true; // Only output this once per shadow requests configuration
                }
            }
            else if (shadowSliceResolution <= 16)
                fovBias = 43.0f;
            else if (shadowSliceResolution <= 32)
                fovBias = 18.55f;
            else if (shadowSliceResolution <= 64)
                fovBias = 8.63f;
            else if (shadowSliceResolution <= 128)
                fovBias = 4.13f;
            else if (shadowSliceResolution <= 256)
                fovBias = 2.03f;
            else if (shadowSliceResolution <= 512)
                fovBias = 1.00f;
            else if (shadowSliceResolution <= 1024)
                fovBias = 0.50f;
            else if (shadowSliceResolution <= 2048)
                fovBias = 0.25f;

            if (shadowFiltering)
            {
                if (shadowSliceResolution <= ShadowUtils.kMinimumPunctualLightSoftShadowResolution)
                {
                    if (!m_IssuedMessageAboutPointLightSoftShadowResolutionTooSmall)
                    {
                        Debug.LogWarning("Too many additional punctual lights shadows to use Soft Shadows. Increase shadow atlas size, remove some shadowed lights or use Hard Shadows.");
                        // With such small resolutions no fovBias can give good visual results
                        m_IssuedMessageAboutPointLightSoftShadowResolutionTooSmall = true; // Only output this once per shadow requests configuration
                    }
                }
                else if (shadowSliceResolution <= 32)
                    fovBias += 9.35f;
                else if (shadowSliceResolution <= 64)
                    fovBias += 4.07f;
                else if (shadowSliceResolution <= 128)
                    fovBias += 1.77f;
                else if (shadowSliceResolution <= 256)
                    fovBias += 0.85f;
                else if (shadowSliceResolution <= 512)
                    fovBias += 0.39f;
                else if (shadowSliceResolution <= 1024)
                    fovBias += 0.17f;
                else if (shadowSliceResolution <= 2048)
                    fovBias += 0.074f;

                // These values were verified to work on untethered devices for which m_SupportsBoxFilterForShadows is true.
                // TODO: Investigate finer-tuned values for those platforms. Soft shadows are implemented differently for them.
            }

            // The receiver normal bias slides sampling positions sideways by up to receiverBiasTexels texels,
            // and a soft shadow kernel wider than the fixed kernel also reads up to filterWideningTexels texels farther,
            // so each face must also cover that much of its neighbors
            if (receiverBiasTexels > 0.0f || filterWideningTexels > 0.0f)
            {
                const float k_DiagonalSlideTexelFactor = 1.4142135623730951f; // sqrt(2), covers a slide along the face diagonal
                const float k_GuardAngleCeilingDegrees = 79.0f; // caps the widened cone at 90 + 79 = 169 degrees, short of the degenerate 180

                float halfAngle = (90.0f + fovBias) * 0.5f * Mathf.Deg2Rad;
                float worstCaseTexels = receiverBiasTexels * k_DiagonalSlideTexelFactor + filterWideningTexels;
                float guardAngle = 2.0f * Mathf.Atan(worstCaseTexels * 2.0f * Mathf.Tan(halfAngle) / shadowSliceResolution) * Mathf.Rad2Deg;
                fovBias = Mathf.Min(fovBias + guardAngle, k_GuardAngleCeilingDegrees);
            }

            return fovBias;
        }

        private ulong ResolutionLog2ForHash(int resolution)
        {
            switch (resolution)
            {
                case 4096: return 12;
                case 2048: return 11;
                case 1024: return 10;
                case 0512: return 09;
            }
            return 08;
        }

        private ulong ComputeShadowRequestHash(UniversalLightData lightData, UniversalShadowData shadowData)
        {
            ulong numberOfShadowedPointLights = 0;
            ulong numberOfSoftShadowedLights = 0;
            ulong numberOfShadowsWithResolution0128 = 0;
            ulong numberOfShadowsWithResolution0256 = 0;
            ulong numberOfShadowsWithResolution0512 = 0;
            ulong numberOfShadowsWithResolution1024 = 0;
            ulong numberOfShadowsWithResolution2048 = 0;
            ulong numberOfShadowsWithResolution4096 = 0;

            var visibleLights = lightData.visibleLights;
            for (int visibleLightIndex = 0; visibleLightIndex < visibleLights.Length; ++visibleLightIndex)
            {
                ref VisibleLight vl = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                Light light = vl.light;

                if (!ShadowUtils.IsValidShadowCastingLight(lightData, visibleLightIndex, vl.lightType, light.shadows, light.shadowStrength))
                    continue;

                switch (vl.lightType)
                {
                    case LightType.Spot: ++numberOfSoftShadowedLights; break;
                    case LightType.Point: ++numberOfShadowedPointLights; break;
                }

                int resolution = shadowData.resolution[visibleLightIndex];
                switch (resolution)
                {
                    case 0128: ++numberOfShadowsWithResolution0128; break;
                    case 0256: ++numberOfShadowsWithResolution0256; break;
                    case 0512: ++numberOfShadowsWithResolution0512; break;
                    case 1024: ++numberOfShadowsWithResolution1024; break;
                    case 2048: ++numberOfShadowsWithResolution2048; break;
                    case 4096: ++numberOfShadowsWithResolution4096; break;
                }
            }
            ulong shadowRequestsHash = ResolutionLog2ForHash(shadowData.additionalLightsShadowmapWidth) - 8; // bits [00~02]
            shadowRequestsHash |= numberOfShadowedPointLights << 03;        // bits [03~10]
            shadowRequestsHash |= numberOfSoftShadowedLights << 11;         // bits [11~18]
            shadowRequestsHash |= numberOfShadowsWithResolution0128 << 19;  // bits [19~26]
            shadowRequestsHash |= numberOfShadowsWithResolution0256 << 27;  // bits [27~34]
            shadowRequestsHash |= numberOfShadowsWithResolution0512 << 35;  // bits [35~42]
            shadowRequestsHash |= numberOfShadowsWithResolution1024 << 43;  // bits [43~49]
            shadowRequestsHash |= numberOfShadowsWithResolution2048 << 50;  // bits [50~56]
            shadowRequestsHash |= numberOfShadowsWithResolution4096 << 57;  // bits [57~63]
            return shadowRequestsHash;
        }

        private static float GetLightTypeIdentifierForShadowParams(LightType lightType)
        {
            switch (lightType)
            {
                case LightType.Spot:
                    return k_LightTypeIdentifierInShadowParams_Spot;
                case LightType.Point:
                    return k_LightTypeIdentifierInShadowParams_Point;
                default:
                    return -1;
            }
        }

        private static bool UsesBakedShadows(Light light)
        {
            return light.bakingOutput.lightmapBakeType != LightmapBakeType.Realtime;
        }

        /// <summary>
        /// Sets up the pass to render the additional lights shadowmap, or an empty shadowmap when no real
        /// shadows are drawn this frame. RecordRenderGraph() is always safe to call afterwards.
        /// </summary>
        /// <param name="renderingData">Rendering data used to retrieve the frame's context data.</param>
        /// <returns>True if the pass will render real shadow geometry, otherwise false.</returns>
        /// <seealso cref="RenderingData"/>
        public bool Setup(ref RenderingData renderingData)
        {
            ContextContainer frameData = renderingData.frameData;
            UniversalRenderingData universalRenderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();
            UniversalShadowData shadowData = frameData.Get<UniversalShadowData>();
            return Setup(universalRenderingData, cameraData, lightData, shadowData);
        }

        /// <summary>
        /// Sets up the pass to render the additional lights shadowmap, or an empty shadowmap when no real
        /// shadows are drawn this frame. RecordRenderGraph() is always safe to call afterwards.
        /// </summary>
        /// <param name="renderingData">Data containing rendering settings.</param>
        /// <param name="cameraData">Data containing camera settings.</param>
        /// <param name="lightData">Data containing light settings.</param>
        /// <param name="shadowData">Data containing shadow settings.</param>
        /// <returns>True if the pass will render real shadow geometry, otherwise false.</returns>
        public bool Setup(UniversalRenderingData renderingData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData)
        {
            return Setup(renderingData, cameraData, lightData, shadowData, false);
        }

        /// <summary>
        /// Sets up the pass to render the additional lights shadowmap, or an empty shadowmap when no real
        /// shadows are drawn this frame. RecordRenderGraph() is always safe to call afterwards.
        /// </summary>
        /// <param name="renderingData">Data containing rendering settings.</param>
        /// <param name="cameraData">Data containing camera settings.</param>
        /// <param name="lightData">Data containing light settings.</param>
        /// <param name="shadowData">Data containing shadow settings.</param>
        /// <param name="stencilBuffer">Whether to allocate a stencil buffer for the shadowmap textures.</param>
        /// <returns>True if the pass will render real shadow geometry, otherwise false.</returns>
        public bool Setup(UniversalRenderingData renderingData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, bool stencilBuffer)
        {
            return Setup(renderingData, cameraData, lightData, shadowData, stencilBuffer, true);
        }

        // Internal variant of Setup that allows setting shadowsEnabledByCamera == false, which forces the keyword-only
        // empty path (shadows disabled at camera-level, e.g. cullingMask == 0).
        internal bool Setup(UniversalRenderingData renderingData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, bool stencilBuffer, bool shadowsEnabledByCamera)
        {
            using var profScope = new ProfilingScope(s_ProfilingSetupSampler);

            bool willRenderShadowGeometry = SetupShadowPassMode(renderingData, cameraData, lightData, shadowData, stencilBuffer, shadowsEnabledByCamera);

            // Published for the systems that resolve additional light shadow indices without access to this pass.
            shadowData.visibleLightIndexToAdditionalLightIndex = m_VisibleLightIndexToAdditionalLightIndex;
            shadowData.visibleLightIndexToIsCastingShadows = m_VisibleLightIndexToIsCastingShadows;

            // Left null when there is nothing extra to bind, the empty shadowmap path already sets the params.
            bool bindExtraForwardShadowParams = m_NeedExtraForwardShadowParamsCopy && m_ShadowPassMode != ShadowPassMode.Empty;
            shadowData.extraForwardAdditionalLightShadowsBuffer = bindExtraForwardShadowParams ? m_ExtraForwardAdditionalLightShadowsBuffer : null;
            shadowData.extraForwardAdditionalLightPCSSBuffer = bindExtraForwardShadowParams ? m_ExtraForwardAdditionalLightPCSSBuffer : null;
            shadowData.extraForwardAdditionalLightShadowParams = bindExtraForwardShadowParams ? m_ExtraForwardAdditionalLightIndexToShadowParams : null;
            shadowData.extraForwardAdditionalLightReceiverNormalBiases = bindExtraForwardShadowParams && shadowData.normalBiasMode == ShadowNormalBiasMode.Receiver ? m_ExtraForwardAdditionalLightReceiverNormalBiases : null;
            shadowData.extraForwardAdditionalLightSoftShadowKernelRadii = bindExtraForwardShadowParams && UsesSoftShadowKernelRadius(shadowData) ? m_ExtraForwardAdditionalLightSoftShadowKernelRadii : null;

            return willRenderShadowGeometry;
        }

        // Decides the ShadowPassMode for the frame and prepares the state RecordRenderGraph() needs for it.
        bool SetupShadowPassMode(UniversalRenderingData renderingData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, bool stencilBuffer, bool shadowsEnabledByCamera)
        {
            UniversalRenderer universalRenderer = cameraData.renderer as UniversalRenderer;
            bool isStencilDeferred = universalRenderer != null && universalRenderer.renderingModeActual == RenderingMode.Deferred;
            m_NeedExtraForwardShadowParamsCopy = isStencilDeferred;

            // Lazy init: ensure buffers exist (may have been destroyed by domain reload or graphics device reset)
            EnsureBuffersCreated();

            // Populate shadowData with empty buffer info for TransparentSettingsPass
            shadowData.emptyAdditionalLightShadowsBuffer = m_EmptyAdditionalLightShadowsBuffer;

            shadowmapDepthStencilFormat = ShadowUtils.GetShadowmapDepthStencilFormat(shadowData.additionalLightsShadowmapDepthBits, stencilBuffer);
            shadowData.additionalLightsShadowmapFormat = shadowmapDepthStencilFormat;

            // Per frame, so the rotation keeps advancing while a cached atlas is reused
            m_PCSSTemporalFrameIndex = ShadowUtils.GetPCSSTemporalFrameIndex(cameraData);

            bool shadowsEnabled = shadowData.additionalLightShadowsEnabled;
            bool stripShadowsOffVariants = cameraData.renderer.stripShadowsOffVariants;

            if (!shadowsEnabled || !shadowsEnabledByCamera)
            {
                SetupForEmptyRendering(stripShadowsOffVariants, shadowsEnabled, lightData, shadowData);
                return false;
            }

            bool isOffscreenDepthTexture = cameraData.camera.targetTexture != null && cameraData.camera.targetTexture.format == RenderTextureFormat.Depth;
            if (!shadowData.supportsAdditionalLightShadows || isOffscreenDepthTexture)
            {
                SetupForEmptyRendering(stripShadowsOffVariants, shadowsEnabled, lightData, shadowData);
                return false;
            }

            // Reusing cached shadow maps: the pass that rendered the atlas left behind all needed member state
            // (matrices, cascades, descriptor), so we only update the mode (note that using empty mode doesn't
            // count as reuse).
            // Returning false because camera state doesn't need to be re-setup afterwards.
            if (shadowData.useCachedShadowMap)
            {
                if (m_ShadowPassMode == ShadowPassMode.DrawGeometry)
                    m_ShadowPassMode = ShadowPassMode.ReuseCachedAtlas;
                return false;
            }

            Clear();
#if URP_SHADOW_CACHING
            m_ShadowMapCacheView = shadowData.additionalLightShadowMapCacheView;
            m_UsesShadowMapCacheAtlas = m_ShadowMapCacheView != null && m_ShadowMapCacheView.usesCacheAtlas;
            AdditionalLightShadowMapCacheView cacheView = m_ShadowMapCacheView;
#endif

            // Below the cached atlas early-out, so a reused atlas keeps the flag of the pass that filled it
            m_AnyAdditionalLightPCSS = false;
            m_AnyAdditionalLightSoftShadowKernelRadius = false;

            m_RenderTargetWidth = shadowData.additionalLightsShadowmapWidth;
            m_RenderTargetHeight = shadowData.additionalLightsShadowmapHeight;

            var visibleLights = lightData.visibleLights;
            ref AdditionalLightsShadowAtlasLayout atlasLayout = ref shadowData.shadowAtlasLayout;

            // Check changes in the shadow requests and shadow atlas configuration - compute shadow request/configuration hash
            // Should only be done in the Editor or in the Debug or Checked managed code variant as computing the hash has a cost that's clearly visible when profiling.
            #if UNITY_ENABLE_CHECKS
            if (!cameraData.isPreviewCamera)
            {
                ulong newShadowRequestHash = ComputeShadowRequestHash(lightData, shadowData);
                m_ShadowRequestsHashes.TryGetValue(cameraData.camera.GetHashCode(), out ulong oldShadowRequestHash);
                if (oldShadowRequestHash != newShadowRequestHash)
                {
                    m_ShadowRequestsHashes[cameraData.camera.GetHashCode()] = newShadowRequestHash;

                    // config changed ; reset error message flags as we might need to issue those messages again
                    m_IssuedMessageAboutPointLightHardShadowResolutionTooSmall = false;
                    m_IssuedMessageAboutPointLightSoftShadowResolutionTooSmall = false;
                    m_IssuedMessageAboutShadowMapsRescale = false;
                    m_IssuedMessageAboutShadowMapsTooBig = false;
                    m_IssuedMessageAboutShadowSlicesTooMany = false;
                    m_IssuedMessageAboutRemovedShadowSlices = false;
                }
            }
            #endif

            if (m_VisibleLightIndexToAdditionalLightIndex.Length < visibleLights.Length)
            {
                // Array "visibleLights" is returned by ScriptableRenderContext.Cull()
                // The maximum number of "visibleLights" that ScriptableRenderContext.Cull() should return, is defined by parameter ScriptableCullingParameters.maximumVisibleLights
                // Universal RP sets this "ScriptableCullingParameters.maximumVisibleLights" value during ScriptableRenderer.SetupCullingParameters.
                // When using Deferred rendering, it is possible to specify a very high number of visible lights.
                m_VisibleLightIndexToAdditionalLightIndex = new short[visibleLights.Length];
                m_VisibleLightIndexToIsCastingShadows = new bool[visibleLights.Length];
            }

            int maxAdditionalLightShadowParams = Math.Min(visibleLights.Length, m_MaxVisibleAdditionalLights);
            if (m_AdditionalLightIndexToVisibleLightIndex.Length < maxAdditionalLightShadowParams)
            {
                m_AdditionalLightIndexToVisibleLightIndex = new short[maxAdditionalLightShadowParams];
                m_AdditionalLightIndexToShadowParams = new Vector4[maxAdditionalLightShadowParams];
                m_AdditionalLightIndexToForwardLightIndex = new short[maxAdditionalLightShadowParams];
                m_AdditionalLightIndexToAdditionalLightData = new UniversalAdditionalLightData[maxAdditionalLightShadowParams];
                m_AdditionalLightReceiverNormalBiases = new Vector4[GetReceiverNormalBiasVectorCount(maxAdditionalLightShadowParams)];
                m_AdditionalLightSoftShadowKernelRadii = new Vector4[GetSoftShadowKernelRadiusVectorCount(maxAdditionalLightShadowParams)];
            }

            int totalShadowSlicesCount = atlasLayout.GetTotalShadowSlicesCount();
            // When not using structured buffer, cap shadow slices to shader constant buffer limit
            int totalShadowResolutionRequestCount = atlasLayout.GetTotalShadowResolutionRequestCount();
            int shadowSlicesScaleFactor = atlasLayout.GetShadowSlicesScaleFactor();
            bool hasTooManyShadowMaps = atlasLayout.HasTooManyShadowMaps();
            int atlasSize = atlasLayout.GetAtlasSize();

            if (totalShadowSlicesCount < totalShadowResolutionRequestCount)
            {
                if (!m_IssuedMessageAboutRemovedShadowSlices)
                {
                    Debug.LogWarning($"Too many additional punctual lights shadows to look good, URP removed {totalShadowResolutionRequestCount - totalShadowSlicesCount } shadow maps to make the others fit in the shadow atlas. To avoid this, increase shadow atlas size, remove some shadowed lights, replace soft shadows by hard shadows ; or replace point lights by spot lights");
                    m_IssuedMessageAboutRemovedShadowSlices = true;  // Only output this once per shadow requests configuration
                }
            }

            if (!m_IssuedMessageAboutShadowMapsTooBig && hasTooManyShadowMaps)
            {
                Debug.LogWarning($"Too many additional punctual lights shadows. URP tried reducing shadow resolutions by {shadowSlicesScaleFactor} but it was still too much. Increase shadow atlas size, decrease big shadow resolutions, or reduce the number of shadow maps active in the same frame (currently was {totalShadowSlicesCount}).");
                m_IssuedMessageAboutShadowMapsTooBig = true; // Only output this once per shadow requests configuration
            }

            if (!m_IssuedMessageAboutShadowMapsRescale && shadowSlicesScaleFactor > 1)
            {
                Debug.Log($"Reduced additional punctual light shadows resolution by {shadowSlicesScaleFactor} to make {totalShadowSlicesCount} shadow maps fit in the {atlasSize}x{atlasSize} shadow atlas. To avoid this, increase shadow atlas size, decrease big shadow resolutions, or reduce the number of shadow maps active in the same frame");
                m_IssuedMessageAboutShadowMapsRescale = true; // Only output this once per shadow requests configuration
            }

            if (m_AdditionalLightsShadowSlices == null || m_AdditionalLightsShadowSlices.Length < totalShadowSlicesCount)
                m_AdditionalLightsShadowSlices = new ShadowSliceData[totalShadowSlicesCount];

            if (m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix == null)
                m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix = new Matrix4x4[totalShadowSlicesCount];

            // initialize _AdditionalShadowParams
            for (int i = 0; i < m_AdditionalLightIndexToShadowParams.Length; ++i)
                m_AdditionalLightIndexToShadowParams[i] = c_DefaultShadowParams;

            Array.Fill(m_AdditionalLightIndexToForwardLightIndex, (short)-1);
            Array.Clear(m_AdditionalLightIndexToAdditionalLightData, 0, m_AdditionalLightIndexToAdditionalLightData.Length);
            Array.Fill(m_AdditionalLightIndexToPCSSParams, c_DefaultPCSSParams);
            Array.Clear(m_AdditionalLightIndexToPCSSZParams, 0, m_AdditionalLightIndexToPCSSZParams.Length);
            Array.Clear(m_AdditionalLightShadowSliceIndexToPCSSAtlas, 0, m_AdditionalLightShadowSliceIndexToPCSSAtlas.Length);

            if (m_NeedExtraForwardShadowParamsCopy)
            {
                // Match length of m_AdditionalLightIndexToShadowParams, so the array can be copied into the constant buffer as-is.
                if (m_ExtraForwardAdditionalLightIndexToShadowParams == null || m_ExtraForwardAdditionalLightIndexToShadowParams.Length < m_AdditionalLightIndexToShadowParams.Length)
                {
                    m_ExtraForwardAdditionalLightIndexToShadowParams = new Vector4[m_AdditionalLightIndexToShadowParams.Length];
                    m_ExtraForwardAdditionalLightReceiverNormalBiases = new Vector4[GetReceiverNormalBiasVectorCount(m_AdditionalLightIndexToShadowParams.Length)];
                    m_ExtraForwardAdditionalLightSoftShadowKernelRadii = new Vector4[GetSoftShadowKernelRadiusVectorCount(m_AdditionalLightIndexToShadowParams.Length)];
                }

                Array.Copy(m_AdditionalLightIndexToShadowParams, m_ExtraForwardAdditionalLightIndexToShadowParams, maxAdditionalLightShadowParams);

                if (m_ExtraForwardAdditionalLightIndexToPCSSParams == null)
                {
                    m_ExtraForwardAdditionalLightIndexToPCSSParams = new Vector4[m_MaxVisibleAdditionalLights];
                    m_ExtraForwardAdditionalLightIndexToPCSSZParams = new Vector4[m_MaxVisibleAdditionalLights];
                }

                Array.Copy(m_AdditionalLightIndexToPCSSParams, m_ExtraForwardAdditionalLightIndexToPCSSParams, m_MaxVisibleAdditionalLights);
                Array.Copy(m_AdditionalLightIndexToPCSSZParams, m_ExtraForwardAdditionalLightIndexToPCSSZParams, m_MaxVisibleAdditionalLights);
            }
            for (int i = 0; i < m_VisibleLightIndexToAdditionalLightIndex.Length; ++i)
            {
                m_VisibleLightIndexToAdditionalLightIndex[i] = -1;
                m_VisibleLightIndexToIsCastingShadows[i] = false;
            }

            short additionalLightCount = 0;
            short validShadowCastingLightsCount = 0;
            short stencilDeferredLightIndex = 0;
            bool shadowSlicesExhausted = false;
            bool supportsSoftShadows = shadowData.supportsSoftShadows;
            for (int visibleLightIndex = 0; visibleLightIndex < visibleLights.Length; ++visibleLightIndex)
            {
                // Skip main directional light as it is not packed into the shadow atlas
                if (visibleLightIndex == lightData.mainLightIndex)
                    continue;

                short forwardLightIndex = additionalLightCount++;
                short lightIndexToUse = isStencilDeferred ? stencilDeferredLightIndex : forwardLightIndex;

                // We need to always set these indices, even if the light is not shadow casting or doesn't fit in the shadow slices (UUM-46577)
                m_VisibleLightIndexToAdditionalLightIndex[visibleLightIndex] = lightIndexToUse;

                // If we've reached the maximum amount of lights to support, we move on to the next light.
                if (lightIndexToUse >= m_AdditionalLightIndexToVisibleLightIndex.Length)
                    continue;

                m_AdditionalLightIndexToVisibleLightIndex[lightIndexToUse] = (short) visibleLightIndex;
                m_AdditionalLightIndexToForwardLightIndex[lightIndexToUse] = forwardLightIndex;

                ref VisibleLight visibleLight = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                Light light = visibleLight.light;
                if (light == null)
                    break;
                light.TryGetComponent(out UniversalAdditionalLightData additionalLightData);
                m_AdditionalLightIndexToAdditionalLightData[lightIndexToUse] = additionalLightData;

                LightType lightType = visibleLight.lightType;
                bool usesBakedShadows = UsesBakedShadows(light);
                float lightTypeIdentifierForShadowParams = GetLightTypeIdentifierForShadowParams(lightType);
                Vector4 shadowParams = ShadowUtils.GetAdditionalLightShadowParams(light, additionalLightData, (supportsSoftShadows && light.shadows == LightShadows.Soft), lightTypeIdentifierForShadowParams, 0);
                int perLightShadowSlicesCount = ShadowUtils.GetPunctualLightShadowSlicesCount(lightType);
                bool isValidShadowCastingLight = ShadowUtils.IsValidShadowCastingLight(lightData, visibleLightIndex, visibleLight.lightType, light.shadows, light.shadowStrength);
                if (!shadowSlicesExhausted && isValidShadowCastingLight && (m_ShadowSliceToAdditionalLightIndex.Count + perLightShadowSlicesCount) > totalShadowSlicesCount)
                {
                    if (!m_IssuedMessageAboutShadowSlicesTooMany)
                    {
                        // This case can especially happen in Deferred, where there can be a high number of visibleLights
                        Debug.Log($"There are too many shadowed additional punctual lights active at the same time, URP will not render all the shadows. To ensure all shadows are rendered, reduce the number of shadowed additional lights in the scene ; make sure they are not active at the same time ; or replace point lights by spot lights (spot lights use less shadow maps than point lights).");
                        m_IssuedMessageAboutShadowSlicesTooMany = true; // Only output this once
                    }
                    shadowSlicesExhausted = true;
                }
                shadowSlicesExhausted |= m_ShadowSliceToAdditionalLightIndex.Count >= totalShadowSlicesCount;

                bool copyExtraForwardShadowParams = m_NeedExtraForwardShadowParamsCopy && forwardLightIndex < m_ExtraForwardAdditionalLightIndexToShadowParams.Length;

                // The shader scales the baked shadow by these params in every variant, so lights without a shadow slice need them too.
                if (shadowSlicesExhausted)
                {
                    m_VisibleLightIndexToIsCastingShadows[visibleLightIndex] = usesBakedShadows;
                    shadowParams.w = c_DefaultShadowParams.w;
                    m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                    if (copyExtraForwardShadowParams)
                        m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                    if (usesBakedShadows)
                        stencilDeferredLightIndex++;
                    continue;
                }

                int perLightFirstShadowSliceIndex = m_ShadowSliceToAdditionalLightIndex.Count; // shadowSliceIndex within the global array of all additional light shadow slices
                bool shouldAddLight = false;
#if URP_SHADOW_CACHING
                ShadowMapCacheSliceAction cacheAction = cacheView != null ? cacheView.GetAction(visibleLightIndex) : ShadowMapCacheSliceAction.RenderLive;
                ShadowMapCacheEntry cacheEntry = cacheView?.GetEntry(visibleLightIndex);
                bool usesCachedTile = cacheAction != ShadowMapCacheSliceAction.RenderLive;
                int sliceMaskToRender = cacheAction == ShadowMapCacheSliceAction.RenderToCache ? ShadowMapCacheResolver.GetSliceMaskToRender(cacheView.viewInput, cacheEntry) : ~0;
                bool drawsDynamicCastersLive = cacheView != null && cacheView.DrawsDynamicCastersLive(visibleLightIndex);
                bool cachesStaticCastersOnly = cacheView != null && cacheView.CachesStaticCastersOnly(visibleLightIndex);
#endif
                for (byte perLightShadowSlice = 0; perLightShadowSlice < perLightShadowSlicesCount; ++perLightShadowSlice)
                {
                    int globalShadowSliceIndex = m_ShadowSliceToAdditionalLightIndex.Count; // shadowSliceIndex within the global array of all additional light shadow slices
#if URP_SHADOW_CACHING
                    ShadowMapCacheSliceAction sliceCacheAction = (sliceMaskToRender & (1 << perLightShadowSlice)) != 0 ? cacheAction : ShadowMapCacheSliceAction.Reuse;
#endif

                    // We need to iterate the lights even though additional lights are disabled because
                    // cullResults.GetShadowCasterBounds() does the fence sync for the shadow culling jobs.
                    bool lightRangeContainsShadowCasters = renderingData.cullResults.GetShadowCasterBounds(visibleLightIndex, out Bounds _);
#if URP_SHADOW_CACHING
                    if (!shadowData.supportsAdditionalLightShadows || !isValidShadowCastingLight || (!lightRangeContainsShadowCasters && !usesCachedTile))
#else
                    if (!shadowData.supportsAdditionalLightShadows || !isValidShadowCastingLight || !lightRangeContainsShadowCasters)
#endif
                    {
                        // Even though there are not real-time shadows, the lights might be using shadowmasks,
                        // which is why we need to update the shadow parameters, for example so shadow strength can be used.
                        // This check is to make sure we only update this for spot and point lights.
                        if (usesBakedShadows && lightTypeIdentifierForShadowParams > -1)
                        {
                            shadowParams.w = lightIndexToUse;
                            m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                            if (copyExtraForwardShadowParams)
                            {
                                shadowParams.w = forwardLightIndex;
                                m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                            }
                            m_VisibleLightIndexToIsCastingShadows[visibleLightIndex] = usesBakedShadows;
                        }
                        continue;
                    }

                    if (!atlasLayout.HasSpaceForLight(visibleLightIndex))
                    {
                        // We could not find place in the shadow atlas for shadow maps of this light.
                        // Skip it.
                    }
#if URP_SHADOW_CACHING
                    else if (sliceCacheAction == ShadowMapCacheSliceAction.Reuse)
                    {
                        ShadowMapCacheSlice cachedSlice = cacheEntry.slices[perLightShadowSlice];
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].viewMatrix = cachedSlice.viewMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].projectionMatrix = cachedSlice.projectionMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].splitData = drawsDynamicCastersLive
                            ? shadowData.visibleLightsShadowCullingInfos.UnsafeElementAt(visibleLightIndex).slices.UnsafeElementAt(perLightShadowSlice).splitData
                            : default;

                        m_ShadowSliceToAdditionalLightIndex.Add(lightIndexToUse);
                        m_GlobalShadowSliceIndexToPerLightShadowSliceIndex.Add(perLightShadowSlice);
                        m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex] = cachedSlice.shadowMapTransform;
                        shadowParams.w = perLightFirstShadowSliceIndex;
                        m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                        if (copyExtraForwardShadowParams)
                            m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                        shouldAddLight = true;
                    }
#endif
                    else if (lightType == LightType.Spot)
                    {
                        ref readonly URPLightShadowCullingInfos shadowCullingInfos = ref shadowData.visibleLightsShadowCullingInfos.UnsafeElementAt(visibleLightIndex);
                        ref readonly ShadowSliceData sliceData = ref shadowCullingInfos.slices.UnsafeElementAt(0);

                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].viewMatrix = sliceData.viewMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].projectionMatrix = sliceData.projectionMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].splitData = sliceData.splitData;

                        if (shadowCullingInfos.IsSliceValid(0))
                        {
                            m_ShadowSliceToAdditionalLightIndex.Add(lightIndexToUse);
                            m_GlobalShadowSliceIndexToPerLightShadowSliceIndex.Add(perLightShadowSlice);
                            m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex] = sliceData.shadowTransform;
                            shadowParams.w = perLightFirstShadowSliceIndex;
                            m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                            if (copyExtraForwardShadowParams)
                                m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                            shouldAddLight = true;
                        }
                    }
                    else if (lightType == LightType.Point)
                    {
                        ref readonly URPLightShadowCullingInfos shadowCullingInfos = ref shadowData.visibleLightsShadowCullingInfos.UnsafeElementAt(visibleLightIndex);
                        ref readonly ShadowSliceData sliceData = ref shadowCullingInfos.slices.UnsafeElementAt(perLightShadowSlice);

                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].viewMatrix = sliceData.viewMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].projectionMatrix = sliceData.projectionMatrix;
                        m_AdditionalLightsShadowSlices[globalShadowSliceIndex].splitData = sliceData.splitData;

                        if (shadowCullingInfos.IsSliceValid(perLightShadowSlice))
                        {
                            m_ShadowSliceToAdditionalLightIndex.Add(lightIndexToUse);
                            m_GlobalShadowSliceIndexToPerLightShadowSliceIndex.Add(perLightShadowSlice);
                            m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex] = sliceData.shadowTransform;
                            shadowParams.w = perLightFirstShadowSliceIndex;
                            m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                            if (copyExtraForwardShadowParams)
                                m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                            shouldAddLight = true;
                        }
                    }
#if URP_SHADOW_CACHING
                    if (m_ShadowSliceToAdditionalLightIndex.Count > m_GlobalShadowSliceCacheActions.Count)
                    {
                        m_GlobalShadowSliceCacheActions.Add(sliceCacheAction);
                        m_GlobalShadowSliceDrawsDynamicCastersLive.Add(drawsDynamicCastersLive);
                        m_GlobalShadowSliceCachesStaticCastersOnly.Add(cachesStaticCastersOnly);
                        m_GlobalShadowSliceCacheTiles.Add(cacheEntry != null ? cacheEntry.GetTile(perLightShadowSlice) : default);
                        m_AnySliceDrawsDynamicCastersLive |= drawsDynamicCastersLive;
                        m_GlobalShadowSliceCacheSlices.Add(new ShadowMapCacheSlice
                        {
                            viewMatrix = m_AdditionalLightsShadowSlices[globalShadowSliceIndex].viewMatrix,
                            projectionMatrix = m_AdditionalLightsShadowSlices[globalShadowSliceIndex].projectionMatrix,
                            shadowMapTransform = m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex],
                        });
                    }
#endif
                }

#if URP_SHADOW_CACHING
                if (shouldAddLight && cacheAction == ShadowMapCacheSliceAction.RenderToCache)
                {
                    m_ShadowMapCacheCommits.Add(new ShadowMapCacheCommit
                    {
                        lightId = light.GetEntityId(),
                        firstGlobalShadowSliceIndex = perLightFirstShadowSliceIndex,
                        sliceCount = m_ShadowSliceToAdditionalLightIndex.Count - perLightFirstShadowSliceIndex,
                    });
                }
#endif

                if (shouldAddLight)
                {
                    m_VisibleLightIndexToIsCastingShadows[visibleLightIndex] = true;
                    m_VisibleLightIndexToAdditionalLightIndex[visibleLightIndex] = lightIndexToUse;
                    m_AdditionalLightIndexToVisibleLightIndex[lightIndexToUse] = (short) visibleLightIndex;
                    validShadowCastingLightsCount++;
                }
                else
                {
                    m_VisibleLightIndexToIsCastingShadows[visibleLightIndex] = usesBakedShadows;
                    shadowParams.w = c_DefaultShadowParams.w;
                    m_AdditionalLightIndexToShadowParams[lightIndexToUse] = shadowParams;
                    if (copyExtraForwardShadowParams)
                        m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex] = shadowParams;
                }

                // Every light that is reachable through m_VisibleLightIndexToIsCastingShadows needs its own slot,
                // even mixed lights that only have baked shadows.
                if (m_VisibleLightIndexToIsCastingShadows[visibleLightIndex])
                    stencilDeferredLightIndex++;
            }

            // Lights that need to be rendered in the shadow map atlas
            if (validShadowCastingLightsCount == 0)
            {
                SetupForEmptyRendering(stripShadowsOffVariants, shadowsEnabled, lightData, shadowData);
                return false;
            }

            int shadowCastingLightsBufferCount = m_ShadowSliceToAdditionalLightIndex.Count;

            // Trim shadow atlas dimensions if possible (to avoid allocating texture space that will not be used)
            int atlasMaxX = 0;
            int atlasMaxY = 0;
            for (int sortedShadowResolutionRequestIndex = 0; sortedShadowResolutionRequestIndex < totalShadowSlicesCount; ++sortedShadowResolutionRequestIndex)
            {
                var shadowResolutionRequest = atlasLayout.GetSortedShadowResolutionRequest(sortedShadowResolutionRequestIndex);
                atlasMaxX = Mathf.Max(atlasMaxX, shadowResolutionRequest.offsetX + shadowResolutionRequest.allocatedResolution);
                atlasMaxY = Mathf.Max(atlasMaxY, shadowResolutionRequest.offsetY + shadowResolutionRequest.allocatedResolution);
            }
            // ...but make sure we still use power-of-two dimensions (might perform better on some hardware)

            m_RenderTargetWidth = Mathf.NextPowerOfTwo(atlasMaxX);
            m_RenderTargetHeight = Mathf.NextPowerOfTwo(atlasMaxY);
#if URP_SHADOW_CACHING
            if (m_UsesShadowMapCacheAtlas)
            {
                m_RenderTargetWidth = cacheView.cache.atlas.size;
                m_RenderTargetHeight = cacheView.cache.atlas.size;
            }
#endif

            float oneOverAtlasWidth = 1.0f / m_RenderTargetWidth;
            float oneOverAtlasHeight = 1.0f / m_RenderTargetHeight;

            // The slices of one light are contiguous
            int lastPCSSAdditionalLightIndex = -1;
            UniversalRenderPipelineAsset asset = UniversalRenderPipeline.asset;

            for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < shadowCastingLightsBufferCount; ++globalShadowSliceIndex)
            {
                int additionalLightIndex = m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex];

                // We can skip the slice if strength is zero.
                if (Mathf.Approximately(m_AdditionalLightIndexToShadowParams[additionalLightIndex].x, 0.0f) || Mathf.Approximately(m_AdditionalLightIndexToShadowParams[additionalLightIndex].w, -1.0f))
                    continue;

                int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[additionalLightIndex];
                int perLightSliceIndex = m_GlobalShadowSliceIndexToPerLightShadowSliceIndex[globalShadowSliceIndex];
                var shadowResolutionRequest = atlasLayout.GetSliceShadowResolutionRequest(visibleLightIndex, perLightSliceIndex);
                int sliceResolution = shadowResolutionRequest.allocatedResolution;

                Matrix4x4 sliceTransform = Matrix4x4.identity;
                sliceTransform.m00 = sliceResolution * oneOverAtlasWidth;
                sliceTransform.m11 = sliceResolution * oneOverAtlasHeight;

                m_AdditionalLightsShadowSlices[globalShadowSliceIndex].offsetX = shadowResolutionRequest.offsetX;
                m_AdditionalLightsShadowSlices[globalShadowSliceIndex].offsetY = shadowResolutionRequest.offsetY;
                m_AdditionalLightsShadowSlices[globalShadowSliceIndex].resolution = sliceResolution;

                sliceTransform.m03 = m_AdditionalLightsShadowSlices[globalShadowSliceIndex].offsetX * oneOverAtlasWidth;
                sliceTransform.m13 = m_AdditionalLightsShadowSlices[globalShadowSliceIndex].offsetY * oneOverAtlasHeight;

                // The first slice of a PCSS light already replaced its packed quality
                bool usesPCSS = additionalLightIndex == lastPCSSAdditionalLightIndex || ShadowUtils.IsAdditionalLightPCSSEnabled(m_AdditionalLightIndexToShadowParams[additionalLightIndex].y, asset);
                if (usesPCSS)
                {
                    m_AnyAdditionalLightPCSS = true;

                    // The blocker search reads raw depth, so it needs the tile rectangle on its own
                    m_AdditionalLightShadowSliceIndexToPCSSAtlas[globalShadowSliceIndex] = new Vector4(sliceTransform.m03, sliceTransform.m13, sliceTransform.m00, sliceTransform.m11);

                    if (additionalLightIndex != lastPCSSAdditionalLightIndex)
                    {
                        ShadowUtils.ComputeAdditionalLightPCSSParams(visibleLights.UnsafeElementAt(visibleLightIndex).light.shapeRadius,
                            m_AdditionalLightIndexToAdditionalLightData[additionalLightIndex], sliceResolution,
                            m_AdditionalLightsShadowSlices[globalShadowSliceIndex].projectionMatrix,
                            out m_AdditionalLightIndexToPCSSParams[additionalLightIndex],
                            out m_AdditionalLightIndexToPCSSZParams[additionalLightIndex]);
                        m_AdditionalLightIndexToShadowParams[additionalLightIndex].y = ShadowUtils.k_SoftShadowQualityPCSS;

                        if (m_NeedExtraForwardShadowParamsCopy)
                        {
                            short forwardLightIndex = m_AdditionalLightIndexToForwardLightIndex[additionalLightIndex];
                            if (forwardLightIndex >= 0 && forwardLightIndex < m_ExtraForwardAdditionalLightIndexToPCSSParams.Length)
                            {
                                m_ExtraForwardAdditionalLightIndexToShadowParams[forwardLightIndex].y = ShadowUtils.k_SoftShadowQualityPCSS;
                                m_ExtraForwardAdditionalLightIndexToPCSSParams[forwardLightIndex] = m_AdditionalLightIndexToPCSSParams[additionalLightIndex];
                                m_ExtraForwardAdditionalLightIndexToPCSSZParams[forwardLightIndex] = m_AdditionalLightIndexToPCSSZParams[additionalLightIndex];
                            }
                        }

                        lastPCSSAdditionalLightIndex = additionalLightIndex;
                    }
                }
                else if (m_AdditionalLightIndexToShadowParams[additionalLightIndex].y > 0.0f)
                    m_AnyAdditionalLightSoftShadowKernelRadius = true;

                // We bake scale and bias to each shadow map in the atlas in the matrix.
                // saves some instructions in shader.
                m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex] = sliceTransform * m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix[globalShadowSliceIndex];
#if URP_SHADOW_CACHING
                var sliceTile = new RectInt(shadowResolutionRequest.offsetX, shadowResolutionRequest.offsetY, sliceResolution, sliceResolution);
                cacheView?.RecordSlice(visibleLights[visibleLightIndex].light.GetEntityId(), perLightSliceIndex, GetShadowMapCacheAction(globalShadowSliceIndex), sliceTile);
#endif
            }

            UpdateTextureDescriptorIfNeeded();

            m_MaxShadowDistanceSq = cameraData.maxShadowDistance * cameraData.maxShadowDistance;
            m_CascadeBorder = shadowData.mainLightShadowCascadeBorder;
#if URP_SHADOW_CACHING
            m_ShadowPassMode = m_UsesShadowMapCacheAtlas && OnlyReusesCachedSlices() ? ShadowPassMode.ReuseCachedAtlas : ShadowPassMode.DrawGeometry;
#else
            m_ShadowPassMode = ShadowPassMode.DrawGeometry;
#endif
            return true;
        }

        private void UpdateTextureDescriptorIfNeeded()
        {
            if (   m_AdditionalLightShadowDescriptor.width != m_RenderTargetWidth
                || m_AdditionalLightShadowDescriptor.height != m_RenderTargetHeight
                || m_AdditionalLightShadowDescriptor.depthStencilFormat != shadowmapDepthStencilFormat
                || m_AdditionalLightShadowDescriptor.colorFormat != RenderTextureFormat.Shadowmap)
            {
                m_AdditionalLightShadowDescriptor = new RenderTextureDescriptor(m_RenderTargetWidth, m_RenderTargetHeight, GraphicsFormat.None, shadowmapDepthStencilFormat, Texture.GenerateAllMips)
                {
                    shadowSamplingMode = ShadowSamplingMode.CompareDepths
                };
            }
        }

        static bool AnyAdditionalLightHasMixedShadows(UniversalLightData lightData)
        {
            for (int visibleLightIndex = 0; visibleLightIndex < lightData.visibleLights.Length; ++visibleLightIndex)
            {
                if (visibleLightIndex == lightData.mainLightIndex)
                {
                    continue;
                }

                Light light = lightData.visibleLights[visibleLightIndex].light;
                if (light.shadows != LightShadows.None &&
                    light.bakingOutput.isBaked &&
                    light.bakingOutput.mixedLightingMode != MixedLightingMode.IndirectOnly &&
                    light.bakingOutput.lightmapBakeType == LightmapBakeType.Mixed)
                {
                    return true;
                }
            }

            return false;
        }

        internal void SetupForEmptyRendering(bool stripShadowsOffVariants, bool shadowsEnabled, UniversalLightData lightData, UniversalShadowData shadowData)
        {
            m_ShadowPassMode = ShadowPassMode.Empty;

            m_SetKeywordForEmptyShadowmap = ShadowUtils.ShouldEnableKeywordForEmptyShadowmap(stripShadowsOffVariants, shadowsEnabled);
            bool anyMixedShadows = ShadowUtils.EmptyShadowmapParamsDependOnBakedShadows(stripShadowsOffVariants, shadowsEnabled) && AnyAdditionalLightHasMixedShadows(lightData);
            m_EmptyModeShadowParamsComputed = ShadowUtils.ShouldComputeEmptyShadowmapParams(stripShadowsOffVariants, shadowsEnabled, anyMixedShadows);
            if (!m_EmptyModeShadowParamsComputed)
                return;

            shadowData.isKeywordAdditionalLightShadowsEnabled = m_SetKeywordForEmptyShadowmap;

            // _AdditionalShadowFadeParams
            ShadowUtils.GetScaleAndBiasForLinearDistanceFade(m_MaxShadowDistanceSq, m_CascadeBorder, out float shadowFadeScale, out float shadowFadeBias);
            s_EmptyAdditionalShadowFadeParams = new Vector4(shadowFadeScale, shadowFadeBias, 0, 0);

            var visibleLights = lightData.visibleLights;
            if (m_VisibleLightIndexToAdditionalLightIndex.Length < visibleLights.Length)
            {
                m_VisibleLightIndexToAdditionalLightIndex = new short[visibleLights.Length];
                m_VisibleLightIndexToIsCastingShadows = new bool[visibleLights.Length];
            }

            FillEmptyModeShadowParams(visibleLights, lightData.mainLightIndex, shadowData.supportsSoftShadows,
                m_AdditionalLightIndexToShadowParams, m_VisibleLightIndexToAdditionalLightIndex, m_VisibleLightIndexToIsCastingShadows);
        }

        // Numbers the additional lights like the forward path does: with no shadow slices, the stencil deferred lights
        // and the forward passes after them can share that numbering.
        internal static void FillEmptyModeShadowParams(NativeArray<VisibleLight> visibleLights, int mainLightIndex, bool supportsSoftShadows,
            Vector4[] additionalLightIndexToShadowParams, short[] visibleLightIndexToAdditionalLightIndex, bool[] visibleLightIndexToIsCastingShadows)
        {
            Array.Fill(additionalLightIndexToShadowParams, c_DefaultShadowParams);

            short additionalLightCount = 0;
            for (int visibleLightIndex = 0; visibleLightIndex < visibleLights.Length; ++visibleLightIndex)
            {
                visibleLightIndexToAdditionalLightIndex[visibleLightIndex] = -1;
                visibleLightIndexToIsCastingShadows[visibleLightIndex] = false;

                // Skip main directional light as it is not packed into the shadow atlas
                if (visibleLightIndex == mainLightIndex)
                    continue;

                short additionalLightIndex = additionalLightCount++;
                visibleLightIndexToAdditionalLightIndex[visibleLightIndex] = additionalLightIndex;
                if (additionalLightIndex >= additionalLightIndexToShadowParams.Length)
                    continue;

                Light light = visibleLights[visibleLightIndex].light;
                if (light == null)
                    continue;

                if (light.shadows != LightShadows.None)
                {
                    bool softShadows = supportsSoftShadows && light.shadows == LightShadows.Soft;
                    float lightType = GetLightTypeIdentifierForShadowParams(light.type);
                    additionalLightIndexToShadowParams[additionalLightIndex] = ShadowUtils.GetAdditionalLightShadowParams(light, softShadows, lightType, (int)c_DefaultShadowParams.w);
                }

                visibleLightIndexToIsCastingShadows[visibleLightIndex] = UsesBakedShadows(light);
            }
        }

        /// <summary>
        /// Gets the additional light index from the global visible light index, which is used to index arrays _AdditionalLightsPosition, _AdditionalShadowParams, etc.
        /// </summary>
        /// <param name="visibleLightIndex">The index of the visible light.</param>
        /// <returns>The additional light index.</returns>
        public int GetShadowLightIndexFromLightIndex(int visibleLightIndex)
        {
            return GetShadowLightIndexFromLightIndex(m_VisibleLightIndexToAdditionalLightIndex, m_VisibleLightIndexToIsCastingShadows, visibleLightIndex);
        }

        internal static int GetShadowLightIndexFromLightIndex(UniversalShadowData shadowData, int visibleLightIndex)
        {
            return GetShadowLightIndexFromLightIndex(shadowData.visibleLightIndexToAdditionalLightIndex, shadowData.visibleLightIndexToIsCastingShadows, visibleLightIndex);
        }

        static int GetShadowLightIndexFromLightIndex(short[] visibleLightIndexToAdditionalLightIndex, bool[] visibleLightIndexToIsCastingShadows, int visibleLightIndex)
        {
            if (visibleLightIndexToAdditionalLightIndex == null
                || visibleLightIndex < 0 || visibleLightIndex >= visibleLightIndexToAdditionalLightIndex.Length
                || !visibleLightIndexToIsCastingShadows[visibleLightIndex])
                return -1;

            return visibleLightIndexToAdditionalLightIndex[visibleLightIndex];
        }

        private void Clear()
        {
            m_ShadowSliceToAdditionalLightIndex.Clear();
            m_GlobalShadowSliceIndexToPerLightShadowSliceIndex.Clear();
#if URP_SHADOW_CACHING
            m_ShadowMapCacheView = null;
            m_UsesShadowMapCacheAtlas = false;
            m_GlobalShadowSliceCacheActions.Clear();
            m_GlobalShadowSliceCacheSlices.Clear();
            m_ShadowMapCacheCommits.Clear();
            m_GlobalShadowSliceDrawsDynamicCastersLive.Clear();
            m_GlobalShadowSliceCachesStaticCastersOnly.Clear();
            m_GlobalShadowSliceCacheTiles.Clear();
            m_AnySliceDrawsDynamicCastersLive = false;
#endif
        }

#if URP_SHADOW_CACHING
        private ShadowMapCacheSliceAction GetShadowMapCacheAction(int globalShadowSliceIndex)
        {
            return globalShadowSliceIndex < m_GlobalShadowSliceCacheActions.Count ? m_GlobalShadowSliceCacheActions[globalShadowSliceIndex] : ShadowMapCacheSliceAction.RenderLive;
        }

        private bool OnlyReusesCachedSlices()
        {
            if (m_AnySliceDrawsDynamicCastersLive || m_GlobalShadowSliceCacheActions.Count != m_ShadowSliceToAdditionalLightIndex.Count)
                return false;

            foreach (ShadowMapCacheSliceAction action in m_GlobalShadowSliceCacheActions)
            {
                if (action != ShadowMapCacheSliceAction.Reuse)
                    return false;
            }
            return true;
        }

        private bool CachesStaticCastersOnly(int globalShadowSliceIndex)
        {
            return globalShadowSliceIndex < m_GlobalShadowSliceCachesStaticCastersOnly.Count && m_GlobalShadowSliceCachesStaticCastersOnly[globalShadowSliceIndex];
        }

        private bool DrawsDynamicCastersLive(int globalShadowSliceIndex)
        {
            return globalShadowSliceIndex < m_GlobalShadowSliceDrawsDynamicCastersLive.Count && m_GlobalShadowSliceDrawsDynamicCastersLive[globalShadowSliceIndex];
        }

        private void CommitShadowMapCacheSlices()
        {
            if (!m_UsesShadowMapCacheAtlas)
                return;

            foreach (ShadowMapCacheCommit commit in m_ShadowMapCacheCommits)
            {
                int sliceCount = Math.Min(commit.sliceCount, m_ShadowMapCacheCommitScratch.Length);
                for (int i = 0; i < sliceCount; ++i)
                    m_ShadowMapCacheCommitScratch[i] = m_GlobalShadowSliceCacheSlices[commit.firstGlobalShadowSliceIndex + i];
                m_ShadowMapCacheView.cache.Commit(commit.lightId, m_ShadowMapCacheView.viewInput, new ReadOnlySpan<ShadowMapCacheSlice>(m_ShadowMapCacheCommitScratch, 0, sliceCount));
            }
        }
#endif

        // Binds _AdditionalShadowParams using the visible light numbering, for the passes that still use forward rendering
        // after the deferred lighting.
        internal static void BindAdditionalShadowParamsForForwardRendering(RasterCommandBuffer cmd, UniversalShadowData shadowData)
        {
            GraphicsBuffer constantBuffer = shadowData.extraForwardAdditionalLightShadowsBuffer;
            if (constantBuffer != null)
            {
                cmd.SetGlobalConstantBuffer(constantBuffer, AdditionalShadowsConstantBuffer._AdditionalLightShadowsBufferID, 0, constantBuffer.count * constantBuffer.stride);

                GraphicsBuffer pcssBuffer = shadowData.extraForwardAdditionalLightPCSSBuffer;
                if (pcssBuffer != null)
                    cmd.SetGlobalBuffer(AdditionalShadowsConstantBuffer._AdditionalLightsPCSSData, pcssBuffer);
            }
            else
            {
                if (shadowData.extraForwardAdditionalLightShadowParams != null)
                    cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowParams, shadowData.extraForwardAdditionalLightShadowParams);
                if (shadowData.extraForwardAdditionalLightReceiverNormalBiases != null)
                    cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowReceiverNormalBias, shadowData.extraForwardAdditionalLightReceiverNormalBiases);
                if (shadowData.extraForwardAdditionalLightSoftShadowKernelRadii != null)
                    cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowSoftShadowKernelRadius, shadowData.extraForwardAdditionalLightSoftShadowKernelRadii);
            }
        }

        void SetEmptyModeShadowParams(IBaseCommandBuffer cmd)
        {
            cmd.SetGlobalVector(AdditionalShadowsConstantBuffer._AdditionalShadowFadeParams, s_EmptyAdditionalShadowFadeParams);

            if (m_UsePersistentConstantBuffer && m_AdditionalLightShadowsBuffer != null)
            {
                PackShadowsConstantBuffer(ref m_AdditionalLightShadowsData, m_AdditionalLightShadowsBuffer, null, 0, m_AdditionalLightIndexToShadowParams, null, null);
                cmd.SetGlobalConstantBuffer(m_AdditionalLightShadowsBuffer, AdditionalShadowsConstantBuffer._AdditionalLightShadowsBufferID, 0, m_AdditionalLightShadowsData.sizeInBytes);
            }
            else
            {
                cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowParams, m_AdditionalLightIndexToShadowParams);
            }
        }

        internal static void SetShadowParamsForEmptyShadowmap(IBaseCommandBuffer cmd, GraphicsBuffer emptyShadowsBuffer)
        {
            cmd.SetGlobalVector(AdditionalShadowsConstantBuffer._AdditionalShadowFadeParams, s_EmptyAdditionalShadowFadeParams);

            if (RenderingUtils.usePersistentConstantBuffer && emptyShadowsBuffer != null)
            {
                var bufferSize = emptyShadowsBuffer.count * emptyShadowsBuffer.stride;
                cmd.SetGlobalConstantBuffer(emptyShadowsBuffer, AdditionalShadowsConstantBuffer._AdditionalLightShadowsBufferID, 0, bufferSize);
            }
            else
            {
                cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowParams, s_EmptyAdditionalLightIndexToShadowParams);
            }
        }

        // Binds the default (1x1) shadowmap as the global additional lights shadow texture. Called from the
        // renderer's frame init pass so that a valid texture is always bound, even when this pass doesn't record.
        internal static void SetDefaultShadowmapGlobalTexture(IBaseRenderGraphBuilder builder, TextureHandle defaultShadowTexture)
        {
            builder.SetGlobalTextureAfterPass(defaultShadowTexture, AdditionalShadowsConstantBuffer._AdditionalLightsShadowmapID);
        }

        // Applies the state of the Empty mode (keyword and shadow params).
        // NOTE: Must be called only after Setup() has been called, to ensure m_ShadowPassMode and m_SetKeywordForEmptyShadowmap
        // have been set. For example it's valid to call from within a RenderFunc of a RenderGraph pass.
        // Called from InitRenderGraphFrame; for non-empty modes, the keywords and params are set in the shadow pass itself.
        internal void ApplyEmptyShadowmapGlobals(IBaseCommandBuffer cmd)
        {
            if (m_ShadowPassMode != ShadowPassMode.Empty)
                return;

            if (m_SetKeywordForEmptyShadowmap)
                cmd.EnableKeyword(ShaderGlobalKeywords.AdditionalLightShadows);

            if (m_EmptyModeShadowParamsComputed)
                SetEmptyModeShadowParams(cmd);
            else
                SetShadowParamsForEmptyShadowmap(cmd, m_EmptyAdditionalLightShadowsBuffer);

            if (m_AdditionalLightPCSSBuffer != null)
                cmd.SetGlobalBuffer(AdditionalShadowsConstantBuffer._AdditionalLightsPCSSData, m_AdditionalLightPCSSBuffer);
        }

        internal void UpdateGlobalShaderVariables(GlobalShaderVariablesUploader vars, bool supportsSoftShadows)
        {
            if (m_ShadowPassMode == ShadowPassMode.Empty)
                return;

            // The offsets and size only feed the soft shadow filters.
            if (supportsSoftShadows)
            {
                // Must use the pass render target size rather than shadowData.additionalLightsShadowmapWidth/Height:
                // Setup() trims the atlas down to the slices actually used, so the configured resolution no longer
                // matches the allocated texture. Same source as the descriptor, mirroring MainLightShadowCasterPass.
                Vector2 invShadowAtlasSize = new Vector2(1.0f / m_RenderTargetWidth, 1.0f / m_RenderTargetHeight);
                Vector2 invHalfShadowAtlasSize = invShadowAtlasSize * 0.5f;

                vars._AdditionalShadowOffset0 = new Vector4(-invHalfShadowAtlasSize.x, -invHalfShadowAtlasSize.y,
                    invHalfShadowAtlasSize.x, -invHalfShadowAtlasSize.y);
                vars._AdditionalShadowOffset1 = new Vector4(-invHalfShadowAtlasSize.x, invHalfShadowAtlasSize.y,
                    invHalfShadowAtlasSize.x, invHalfShadowAtlasSize.y);
                vars._AdditionalShadowmapSize = new Vector4(invShadowAtlasSize.x, invShadowAtlasSize.y,
                    m_RenderTargetWidth, m_RenderTargetHeight);
            }
        }

        private void RenderAdditionalShadowmapAtlas(RasterCommandBuffer cmd, ref PassData data)
        {
            NativeArray<VisibleLight> visibleLights = data.lightData.visibleLights;

            bool additionalLightHasSoftShadows = false;

            using (new ProfilingScope(cmd, URPProfilingSamplers.AdditionalLightsShadow))
            {
                bool anyShadowSliceRenderer = false;
                int shadowSlicesCount = m_ShadowSliceToAdditionalLightIndex.Count;
                if (shadowSlicesCount > 0)
                    cmd.SetKeyword(ShaderGlobalKeywords.CastingPunctualLightShadow, true);

                Vector4 lastShadowBias = new Vector4(-10f, -10f, -10f, -10f);
                ShadowCasterSliceVariables globalSliceVariables = default;
                if (data.useShadowCasterSliceBuffer)
                    ShadowUtils.ReserveShadowCasterSlices(ref m_ShadowCasterSlices, ref m_ShadowCasterSliceBuffer, shadowSlicesCount, "Additional Lights Shadow Caster Slices");

                for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < shadowSlicesCount; ++globalShadowSliceIndex)
                {
                    int additionalLightIndex = m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex];

                    // we do the shadow strength check here again here because we might have zero strength for non-shadow-casting lights.
                    // In that case we need the shadow data buffer but we can skip rendering them to shadowmap.
                    if (   ShadowUtils.FastApproximately(m_AdditionalLightIndexToShadowParams[additionalLightIndex].x, 0.0f)
                        || ShadowUtils.FastApproximately(m_AdditionalLightIndexToShadowParams[additionalLightIndex].w, -1.0f))
                        continue;

                    int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[additionalLightIndex];
                    ref VisibleLight shadowLight = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                    ShadowSliceData shadowSliceData = m_AdditionalLightsShadowSlices[globalShadowSliceIndex];
#if URP_SHADOW_CACHING
                    if (GetShadowMapCacheAction(globalShadowSliceIndex) == ShadowMapCacheSliceAction.Reuse)
                    {
                        additionalLightHasSoftShadows |= shadowLight.light.shadows == LightShadows.Soft;
                        anyShadowSliceRenderer = true;
                        continue;
                    }

                    if (DrawsDynamicCastersLive(globalShadowSliceIndex))
                    {
                        RectInt cacheTile = m_GlobalShadowSliceCacheTiles[globalShadowSliceIndex];
                        shadowSliceData.offsetX = cacheTile.x;
                        shadowSliceData.offsetY = cacheTile.y;
                        shadowSliceData.resolution = cacheTile.width;
                    }

                    if (m_UsesShadowMapCacheAtlas)
                    {
                        cmd.SetViewport(new Rect(shadowSliceData.offsetX, shadowSliceData.offsetY, shadowSliceData.resolution, shadowSliceData.resolution));
                        cmd.ClearRenderTarget(RTClearFlags.Depth, Color.black, 1.0f, 0);
                    }

                    if (!data.shadowRendererListsHdl[globalShadowSliceIndex].IsValid())
                    {
                        additionalLightHasSoftShadows |= shadowLight.light.shadows == LightShadows.Soft;
                        anyShadowSliceRenderer = true;
                        continue;
                    }
#endif
                    Vector4 shadowBias = ShadowUtils.GetShadowBias(ref shadowLight, visibleLightIndex, data.shadowData, shadowSliceData.projectionMatrix, shadowSliceData.resolution);

                    // Update the bias when rendering the first slice or when the bias has changed
                    if (globalShadowSliceIndex == 0 || !ShadowUtils.FastApproximately(shadowBias, lastShadowBias))
                    {
                        ShadowUtils.SetShadowBias(cmd, shadowBias);
                        lastShadowBias = shadowBias;
                    }

                    // Update light position
                    Vector3 lightPosition = shadowLight.localToWorldMatrix.GetColumn(3);
                    ShadowUtils.SetLightPosition(cmd, lightPosition);

                    // Note: _LightDirection is not updated for additional lights.
                    // For Directional lights, _LightDirection is used when applying shadow Normal Bias.
                    // For Spot lights and Point lights _LightPosition is used to compute the actual light direction because it is different at each shadow caster geometry vertex.

                    float slopeScaleDepthBias = ShadowUtils.GetSlopeScaleDepthBias(ref shadowLight, data.shadowData, visibleLightIndex, shadowSliceData.resolution);
                    ref ShadowCasterSliceVariables sliceVariables = ref data.useShadowCasterSliceBuffer ? ref m_ShadowCasterSlices.GetRef(globalShadowSliceIndex) : ref globalSliceVariables;
                    ShadowUtils.GetShadowCasterSliceVariables(data.cameraPosition, data.orthoParams, in shadowSliceData.viewMatrix, in shadowSliceData.projectionMatrix, shadowLight.localToWorldMatrix, shadowBias, false, out sliceVariables);
                    ShadowUtils.BindOrSetShadowCasterSlice(cmd, m_ShadowCasterSliceBuffer, in m_ShadowCasterSlices, globalShadowSliceIndex, in sliceVariables);
                    RendererList shadowRendererList = data.shadowRendererListsHdl[globalShadowSliceIndex];
                    ShadowUtils.RenderShadowSlice(cmd, ref shadowSliceData, ref shadowRendererList, slopeScaleDepthBias, useDepthClamp: false);
#if URP_SHADOW_CACHING
                    m_ShadowMapCacheView?.RecordDrawnSlice();
#endif
                    additionalLightHasSoftShadows |= shadowLight.light.shadows == LightShadows.Soft;
                    anyShadowSliceRenderer = true;
                }

                ShadowUtils.UploadAndUnbindShadowCasterSlices(cmd, m_ShadowCasterSliceBuffer, ref m_ShadowCasterSlices);

#if URP_SHADOW_CACHING
                CommitShadowMapCacheSlices();
#endif

                // We share soft shadow settings for main light and additional lights to save keywords.
                // So we check here if pipeline supports soft shadows and either main light or any additional light has soft shadows
                // to enable the keyword.
                // TODO: In PC and Consoles we can upload shadow data per light and branch on shader. That will be more likely way faster.
                bool mainLightHasSoftShadows = data.shadowData.supportsMainLightShadows &&
                                               data.lightData.mainLightIndex != -1 &&
                                               visibleLights[data.lightData.mainLightIndex].light.shadows == LightShadows.Soft;

                SetShadowGlobalKeywordsAndConstants(cmd, ref data, additionalLightHasSoftShadows, anyShadowSliceRenderer, mainLightHasSoftShadows);
            }
        }

        private void SetShadowGlobalKeywordsAndConstants(RasterCommandBuffer cmd, ref PassData data, bool additionalLightHasSoftShadows, bool anyShadowSliceRenderer, bool mainLightHasSoftShadows)
        {
            // If the OFF variant has been stripped, the additional light shadows keyword must always be enabled
            bool hasOffVariant = !data.stripShadowsOffVariants;
            data.shadowData.isKeywordAdditionalLightShadowsEnabled = !hasOffVariant || anyShadowSliceRenderer;
            cmd.SetKeyword(ShaderGlobalKeywords.AdditionalLightShadows, data.shadowData.isKeywordAdditionalLightShadowsEnabled);

            bool softShadows = data.shadowData.supportsSoftShadows && (mainLightHasSoftShadows || additionalLightHasSoftShadows);
            data.shadowData.isKeywordSoftShadowsEnabled = softShadows;
            data.shadowData.isAdditionalLightsPCSSEnabled = m_AnyAdditionalLightPCSS && anyShadowSliceRenderer;
            data.shadowData.isAdditionalLightsSoftShadowKernelRadiusEnabled = m_AnyAdditionalLightSoftShadowKernelRadius && anyShadowSliceRenderer && UsesSoftShadowKernelRadius(data.shadowData);
            ShadowUtils.SetSoftShadowQualityShaderKeywords(cmd, data.shadowData);

            if (anyShadowSliceRenderer)
                SetupAdditionalLightsShadowReceiverConstants(cmd, ref data);
        }

        private static int GetReceiverNormalBiasVectorCount(int lightCount) => CoreUtils.DivRoundUp(lightCount, k_ReceiverNormalBiasesPerVector);

        private static int GetSoftShadowKernelRadiusVectorCount(int lightCount) => CoreUtils.DivRoundUp(lightCount, k_SoftShadowKernelRadiiPerVector);

        // Fills a graphics buffer with the data corresponding to the CBUFFER(AdditionalLightShadows) layout.
        private void PackShadowsConstantBuffer(ref PersistentConstantBufferData data, GraphicsBuffer buffer, Matrix4x4[] worldToShadowMatrices, int shadowSliceCount, Vector4[] shadowParams, Vector4[] receiverNormalBiases, Vector4[] softShadowKernelRadii)
        {
            int worldToShadowOffset = m_MaxVisibleAdditionalLights * k_WorldToShadowChannel;
            int shadowParamsOffset = m_MaxVisibleAdditionalLights * k_ShadowParamsChannel;

            // Only the slices of this frame: the shaders only read the matrices of the slices the shadow params point to.
            if (worldToShadowMatrices != null)
            {
                int matrixCount = Math.Min(shadowSliceCount, Math.Min(worldToShadowMatrices.Length, m_MaxVisibleAdditionalLights));
                data.Write(worldToShadowOffset, worldToShadowMatrices, matrixCount);
            }

            if (shadowParams != null)
                data.Write(shadowParamsOffset, shadowParams, Math.Min(shadowParams.Length, m_MaxVisibleAdditionalLights));

            if (receiverNormalBiases != null)
            {
                int receiverNormalBiasCount = Math.Min(receiverNormalBiases.Length, GetReceiverNormalBiasVectorCount(m_MaxVisibleAdditionalLights));
                data.Write(m_ReceiverNormalBiasOffset, receiverNormalBiases, receiverNormalBiasCount);
            }

            if (softShadowKernelRadii != null)
            {
                int softShadowKernelRadiusCount = Math.Min(softShadowKernelRadii.Length, GetSoftShadowKernelRadiusVectorCount(m_MaxVisibleAdditionalLights));
                data.Write(m_SoftShadowKernelRadiusOffset, softShadowKernelRadii, softShadowKernelRadiusCount);
            }

            data.Upload(buffer);
        }

        // Fills a graphics buffer with the data corresponding to the _AdditionalLightsPCSSData layout.
        private void PackPCSSBuffer(GraphicsBuffer buffer, Vector4[] pcssParams, Vector4[] pcssZParams)
        {
            m_AdditionalLightPCSSScratch.GetSubArray(m_MaxVisibleAdditionalLights * k_PCSSParamsChannel, m_MaxVisibleAdditionalLights).CopyFrom(pcssParams);
            m_AdditionalLightPCSSScratch.GetSubArray(m_MaxVisibleAdditionalLights * k_PCSSZParamsChannel, m_MaxVisibleAdditionalLights).CopyFrom(pcssZParams);
            m_AdditionalLightPCSSScratch.GetSubArray(m_MaxVisibleAdditionalLights * k_PCSSAtlasChannel, m_MaxVisibleAdditionalLights).CopyFrom(m_AdditionalLightShadowSliceIndexToPCSSAtlas);

            buffer.SetData(m_AdditionalLightPCSSScratch);
        }

        // Set constant buffer data that will be used during the lighting/shadowing pass
        private void SetupAdditionalLightsShadowReceiverConstants(RasterCommandBuffer cmd, ref PassData data)
        {
            bool useReceiverNormalBias = data.shadowData.normalBiasMode == ShadowNormalBiasMode.Receiver;
            if (useReceiverNormalBias)
            {
                // No clear here, the shader only reads the bias of lights with a shadow slice this frame, and this fills all of them
                FillAdditionalLightReceiverNormalBiases(data.lightData.visibleLights, data.lightData.mainLightIndex, data.shadowData,
                    m_AdditionalLightIndexToShadowParams, m_AdditionalLightIndexToVisibleLightIndex, m_AdditionalLightsShadowSlices,
                    m_AdditionalLightReceiverNormalBiases, m_NeedExtraForwardShadowParamsCopy ? m_ExtraForwardAdditionalLightReceiverNormalBiases : null);
                m_ReceiverNormalBiasesCleared = false;
            }
            else if (!m_ReceiverNormalBiasesCleared)
            {
                Array.Clear(m_AdditionalLightReceiverNormalBiases, 0, m_AdditionalLightReceiverNormalBiases.Length);
                if (m_ExtraForwardAdditionalLightReceiverNormalBiases != null)
                    Array.Clear(m_ExtraForwardAdditionalLightReceiverNormalBiases, 0, m_ExtraForwardAdditionalLightReceiverNormalBiases.Length);
                m_ReceiverNormalBiasesCleared = true;
            }

            bool useSoftShadowKernelRadius = data.shadowData.isAdditionalLightsSoftShadowKernelRadiusEnabled;
            if (useSoftShadowKernelRadius)
            {
                // No clear here, the shader only reads the kernel radius of lights with a shadow slice this frame, and this fills all of them
                FillAdditionalLightSoftShadowKernelRadii(data.lightData.mainLightIndex, data.shadowData.additionalLightsSoftShadowKernelRadiusPercent,
                    m_AdditionalLightIndexToShadowParams, m_AdditionalLightIndexToVisibleLightIndex, m_AdditionalLightsShadowSlices,
                    m_AdditionalLightSoftShadowKernelRadii, m_NeedExtraForwardShadowParamsCopy ? m_ExtraForwardAdditionalLightSoftShadowKernelRadii : null);
            }

            ShadowUtils.GetScaleAndBiasForLinearDistanceFade(m_MaxShadowDistanceSq, m_CascadeBorder, out float shadowFadeScale, out float shadowFadeBias);
            cmd.SetGlobalVector(AdditionalShadowsConstantBuffer._AdditionalShadowFadeParams, new Vector4(shadowFadeScale, shadowFadeBias, m_PCSSTemporalFrameIndex, 0));

            if (data.usePersistentConstantBuffer)
            {
                if (m_AdditionalLightShadowsBuffer != null)
                {
                    int shadowSliceCount = m_ShadowSliceToAdditionalLightIndex.Count;
                    PackShadowsConstantBuffer(ref m_AdditionalLightShadowsData, m_AdditionalLightShadowsBuffer, m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix, shadowSliceCount, m_AdditionalLightIndexToShadowParams, m_AdditionalLightReceiverNormalBiases, useSoftShadowKernelRadius ? m_AdditionalLightSoftShadowKernelRadii : null);
                    cmd.SetGlobalConstantBuffer(m_AdditionalLightShadowsBuffer, AdditionalShadowsConstantBuffer._AdditionalLightShadowsBufferID, 0, m_AdditionalLightShadowsData.sizeInBytes);

                    if (m_AnyAdditionalLightPCSS)
                        PackPCSSBuffer(m_AdditionalLightPCSSBuffer, m_AdditionalLightIndexToPCSSParams, m_AdditionalLightIndexToPCSSZParams);

                    // Bound even without a PCSS light, because the PCSS variants still reference it
                    if (m_AdditionalLightPCSSBuffer != null)
                        cmd.SetGlobalBuffer(AdditionalShadowsConstantBuffer._AdditionalLightsPCSSData, m_AdditionalLightPCSSBuffer);

                    if (m_NeedExtraForwardShadowParamsCopy && m_ExtraForwardAdditionalLightShadowsBuffer != null)
                    {
                        // Will be bound later in the frame, in BindAdditionalShadowParamsForForwardRendering
                        PackShadowsConstantBuffer(ref m_ExtraForwardAdditionalLightShadowsData, m_ExtraForwardAdditionalLightShadowsBuffer, m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix, shadowSliceCount, m_ExtraForwardAdditionalLightIndexToShadowParams, m_ExtraForwardAdditionalLightReceiverNormalBiases, useSoftShadowKernelRadius ? m_ExtraForwardAdditionalLightSoftShadowKernelRadii : null);
                        if (m_AnyAdditionalLightPCSS)
                            PackPCSSBuffer(m_ExtraForwardAdditionalLightPCSSBuffer, m_ExtraForwardAdditionalLightIndexToPCSSParams, m_ExtraForwardAdditionalLightIndexToPCSSZParams);
                    }
                }
            }
            else
            {
                cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowParams, m_AdditionalLightIndexToShadowParams);
                cmd.SetGlobalMatrixArray(AdditionalShadowsConstantBuffer._AdditionalLightsWorldToShadow, m_AdditionalLightShadowSliceIndexTo_WorldShadowMatrix);
                if (useReceiverNormalBias || !s_ReceiverNormalBiasGlobalCleared)
                {
                    cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowReceiverNormalBias, m_AdditionalLightReceiverNormalBiases);
                    s_ReceiverNormalBiasGlobalCleared = !useReceiverNormalBias;
                }
                if (useSoftShadowKernelRadius)
                    cmd.SetGlobalVectorArray(AdditionalShadowsConstantBuffer._AdditionalShadowSoftShadowKernelRadius, m_AdditionalLightSoftShadowKernelRadii);
            }
        }

        private static void FillAdditionalLightReceiverNormalBiases(NativeArray<VisibleLight> visibleLights, int mainLightIndex, UniversalShadowData shadowData,
            Vector4[] additionalLightIndexToShadowParams, short[] additionalLightIndexToVisibleLightIndex, ShadowSliceData[] shadowSlices,
            Vector4[] receiverNormalBiases, Vector4[] extraForwardReceiverNormalBiases)
        {
            for (int additionalLightIndex = 0; additionalLightIndex < additionalLightIndexToShadowParams.Length; ++additionalLightIndex)
            {
                Vector4 shadowParams = additionalLightIndexToShadowParams[additionalLightIndex];
                if (ShadowUtils.FastApproximately(shadowParams.x, 0.0f) || ShadowUtils.FastApproximately(shadowParams.w, -1.0f))
                    continue;

                ShadowSliceData firstSliceData = shadowSlices[(int)shadowParams.w];
                int visibleLightIndex = additionalLightIndexToVisibleLightIndex[additionalLightIndex];
                ref VisibleLight shadowLight = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                float receiverNormalBias = ShadowUtils.GetReceiverNormalBias(ref shadowLight, visibleLightIndex, shadowData, firstSliceData.projectionMatrix, firstSliceData.resolution);
                receiverNormalBiases[additionalLightIndex >> 2][additionalLightIndex & 3] = receiverNormalBias;

                int forwardLightIndex = mainLightIndex >= 0 && mainLightIndex < visibleLightIndex ? visibleLightIndex - 1 : visibleLightIndex;
                if (extraForwardReceiverNormalBiases != null && forwardLightIndex < extraForwardReceiverNormalBiases.Length * k_ReceiverNormalBiasesPerVector)
                    extraForwardReceiverNormalBiases[forwardLightIndex >> 2][forwardLightIndex & 3] = receiverNormalBias;
            }
        }

        static bool UsesSoftShadowKernelRadius(UniversalShadowData shadowData)
        {
            return shadowData.supportsSoftShadows && shadowData.additionalLightsSoftShadowKernelRadiusPercent > 0.0f;
        }

        internal static void FillAdditionalLightSoftShadowKernelRadii(int mainLightIndex, float softShadowKernelRadiusPercent,
            Vector4[] additionalLightIndexToShadowParams, short[] additionalLightIndexToVisibleLightIndex, ShadowSliceData[] shadowSlices,
            Vector4[] softShadowKernelRadii, Vector4[] extraForwardSoftShadowKernelRadii)
        {
            for (int additionalLightIndex = 0; additionalLightIndex < additionalLightIndexToShadowParams.Length; ++additionalLightIndex)
            {
                Vector4 shadowParams = additionalLightIndexToShadowParams[additionalLightIndex];
                if (ShadowUtils.FastApproximately(shadowParams.x, 0.0f) || ShadowUtils.FastApproximately(shadowParams.w, -1.0f))
                    continue;

                // Hard shadow and PCSS don't use Kernel Radius.
                float softShadowKernelRadius = 0.0f;
                if (shadowParams.y > 0.0f && !ShadowUtils.FastApproximately(shadowParams.y, ShadowUtils.k_SoftShadowQualityPCSS))
                {
                    ShadowSliceData firstSliceData = shadowSlices[(int)shadowParams.w];
                    softShadowKernelRadius = ShadowUtils.GetSoftShadowKernelRadiusFromPercent(softShadowKernelRadiusPercent, firstSliceData.resolution);
                }
                softShadowKernelRadii[additionalLightIndex >> 2][additionalLightIndex & 3] = softShadowKernelRadius;

                int visibleLightIndex = additionalLightIndexToVisibleLightIndex[additionalLightIndex];
                int forwardLightIndex = mainLightIndex >= 0 && mainLightIndex < visibleLightIndex ? visibleLightIndex - 1 : visibleLightIndex;
                if (extraForwardSoftShadowKernelRadii != null && forwardLightIndex < extraForwardSoftShadowKernelRadii.Length * k_SoftShadowKernelRadiiPerVector)
                    extraForwardSoftShadowKernelRadii[forwardLightIndex >> 2][forwardLightIndex & 3] = softShadowKernelRadius;
            }
        }

        private void InitPassData(ref PassData passData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData)
        {
            passData.pass = this;

            passData.cameraPosition = cameraData.worldSpaceCameraPos;
            passData.orthoParams = cameraData.GetOrthoParams();
            passData.lightData = lightData;
            passData.shadowData = shadowData;
            passData.stripShadowsOffVariants = cameraData.renderer.stripShadowsOffVariants;

            passData.mode = m_ShadowPassMode;
            passData.usePersistentConstantBuffer = m_UsePersistentConstantBuffer;
            passData.useShadowCasterSliceBuffer = m_UseShadowCasterSliceBuffer;
        }

        private void InitRendererLists(ref CullingResults cullResults, ref PassData passData, RenderGraph renderGraph)
        {
            Debug.Assert(m_ShadowPassMode == ShadowPassMode.DrawGeometry, "Renderer lists should only be used in DrawGeometry mode.");

            for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
            {
#if URP_SHADOW_CACHING
                if (GetShadowMapCacheAction(globalShadowSliceIndex) == ShadowMapCacheSliceAction.Reuse)
                {
                    passData.shadowRendererListsHdl[globalShadowSliceIndex] = default;
                    continue;
                }
#endif
                int additionalLightIndex = m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex];
                int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[additionalLightIndex];
#if URP_SHADOW_CACHING
                if (!cullResults.GetShadowCasterBounds(visibleLightIndex, out Bounds _))
                {
                    passData.shadowRendererListsHdl[globalShadowSliceIndex] = default;
                    continue;
                }
#endif

                ShadowDrawingSettings settings = new (cullResults, visibleLightIndex) {
                    useRenderingLayerMaskTest = UniversalRenderPipeline.asset.useRenderingLayers,
                    sortShadowcastersByRenderQueue = GraphicsFormatUtility.IsStencilFormat(shadowmapDepthStencilFormat),
                };
#if URP_SHADOW_CACHING
                if (CachesStaticCastersOnly(globalShadowSliceIndex))
                    settings.objectsFilter = ShadowObjectsFilter.StaticOnly;
#endif
                passData.shadowRendererListsHdl[globalShadowSliceIndex] = renderGraph.CreateShadowRendererList(ref settings);
            }
        }

        // Re-broadcasts the additional light shadow keywords/constants from persisted state without
        // rendering geometry. Used by the cached pass that reuses a previously rendered atlas.
        void SetAdditionalShadowGlobals(RasterCommandBuffer cmd, ref PassData data)
        {
            NativeArray<VisibleLight> visibleLights = data.lightData.visibleLights;

            bool additionalLightHasSoftShadows = false;
            bool anyShadowSliceRenderer = false;
            for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
            {
                int additionalLightIndex = m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex];
                int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[additionalLightIndex];
                ref VisibleLight shadowLight = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                additionalLightHasSoftShadows |= shadowLight.light.shadows == LightShadows.Soft;
                anyShadowSliceRenderer = true;
            }

            // We share soft shadow settings for main light and additional lights to save keywords.
            bool mainLightHasSoftShadows = data.shadowData.supportsMainLightShadows &&
                                           data.lightData.mainLightIndex != -1 &&
                                           visibleLights[data.lightData.mainLightIndex].light.shadows == LightShadows.Soft;

            SetShadowGlobalKeywordsAndConstants(cmd, ref data, additionalLightHasSoftShadows, anyShadowSliceRenderer, mainLightHasSoftShadows);
        }

        // Allocates the shadow atlas for the frame. When shadow map caching is active, a persistent RTHandle is imported
        // so the texture can survive the RenderGraph frame - otherwise a transient RenderGraph texture is created.
        TextureHandle GetOrCreateAdditionalShadowsTextureHandle(RenderGraph renderGraph, UniversalShadowData shadowData)
        {
#if URP_SHADOW_CACHING
            if (m_UsesShadowMapCacheAtlas)
                return m_ShadowMapCacheView.cache.atlas.Import(renderGraph);
#endif
            if (shadowData.shadowMapCachingEnabled)
            {
                RenderingUtils.ReAllocateHandleIfNeeded(ref m_AdditionalLightsShadowmapHandle,
                               m_AdditionalLightShadowDescriptor,
                               ShadowUtils.m_ForceShadowPointSampling ? FilterMode.Point : FilterMode.Bilinear,
                               TextureWrapMode.Repeat, 1, 0, k_AdditionalLightShadowMapTextureName);

                ImportResourceParams importParams = new ImportResourceParams();
                importParams.clearOnFirstUse = !shadowData.useCachedShadowMap;
                importParams.clearColor = Color.black;
                importParams.discardOnLastUse = shadowData.useCachedShadowMap;
                return renderGraph.ImportTexture(m_AdditionalLightsShadowmapHandle, importParams);
            }

            return UniversalRenderer.CreateRenderGraphTexture(
                renderGraph, m_AdditionalLightShadowDescriptor, k_AdditionalLightShadowMapTextureName, true,
                ShadowUtils.m_ForceShadowPointSampling ? FilterMode.Point : FilterMode.Bilinear);
        }

        // Standard RecordRenderGraph override. Must be preceded by a call to Setup(), which decides the ShadowPassMode
        // for the pass. The pass is recorded for the DrawGeometry and ReuseCachedAtlas modes, while the Empty mode is
        // handled by the renderer's frame init pass (see ApplyEmptyShadowmapGlobals) to avoid recording a pass that
        // only sets globals. The shadow texture is always exposed through UniversalResourceData, so downstream
        // passes always see a valid handle.
        /// <inheritdoc/>
        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();
            UniversalShadowData shadowData = frameData.Get<UniversalShadowData>();
            var resourceData = frameData.Get<UniversalResourceData>();

            if (m_ShadowPassMode == ShadowPassMode.Empty)
            {
                resourceData.additionalShadowsTexture = renderGraph.defaultResources.defaultShadowTexture;
                return;
            }

            bool drawsGeometry = m_ShadowPassMode == ShadowPassMode.DrawGeometry;

            // Allocate the shadow texture and expose it through resourceData so downstream passes can
            // reference it even before this pass executes.
            resourceData.additionalShadowsTexture = GetOrCreateAdditionalShadowsTextureHandle(renderGraph, shadowData);

            string passLabel = drawsGeometry ? passName : s_SetKeywordsSampler.name;
            ProfilingSampler sampler = drawsGeometry ? profilingSampler : s_SetKeywordsSampler;

            using (var builder = renderGraph.AddRasterRenderPass<PassData>(passLabel, out var passData, sampler))
            {
                InitPassData(ref passData, cameraData, lightData, shadowData);

                if (m_ShadowPassMode == ShadowPassMode.DrawGeometry)
                {
                    InitRendererLists(ref renderingData.cullResults, ref passData, renderGraph);
                    for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
                    {
#if URP_SHADOW_CACHING
                        if (!passData.shadowRendererListsHdl[globalShadowSliceIndex].IsValid())
                            continue;
#endif
                        builder.UseRendererList(passData.shadowRendererListsHdl[globalShadowSliceIndex]);
                    }
                    builder.SetRenderAttachmentDepth(resourceData.additionalShadowsTexture, AccessFlags.ReadWrite);
#if URP_SHADOW_CACHING
                    if (m_UsesShadowMapCacheAtlas)
                        m_ShadowMapCacheView.RecordAtlasRenderTargetBind();
#endif
                }

                builder.AllowGlobalStateModification(true);
                builder.SetGlobalTextureAfterPass(resourceData.additionalShadowsTexture, AdditionalShadowsConstantBuffer._AdditionalLightsShadowmapID);
                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                {
                    RasterCommandBuffer cmd = context.cmd;
                    switch (data.mode)
                    {
                        case ShadowPassMode.DrawGeometry:
                            data.pass.RenderAdditionalShadowmapAtlas(cmd, ref data);
                            break;
                        case ShadowPassMode.ReuseCachedAtlas:
                            data.pass.SetAdditionalShadowGlobals(cmd, ref data);
                            break;
                        default:
                            Debug.Assert(false, $"Unhandled {nameof(ShadowPassMode)}: {data.mode}");
                            break;
                    }
                });
            }
#if URP_SHADOW_CACHING
            if (drawsGeometry && m_UsesShadowMapCacheAtlas && m_AnySliceDrawsDynamicCastersLive)
                RecordDynamicShadowCasterPasses(renderGraph, renderingData, cameraData, lightData, shadowData, resourceData.additionalShadowsTexture);
#endif
        }

#if URP_SHADOW_CACHING
        const string k_CachedStaticShadowCopyName = "_AdditionalLightsCachedStaticShadowCopy";

        private void RecordDynamicShadowCasterPasses(RenderGraph renderGraph, UniversalRenderingData renderingData, UniversalCameraData cameraData, UniversalLightData lightData, UniversalShadowData shadowData, TextureHandle shadowMapCacheAtlas)
        {
            int atlasSize = m_ShadowMapCacheView.cache.atlas.size;
            var copyDescriptor = new RenderTextureDescriptor(atlasSize, atlasSize, GraphicsFormat.None, shadowmapDepthStencilFormat, 0);
            TextureHandle cachedStaticShadowCopy = UniversalRenderer.CreateRenderGraphTexture(renderGraph, copyDescriptor, k_CachedStaticShadowCopyName, false);

            using (var builder = renderGraph.AddUnsafePass<PassData>(s_CopyCachedStaticShadowsSampler.name, out var passData, s_CopyCachedStaticShadowsSampler))
            {
                InitPassData(ref passData, cameraData, lightData, shadowData);
                passData.shadowMapCacheAtlas = shadowMapCacheAtlas;
                passData.cachedStaticShadowCopy = cachedStaticShadowCopy;
                builder.UseTexture(shadowMapCacheAtlas, AccessFlags.Read);
                builder.UseTexture(cachedStaticShadowCopy, AccessFlags.WriteAll);
                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext context) => data.pass.CopyCachedStaticShadows(context.cmd, data));
            }

            using (var builder = renderGraph.AddUnsafePass<PassData>(s_DrawDynamicShadowCastersSampler.name, out var passData, s_DrawDynamicShadowCastersSampler))
            {
                InitPassData(ref passData, cameraData, lightData, shadowData);
                passData.shadowMapCacheAtlas = shadowMapCacheAtlas;
                passData.cachedStaticShadowCopy = cachedStaticShadowCopy;
                for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
                {
                    if (!DrawsDynamicCastersLive(globalShadowSliceIndex))
                        continue;

                    int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex]];
                    if (!renderingData.cullResults.GetShadowCasterBounds(visibleLightIndex, out Bounds _))
                    {
                        passData.shadowRendererListsHdl[globalShadowSliceIndex] = default;
                        continue;
                    }

                    ShadowDrawingSettings settings = new (renderingData.cullResults, visibleLightIndex) {
                        useRenderingLayerMaskTest = UniversalRenderPipeline.asset.useRenderingLayers,
                        sortShadowcastersByRenderQueue = GraphicsFormatUtility.IsStencilFormat(shadowmapDepthStencilFormat),
                        objectsFilter = ShadowObjectsFilter.DynamicOnly,
                    };
                    passData.shadowRendererListsHdl[globalShadowSliceIndex] = renderGraph.CreateShadowRendererList(ref settings);
                    builder.UseRendererList(passData.shadowRendererListsHdl[globalShadowSliceIndex]);
                }
                builder.UseTexture(cachedStaticShadowCopy, AccessFlags.Read);
                builder.UseTexture(shadowMapCacheAtlas, AccessFlags.ReadWrite);
                m_ShadowMapCacheView.RecordAtlasRenderTargetBind();
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext context) => data.pass.DrawDynamicShadowCasters(context.cmd, data));
            }
        }

        private bool IsShadowSliceRendered(int globalShadowSliceIndex)
        {
            Vector4 shadowParams = m_AdditionalLightIndexToShadowParams[m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex]];
            return !ShadowUtils.FastApproximately(shadowParams.x, 0.0f) && !ShadowUtils.FastApproximately(shadowParams.w, -1.0f);
        }

        private static Vector4 GetTileScaleBias(RectInt tile, int textureSize)
        {
            float oneOverTextureSize = 1.0f / textureSize;
            return new Vector4(tile.width * oneOverTextureSize, tile.height * oneOverTextureSize, tile.x * oneOverTextureSize, tile.y * oneOverTextureSize);
        }

        private void CopyCachedStaticShadows(UnsafeCommandBuffer cmd, PassData data)
        {
            CommandBuffer nativeCmd = CommandBufferHelpers.GetNativeCommandBuffer(cmd);
            RenderTexture shadowMapCacheAtlas = ((RTHandle)data.shadowMapCacheAtlas).rt;
            cmd.SetRenderTarget(data.cachedStaticShadowCopy);
            for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
            {
                if (!DrawsDynamicCastersLive(globalShadowSliceIndex) || !IsShadowSliceRendered(globalShadowSliceIndex))
                    continue;

                RectInt cacheTile = m_GlobalShadowSliceCacheTiles[globalShadowSliceIndex];
                cmd.SetViewport(new Rect(cacheTile.x, cacheTile.y, cacheTile.width, cacheTile.height));
                Blitter.BlitColorAndDepth(nativeCmd, Texture2D.blackTexture, shadowMapCacheAtlas, GetTileScaleBias(cacheTile, shadowMapCacheAtlas.width), 0.0f, true);
            }
        }

        private void DrawDynamicShadowCasters(UnsafeCommandBuffer cmd, PassData data)
        {
            CommandBuffer nativeCmd = CommandBufferHelpers.GetNativeCommandBuffer(cmd);
            RasterCommandBuffer rasterCmd = CommandBufferHelpers.GetRasterCommandBuffer(nativeCmd);
            RenderTexture cachedStaticShadowCopy = ((RTHandle)data.cachedStaticShadowCopy).rt;
            NativeArray<VisibleLight> visibleLights = data.lightData.visibleLights;

            cmd.SetRenderTarget(data.shadowMapCacheAtlas);
            rasterCmd.SetKeyword(ShaderGlobalKeywords.CastingPunctualLightShadow, true);
            ShadowCasterSliceVariables globalSliceVariables = default;
            if (data.useShadowCasterSliceBuffer)
                ShadowUtils.ReserveShadowCasterSlices(ref m_DynamicShadowCasterSlices, ref m_DynamicShadowCasterSliceBuffer, m_ShadowSliceToAdditionalLightIndex.Count, "Additional Lights Dynamic Shadow Caster Slices");

            for (int globalShadowSliceIndex = 0; globalShadowSliceIndex < m_ShadowSliceToAdditionalLightIndex.Count; ++globalShadowSliceIndex)
            {
                if (!DrawsDynamicCastersLive(globalShadowSliceIndex) || !IsShadowSliceRendered(globalShadowSliceIndex))
                    continue;

                int visibleLightIndex = m_AdditionalLightIndexToVisibleLightIndex[m_ShadowSliceToAdditionalLightIndex[globalShadowSliceIndex]];
                ref VisibleLight shadowLight = ref visibleLights.UnsafeElementAt(visibleLightIndex);
                ShadowSliceData shadowSliceData = m_AdditionalLightsShadowSlices[globalShadowSliceIndex];

                cmd.SetViewport(new Rect(shadowSliceData.offsetX, shadowSliceData.offsetY, shadowSliceData.resolution, shadowSliceData.resolution));
                Blitter.BlitColorAndDepth(nativeCmd, Texture2D.blackTexture, cachedStaticShadowCopy, GetTileScaleBias(m_GlobalShadowSliceCacheTiles[globalShadowSliceIndex], cachedStaticShadowCopy.width), 0.0f, true);

                if (!data.shadowRendererListsHdl[globalShadowSliceIndex].IsValid())
                    continue;

                Vector4 shadowBias = ShadowUtils.GetShadowBias(ref shadowLight, visibleLightIndex, data.shadowData, shadowSliceData.projectionMatrix, shadowSliceData.resolution);
                ShadowUtils.SetShadowBias(rasterCmd, shadowBias);
                ShadowUtils.SetLightPosition(rasterCmd, shadowLight.localToWorldMatrix.GetColumn(3));
                float slopeScaleDepthBias = ShadowUtils.GetSlopeScaleDepthBias(ref shadowLight, data.shadowData, visibleLightIndex);
                ref ShadowCasterSliceVariables sliceVariables = ref data.useShadowCasterSliceBuffer ? ref m_DynamicShadowCasterSlices.GetRef(globalShadowSliceIndex) : ref globalSliceVariables;
                ShadowUtils.GetShadowCasterSliceVariables(data.cameraPosition, data.orthoParams, in shadowSliceData.viewMatrix, in shadowSliceData.projectionMatrix, shadowLight.localToWorldMatrix, shadowBias, false, out sliceVariables);
                ShadowUtils.BindOrSetShadowCasterSlice(rasterCmd, m_DynamicShadowCasterSliceBuffer, in m_DynamicShadowCasterSlices, globalShadowSliceIndex, in sliceVariables);
                RendererList dynamicShadowRendererList = data.shadowRendererListsHdl[globalShadowSliceIndex];
                ShadowUtils.RenderShadowSlice(rasterCmd, ref shadowSliceData, ref dynamicShadowRendererList, slopeScaleDepthBias, useDepthClamp: false);
                m_ShadowMapCacheView?.RecordDrawnSlice();
            }

            ShadowUtils.UploadAndUnbindShadowCasterSlices(rasterCmd, m_DynamicShadowCasterSliceBuffer, ref m_DynamicShadowCasterSlices);
        }
#endif
    }
}
