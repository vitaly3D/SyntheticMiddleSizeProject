using System.Diagnostics;
using UnityEngine.Assertions;
using UnityEngine.Rendering.Universal.Internal;
using System;

#if UNITY_EDITOR
using UnityEditor.Rendering;
using ShaderKeywordFilter = UnityEditor.ShaderKeywordFilter;
#endif

namespace UnityEngine.Rendering.Universal
{
    internal enum DecalSurfaceData
    {
        [Tooltip("Decals will affect only base color and emission.")]
        Albedo,
        [Tooltip("Decals will affect only base color, normal and emission.")]
        AlbedoNormal,
        [Tooltip("Decals will affect base color, normal, metallic, ambient occlusion, smoothness and emission.")]
        AlbedoNormalMAOS,
    }

    internal enum DecalTechnique
    {
        Invalid,
        DBuffer,
        ScreenSpace,
        GBuffer,
    }

    internal enum DecalTechniqueOption
    {
        [Tooltip("Automatically selects technique based on build platform.")]
        Automatic,
        [Tooltip("Renders decals into DBuffer and then applied during opaque rendering. Requires DepthNormal prepass which makes not viable solution for the tile based renderers common on mobile.")]
        [InspectorName("DBuffer")]
        DBuffer,
        [Tooltip("Renders decals after opaque objects with normal reconstructed from depth. The decals are simply rendered as mesh on top of opaque ones, as result does not support blending per single surface data (etc. normal blending only).")]
        ScreenSpace,
        [Tooltip("Renders decals after opaque objects with normal reconstructed from depth, keeping the camera targets in on-chip tile memory (DX12/Vulkan only). Normal Blend is always Low. This technique is required when the renderer uses Tile-Only Mode.")]
        [InspectorName("Screen Space On-tile")]
        ScreenSpaceOnTile,
    }

    [System.Serializable]
    internal class DBufferSettings
    {
        public DecalSurfaceData surfaceData = DecalSurfaceData.AlbedoNormalMAOS;
    }

    internal enum DecalNormalBlend
    {
        [Tooltip("Low quality of normal reconstruction (Uses 1 sample).")]
        Low,
        [Tooltip("Medium quality of normal reconstruction (Uses 5 samples).")]
        Medium,
        [Tooltip("High quality of normal reconstruction (Uses 9 samples).")]
        High,
    }

    [System.Serializable]
    internal class DecalScreenSpaceSettings
    {
        public DecalNormalBlend normalBlend = DecalNormalBlend.Low;
    }

    [System.Serializable]
    internal class DecalSettings
    {
        public DecalTechniqueOption technique = DecalTechniqueOption.Automatic;
        public float maxDrawDistance = 1000f;
#if UNITY_EDITOR
        [ShaderKeywordFilter.ApplyRulesIfNotGraphicsAPI(GraphicsDeviceType.OpenGLES3, GraphicsDeviceType.OpenGLCore)]
        // Also keep the off variant: Screen Space On-tile ignores Decal Layers with the Forward rendering paths, even when enabled. Scriptable stripping removes it otherwise.
        [ShaderKeywordFilter.SelectIf(true, overridePriority: true, keywordNames: new string[] { "", ShaderKeywordStrings.DecalLayers })]
#endif
        public bool decalLayers = false;
        public DBufferSettings dBufferSettings;
        public DecalScreenSpaceSettings screenSpaceSettings;
    }

    internal class SharedDecalEntityManager : System.IDisposable
    {
        private DecalEntityManager m_DecalEntityManager;
        private int m_ReferenceCounter;

        public DecalEntityManager Get()
        {
            if (m_DecalEntityManager == null)
            {
                Assert.AreEqual(m_ReferenceCounter, 0);

                m_DecalEntityManager = new DecalEntityManager();

                #pragma warning disable CS0618 // Type or member is obsolete
                var decalProjectors = GameObject.FindObjectsByType<DecalProjector>(FindObjectsSortMode.InstanceID);
#pragma warning restore CS0618 // Type or member is obsolete
                foreach (var decalProjector in decalProjectors)
                {
                    if (!decalProjector.isActiveAndEnabled || m_DecalEntityManager.IsValid(decalProjector.decalEntity))
                        continue;
                    decalProjector.decalEntity = m_DecalEntityManager.CreateDecalEntity(decalProjector);
                }

                DecalProjector.onDecalAdd += OnDecalAdd;
                DecalProjector.onDecalRemove += OnDecalRemove;
                DecalProjector.onDecalPropertyChange += OnDecalPropertyChange;
                DecalProjector.onDecalMaterialChange += OnDecalMaterialChange;
                DecalProjector.onAllDecalPropertyChange += OnAllDecalPropertyChange;
#if UNITY_EDITOR
                RenderPipelineEditorUtility.onRenderingLayerCountChanged += OnAllDecalPropertyChange;
#endif
            }

            m_ReferenceCounter++;

            return m_DecalEntityManager;
        }

        public void Release(DecalEntityManager decalEntityManager)
        {
            if (m_ReferenceCounter == 0)
                return;

            m_ReferenceCounter--;

            if (m_ReferenceCounter == 0)
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            m_DecalEntityManager?.Dispose();
            m_DecalEntityManager = null;
            m_ReferenceCounter = 0;

            DecalProjector.onDecalAdd -= OnDecalAdd;
            DecalProjector.onDecalRemove -= OnDecalRemove;
            DecalProjector.onDecalPropertyChange -= OnDecalPropertyChange;
            DecalProjector.onDecalMaterialChange -= OnDecalMaterialChange;
            DecalProjector.onAllDecalPropertyChange -= OnAllDecalPropertyChange;
#if UNITY_EDITOR
            RenderPipelineEditorUtility.onRenderingLayerCountChanged -= OnAllDecalPropertyChange;
#endif
        }

        private void OnDecalAdd(DecalProjector decalProjector)
        {
            if (!m_DecalEntityManager.IsValid(decalProjector.decalEntity))
                decalProjector.decalEntity = m_DecalEntityManager.CreateDecalEntity(decalProjector);
        }

        private void OnDecalRemove(DecalProjector decalProjector)
        {
            m_DecalEntityManager.DestroyDecalEntity(decalProjector.decalEntity);
        }

        private void OnDecalPropertyChange(DecalProjector decalProjector)
        {
            if (m_DecalEntityManager.IsValid(decalProjector.decalEntity))
                m_DecalEntityManager.UpdateDecalEntityData(decalProjector.decalEntity, decalProjector);
        }

        private void OnAllDecalPropertyChange()
        {
            m_DecalEntityManager.UpdateAllDecalEntitiesData();
        }

        private void OnDecalMaterialChange(DecalProjector decalProjector)
        {
            // Decal will end up in new chunk after material change
            OnDecalRemove(decalProjector);
            OnDecalAdd(decalProjector);
        }
    }

    /// <summary>
    /// The class for the decal renderer feature.
    /// </summary>
    [SupportedOnRenderer(typeof(UniversalRendererData))]
    [DisallowMultipleRendererFeature("Decal")]
    [Tooltip("With this Renderer Feature, Unity can project specific Materials (decals) onto other objects in the Scene.")]
    [URPHelpURL("urp/renderer-feature-decal")]
    [Icon("Packages/com.unity.render-pipelines.core/Editor/Icons/Processed/DecalProjector Icon.asset")]
    public partial class DecalRendererFeature : ScriptableRendererFeature
    {
        private static SharedDecalEntityManager sharedDecalEntityManager = new SharedDecalEntityManager();

        [SerializeField]
        private DecalSettings m_Settings = new DecalSettings();

        private DecalTechnique m_Technique = DecalTechnique.Invalid;
        private DBufferSettings m_DBufferSettings;
        private DecalScreenSpaceSettings m_ScreenSpaceSettings;
        private bool m_RecreateSystems;

        private bool m_NoDepthInputAttachmentLogged;

        private DecalPreviewPass m_DecalPreviewPass;

        // Entities
        private DecalEntityManager m_DecalEntityManager;
        private DecalUpdateCachedSystem m_DecalUpdateCachedSystem;
        private DecalUpdateCullingGroupSystem m_DecalUpdateCullingGroupSystem;
        private DecalUpdateCulledSystem m_DecalUpdateCulledSystem;
        private DecalCreateDrawCallSystem m_DecalCreateDrawCallSystem;
        // Indexed by DecalTechnique, because each error system draws for a single technique.
        private DecalDrawErrorSystem[] m_DrawErrorSystems = new DecalDrawErrorSystem[4];

        // DBuffer
        private DBufferCopyDepthPass m_CopyDepthPass;
        private DBufferRenderPass m_DBufferRenderPass;
        private DecalForwardEmissivePass m_ForwardEmissivePass;
        private DecalDrawDBufferSystem m_DecalDrawDBufferSystem;
        private DecalDrawFowardEmissiveSystem m_DecalDrawForwardEmissiveSystem;
        private Material m_DBufferClearMaterial;

        // Screen Space
        private DecalScreenSpaceRenderPass m_ScreenSpaceDecalRenderPass;
        private DecalDrawScreenSpaceSystem m_DecalDrawScreenSpaceSystem;
        private DecalSkipCulledSystem m_DecalSkipCulledSystem;

        // GBuffer
        private DecalGBufferRenderPass m_GBufferRenderPass;
        private DecalDrawGBufferSystem m_DrawGBufferSystem;

        // Internal / Constants
        internal ref DecalSettings settings => ref m_Settings;
        internal bool intermediateRendering => m_Technique == DecalTechnique.DBuffer;
        // Screen Space On-tile only supports Decal Layers with the Deferred rendering paths, where the rendering layers are a GBuffer input attachment.
        // With the Forward rendering paths, the rendering layers texture would need to leave tile memory.
        internal bool RequiresDecalLayers(bool tileOnlyMode, bool isDeferred) => m_Settings.decalLayers && (isDeferred || GetTechniqueOption(tileOnlyMode) != DecalTechniqueOption.ScreenSpaceOnTile);
        // Screen Space On-tile reads depth as an input attachment instead of sampling the depth texture.
        internal bool UsesDepthInputAttachment(bool tileOnlyMode) => GetTechniqueOption(tileOnlyMode) == DecalTechniqueOption.ScreenSpaceOnTile;
        internal static bool isGLDevice => SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore;

        /// <inheritdoc />
        public override void Create()
        {
            m_DecalPreviewPass = new DecalPreviewPass();
            m_RecreateSystems = true;
            m_NoDepthInputAttachmentLogged = false;
        }

        internal override bool RequireRenderingLayers(bool isDeferred, bool needsGBufferAccurateNormals, bool tileOnlyMode, out RenderingLayerUtils.Event atEvent, out RenderingLayerUtils.MaskSize maskSize)
        {
            // In some cases the desired technique is wanted, even if not supported.
            // For example when building the player, so the variant can be included
            bool checkForInvalidTechniques = Application.isPlaying;

            var technique = GetTechnique(isDeferred, needsGBufferAccurateNormals, tileOnlyMode, checkForInvalidTechniques);
            atEvent = technique == DecalTechnique.DBuffer ? RenderingLayerUtils.Event.DepthNormalPrePass : RenderingLayerUtils.Event.Opaque;
            maskSize = RenderingLayerUtils.MaskSize.Bits8;
            return RequiresDecalLayers(tileOnlyMode, isDeferred);
        }

        internal DBufferSettings GetDBufferSettings()
        {
            if (m_Settings.technique == DecalTechniqueOption.Automatic)
            {
                return new DBufferSettings() { surfaceData = DecalSurfaceData.AlbedoNormalMAOS };
            }
            else
            {
                return m_Settings.dBufferSettings;
            }
        }

        // Tile-Only Mode on the renderer requires the Screen Space On-tile technique, regardless of the selected option.
        internal DecalTechniqueOption GetTechniqueOption(bool tileOnlyMode)
        {
            return tileOnlyMode ? DecalTechniqueOption.ScreenSpaceOnTile : m_Settings.technique;
        }

        internal DecalScreenSpaceSettings GetScreenSpaceSettings(bool tileOnlyMode)
        {
            var technique = GetTechniqueOption(tileOnlyMode);
            if (technique == DecalTechniqueOption.Automatic || technique == DecalTechniqueOption.ScreenSpaceOnTile)
            {
                return new DecalScreenSpaceSettings()
                {
                    normalBlend = DecalNormalBlend.Low,
                };
            }
            else
            {
                return m_Settings.screenSpaceSettings;
            }
        }

        internal DecalTechnique GetTechnique(ScriptableRendererData renderer)
        {
            var universalRenderer = renderer as UniversalRendererData;
            if (universalRenderer == null)
            {
                Debug.LogError("Only universal renderer supports Decal renderer feature.");
                return DecalTechnique.Invalid;
            }

            bool isDeferred = universalRenderer.renderingMode == RenderingMode.Deferred;
            isDeferred |= universalRenderer.renderingMode == RenderingMode.DeferredPlus;
            return GetTechnique(isDeferred, universalRenderer.accurateGbufferNormals, universalRenderer.tileOnlyMode);
        }

        internal DecalTechnique GetTechnique(ScriptableRenderer renderer)
        {
            var universalRenderer = renderer as UniversalRenderer;
            if (universalRenderer == null)
            {
                Debug.LogError("Only universal renderer supports Decal renderer feature.");
                return DecalTechnique.Invalid;
            }

            return GetTechnique(universalRenderer.usesDeferredLighting, universalRenderer.accurateGbufferNormals, universalRenderer.useTileOnlyMode);
        }

        internal DecalTechnique GetTechnique(bool isDeferred, bool needsGBufferAccurateNormals, bool tileOnlyMode, bool checkForInvalidTechniques = true)
        {
            DecalTechnique technique = DecalTechnique.Invalid;
            switch (GetTechniqueOption(tileOnlyMode))
            {
                case DecalTechniqueOption.Automatic:
                    if (isGLDevice)
                        technique = isDeferred ? DecalTechnique.GBuffer : DecalTechnique.ScreenSpace;
                    else if (IsAutomaticDBuffer() || isDeferred && needsGBufferAccurateNormals)
                        technique = DecalTechnique.DBuffer;
                    else if (isDeferred)
                        technique = DecalTechnique.GBuffer;
                    else
                        technique = DecalTechnique.ScreenSpace;
                    break;
                // With the Deferred rendering paths, Screen Space On-tile uses the GBuffer technique, which also stays on-tile.
                case DecalTechniqueOption.ScreenSpace:
                case DecalTechniqueOption.ScreenSpaceOnTile:
                    if (isDeferred)
                        technique = DecalTechnique.GBuffer;
                    else
                        technique = DecalTechnique.ScreenSpace;
                    break;
                case DecalTechniqueOption.DBuffer:
                    technique = DecalTechnique.DBuffer;
                    break;
            }

            // In some cases the desired technique is wanted, even if not supported.
            // For example when building the player, so the variant can be included
            if (!checkForInvalidTechniques)
                return technique;

            // Check if the technique is valid
            if (technique == DecalTechnique.DBuffer && isGLDevice)
            {
                #if !UNITY_INCLUDE_TESTS
                Debug.LogError("Decal DBuffer technique is not supported with OpenGL.");
                #endif
                return DecalTechnique.Invalid;
            }

            bool mrt4 = SystemInfo.supportedRenderTargetCount >= 4;
            if (technique == DecalTechnique.DBuffer && !mrt4)
            {
                #if !UNITY_INCLUDE_TESTS
                Debug.LogError("Decal DBuffer technique requires MRT4 support.");
                #endif
                return DecalTechnique.Invalid;
            }

            if (technique == DecalTechnique.GBuffer && !mrt4)
            {
                #if !UNITY_INCLUDE_TESTS
                Debug.LogError("Decal useGBuffer option requires MRT4 support.");
                #endif
                return DecalTechnique.Invalid;
            }

            return technique;
        }

        private bool IsAutomaticDBuffer()
        {
            // As WebGL uses gles here we should not use DBuffer
#if UNITY_EDITOR
            if (UnityEditor.EditorUserBuildSettings.selectedBuildTargetGroup == UnityEditor.BuildTargetGroup.WebGL)
                return false;
#else
            if (Application.platform == RuntimePlatform.WebGLPlayer)
                return false;
#endif
            return !PlatformAutoDetect.isShaderAPIMobileDefined;
        }

        private void ResetSystems()
        {
            m_CopyDepthPass?.Dispose();
            m_CopyDepthPass = null;
            m_DBufferRenderPass = null;
            m_ForwardEmissivePass = null;
            m_DecalDrawDBufferSystem = null;
            m_DecalDrawForwardEmissiveSystem = null;
            CoreUtils.Destroy(m_DBufferClearMaterial);
            m_DBufferClearMaterial = null;

            m_ScreenSpaceDecalRenderPass = null;
            m_DecalDrawScreenSpaceSystem = null;
            m_GBufferRenderPass = null;
            m_DrawGBufferSystem = null;

            m_DecalUpdateCullingGroupSystem = null;
            m_DecalSkipCulledSystem = null;
            Array.Clear(m_DrawErrorSystems, 0, m_DrawErrorSystems.Length);
        }

        private bool RecreateSystemsIfNeeded(ScriptableRenderer renderer, in CameraData cameraData)
        {
            // The actual rendering mode can differ per camera and frame (e.g. Tile-Only Mode with MSAA falls back to the Forward paths),
            // so each technique keeps its own systems, created the first time a camera uses it.
            var technique = GetTechnique(renderer);
            if (technique == DecalTechnique.Invalid)
                return false;

            bool tileOnlyMode = renderer is UniversalRenderer { useTileOnlyMode: true };

            if (m_RecreateSystems)
            {
                ResetSystems();
                m_DBufferSettings = GetDBufferSettings();
                m_ScreenSpaceSettings = GetScreenSpaceSettings(tileOnlyMode);

                if (m_DecalEntityManager == null)
                {
                    m_DecalEntityManager = sharedDecalEntityManager.Get();
                }

                m_DecalUpdateCachedSystem = new DecalUpdateCachedSystem(m_DecalEntityManager);
                m_DecalUpdateCulledSystem = new DecalUpdateCulledSystem(m_DecalEntityManager);
                m_DecalCreateDrawCallSystem = new DecalCreateDrawCallSystem(m_DecalEntityManager, m_Settings.maxDrawDistance);
                m_RecreateSystems = false;
            }

            bool depthInputAttachment = technique == DecalTechnique.ScreenSpace && UsesDepthInputAttachment(tileOnlyMode);
            if (depthInputAttachment && !PlatformAutoDetect.supportsDepthInputAttachment)
            {
                // Sampling the depth texture would leave tile memory, which Tile-Only Mode doesn't allow.
                LogNoDepthInputAttachmentOnce(renderer, tileOnlyMode);
                if (tileOnlyMode)
                    return false;

                depthInputAttachment = false;
            }

            if (!CreateTechniqueSystemsIfNeeded(technique, tileOnlyMode, depthInputAttachment))
                return false;

            // Only switch once the technique's systems exist, so a failed attempt never leaves the callers with missing systems.
            m_Technique = technique;
            return true;
        }

        private void LogNoDepthInputAttachmentOnce(ScriptableRenderer renderer, bool tileOnlyMode)
        {
            if (m_NoDepthInputAttachmentLogged)
                return;

            m_NoDepthInputAttachmentLogged = true;
            string consequence = tileOnlyMode
                ? "Decals don't render while the renderer uses Tile-Only Mode."
                : "Decals sample the depth texture instead, which leaves tile memory.";
            Debug.LogWarningFormat(
                "Decal \"{0}\" on the Universal Renderer \"{1}\" uses Screen Space On-tile, which needs depth as an input attachment (DX12/Vulkan only). This device doesn't support it. {2}",
                name, renderer.name, consequence);
        }

        private bool CreateTechniqueSystemsIfNeeded(DecalTechnique technique, bool tileOnlyMode, bool depthInputAttachment)
        {
            bool decalLayers = RequiresDecalLayers(tileOnlyMode, technique == DecalTechnique.GBuffer);

            switch (technique)
            {
                case DecalTechnique.ScreenSpace:
                    if (m_ScreenSpaceDecalRenderPass == null)
                    {
                        m_DecalDrawScreenSpaceSystem = new DecalDrawScreenSpaceSystem(m_DecalEntityManager);
                        m_ScreenSpaceDecalRenderPass = new DecalScreenSpaceRenderPass(m_ScreenSpaceSettings, null, decalLayers, depthInputAttachment);
                    }
                    m_DecalSkipCulledSystem ??= new DecalSkipCulledSystem(m_DecalEntityManager);
                    break;

                case DecalTechnique.GBuffer:
                    if (m_GBufferRenderPass == null)
                    {
                        m_DrawGBufferSystem = new DecalDrawGBufferSystem(m_DecalEntityManager);
                        m_GBufferRenderPass = new DecalGBufferRenderPass(m_ScreenSpaceSettings, null, decalLayers);
                    }
                    m_DecalSkipCulledSystem ??= new DecalSkipCulledSystem(m_DecalEntityManager);
                    break;

                case DecalTechnique.DBuffer:
                    if (m_DBufferRenderPass == null)
                    {
                        var rendererShaders = GraphicsSettings.GetRenderPipelineSettings<UniversalRendererResources>();
                        if (rendererShaders == null)
                            return false;

                        m_DBufferClearMaterial = CoreUtils.CreateEngineMaterial(rendererShaders.decalDBufferClear);

                        // the RenderPassEvent needs to be RenderPassEvent.AfterRenderingPrePasses + 1, so we are sure that if depth priming is enabled
                        // this copy happens after the primed depth is copied, so the depth texture is available
                        m_CopyDepthPass = new DBufferCopyDepthPass(RenderPassEvent.AfterRenderingPrePasses + 1, rendererShaders.copyDepthPS, false);
                        m_DecalDrawDBufferSystem = new DecalDrawDBufferSystem(m_DecalEntityManager);

                        m_DBufferRenderPass = new DBufferRenderPass(m_DBufferClearMaterial, m_DBufferSettings, m_DecalDrawDBufferSystem, decalLayers);
                        m_DecalDrawForwardEmissiveSystem = new DecalDrawFowardEmissiveSystem(m_DecalEntityManager);
                        m_ForwardEmissivePass = new DecalForwardEmissivePass(m_DecalDrawForwardEmissiveSystem);
                    }
                    m_DecalUpdateCullingGroupSystem ??= new DecalUpdateCullingGroupSystem(m_DecalEntityManager, m_Settings.maxDrawDistance);
                    break;
            }

            m_DrawErrorSystems[(int)technique] ??= new DecalDrawErrorSystem(m_DecalEntityManager, technique);
            return true;
        }

        /// <inheritdoc />
        public override void OnCameraPreCull(ScriptableRenderer renderer, in CameraData cameraData)
        {
            if (cameraData.cameraType == CameraType.Preview)
                return;

            bool isValid = RecreateSystemsIfNeeded(renderer, cameraData);
            if (!isValid)
                return;

            ChangeAdaptivePerformanceDrawDistances();

            m_DecalEntityManager.Update();


            m_DecalUpdateCachedSystem.Execute();

            if (intermediateRendering)
            {
                m_DecalUpdateCullingGroupSystem.Execute(cameraData.camera);
            }
            else
            {
                m_DecalSkipCulledSystem.Execute(cameraData.camera);
                m_DecalCreateDrawCallSystem.Execute();

                if (m_Technique == DecalTechnique.ScreenSpace)
                {
                    m_DecalDrawScreenSpaceSystem.Execute(cameraData);
                }
                else if (m_Technique == DecalTechnique.GBuffer)
                {
                    m_DrawGBufferSystem.Execute(cameraData);
                }
            }

            m_DrawErrorSystems[(int)m_Technique].Execute(cameraData);
        }

        /// <inheritdoc />
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (UniversalRenderer.IsOffscreenDepthTexture(ref renderingData.cameraData))
                return;

            if (renderingData.cameraData.cameraType == CameraType.Preview)
            {
                renderer.EnqueuePass(m_DecalPreviewPass);
                return;
            }

            bool isValid = RecreateSystemsIfNeeded(renderer, renderingData.cameraData);
            if (!isValid)
                return;

            ChangeAdaptivePerformanceDrawDistances();

            if (intermediateRendering)
            {
                m_DecalUpdateCulledSystem.Execute();
                m_DecalCreateDrawCallSystem.Execute();
            }

            switch (m_Technique)
            {
                case DecalTechnique.ScreenSpace:
                    renderer.EnqueuePass(m_ScreenSpaceDecalRenderPass);
                    break;
                case DecalTechnique.GBuffer:
                    m_GBufferRenderPass.Setup(((UniversalRenderer)renderer).deferredLights);
                    renderer.EnqueuePass(m_GBufferRenderPass);
                    break;
                case DecalTechnique.DBuffer:
                    renderer.EnqueuePass(m_CopyDepthPass);
                    renderer.EnqueuePass(m_DBufferRenderPass);
                    renderer.EnqueuePass(m_ForwardEmissivePass);
                    break;
            }
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            ResetSystems();

            if (m_DecalEntityManager != null)
            {
                m_DecalEntityManager = null;
                sharedDecalEntityManager.Release(m_DecalEntityManager);
            }
        }

        [Conditional("ENABLE_ADAPTIVE_PERFORMANCE")]
        private void ChangeAdaptivePerformanceDrawDistances()
        {
#if ENABLE_ADAPTIVE_PERFORMANCE
            if (UniversalRenderPipeline.asset?.useAdaptivePerformance == true)
            {
                if (m_DecalCreateDrawCallSystem != null)
                {
                    m_DecalCreateDrawCallSystem.maxDrawDistance = AdaptivePerformance.AdaptivePerformanceRenderSettings.DecalsDrawDistance;
                }
                if (m_DecalUpdateCullingGroupSystem != null)
                {
                    m_DecalUpdateCullingGroupSystem.boundingDistance = AdaptivePerformance.AdaptivePerformanceRenderSettings.DecalsDrawDistance;
                }
            }
#endif
        }

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticsOnLoad()
        {
            sharedDecalEntityManager?.Dispose();
            sharedDecalEntityManager = new SharedDecalEntityManager();
        }
#endif
    }
}
