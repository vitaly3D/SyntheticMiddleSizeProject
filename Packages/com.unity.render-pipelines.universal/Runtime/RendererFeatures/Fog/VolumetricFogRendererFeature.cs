#if VOLUMETRIC_FOG

using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Renderer feature that drives URP's volumetric fog.
    /// </summary>
    [SupportedOnRenderer(typeof(UniversalRendererData))]
    [DisallowMultipleRendererFeature("Volumetric Fog")]
    [Tooltip("Renders volumetric fog by voxelizing the global fog and Fog Volumes, ray-marching lit volume slices, and compositing the result.")]
    public sealed class VolumetricFogRendererFeature : ScriptableRendererFeature
    {
        // IDs used by more than one pass live here. Single-callsite IDs are declared
        // in a private ShaderIDs class on the pass that uses them.
        internal static class ShaderIDs
        {
            public static readonly int _CameraDepthTexture = Shader.PropertyToID("_CameraDepthTexture");
            public static readonly int _CameraNearPlane = Shader.PropertyToID("_CameraNearPlane");
            public static readonly int _CameraPositionWS = Shader.PropertyToID("_CameraPositionWS");
            public static readonly int _DepthDecodingParams = Shader.PropertyToID("_DepthDecodingParams");
            public static readonly int _DepthEncodingParams = Shader.PropertyToID("_DepthEncodingParams");
            public static readonly int _Anisotropy = Shader.PropertyToID("_Anisotropy");
            public static readonly int _MaxZMaskTexture = Shader.PropertyToID("_MaxZMaskTexture");
            public static readonly int _FogColumns = Shader.PropertyToID("_FogColumns");
            public static readonly int _FogColumnCoordToViewDirWS = Shader.PropertyToID("_FogColumnCoordToViewDirWS");
            public static readonly int _DensitySamples = Shader.PropertyToID("_DensitySamples");
            public static readonly int _DensityVoxelized = Shader.PropertyToID("_DensityVoxelized");
            public static readonly int _FogDensityMode = Shader.PropertyToID("_FogDensityMode");
            public static readonly int _FogVoxelized = Shader.PropertyToID("_FogVoxelized");
            public static readonly int _NumDensitySamples = Shader.PropertyToID("_NumDensitySamples");
            public static readonly int _FogColumnNumKnots = Shader.PropertyToID("_FogColumnNumKnots");
            public static readonly int _FogColumnRcpNumKnots = Shader.PropertyToID("_FogColumnRcpNumKnots");
            public static readonly int _FogDensityTexture = Shader.PropertyToID("_FogDensityTexture");
            public static readonly int _FogColumnGridSize = Shader.PropertyToID("_FogColumnGridSize");
            public static readonly int _FogDensity = Shader.PropertyToID("_FogDensity");
            public static readonly int _FogAmbientMultiplier = Shader.PropertyToID("_FogAmbientMultiplier");
            public static readonly int _FogBaseHeight = Shader.PropertyToID("_FogBaseHeight");
            public static readonly int _FogExponents = Shader.PropertyToID("_FogExponents");
            public static readonly int _ZBufferParams = Shader.PropertyToID("_ZBufferParams");

            public static readonly int _LocalLightParams = Shader.PropertyToID("_LocalLightParams");
            public static readonly int _NumLocalTaps = Shader.PropertyToID("_NumLocalTaps");
            public static readonly int _LocalTapMaxLights = Shader.PropertyToID("_LocalTapMaxLights");
            public static readonly int _LocalTapMaxTaps = Shader.PropertyToID("_LocalTapMaxTaps");
            public static readonly int AdditionalLights = Shader.PropertyToID("AdditionalLights");
            public static readonly int urp_TileBuffer = Shader.PropertyToID("urp_TileBuffer");
            public static readonly int urp_Tiles = Shader.PropertyToID("urp_Tiles");
            public static readonly int _SliceZBins = Shader.PropertyToID("_SliceZBins");
            public static readonly int _FPParams0 = Shader.PropertyToID("_FPParams0");
            public static readonly int _FPParams1 = Shader.PropertyToID("_FPParams1");
            public static readonly int _FPParams2 = Shader.PropertyToID("_FPParams2");
        }

        VolumetricFogGlobalsPass m_GlobalsPass;
        GenerateMinMaxZPass m_MinMaxZPass;
        VoxelizeGlobalFogPass m_VoxelizeGlobalFogPass;
        MainShadowMomentsPass m_MainShadowMomentsPass;
        AdditionalShadowMomentsPass m_AdditionalShadowMomentsPass;
        SliceZBinsPass m_SliceZBinsPass;
        LocalLightTapsPass m_LocalLightTapsPass;
        VoxelizeFogVolumesPass m_VoxelizeFogVolumesPass;
        VolumetricLightingPass m_LightingPass;
        ApplyVolumetricFogPass m_ApplyPass;
        ScreenSpaceMultipleScatteringPass m_SSMSPass;
        GraphicsBuffer m_ZeroLightCookiesCB;
        static bool s_LoggedUnsupportedWarning;

        public override void Create()
        {
            if (!GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out _))
                return;

            bool supported = SystemInfo.supportsComputeShaders &&
                SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.LoadStore) &&
                SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormatUsage.LoadStore) &&
                SystemInfo.IsFormatSupported(GraphicsFormat.R32_UInt, GraphicsFormatUsage.LoadStore) &&
                SystemInfo.IsFormatSupported(GraphicsFormat.R16G16B16A16_SFloat, GraphicsFormatUsage.LoadStore);
            if (!supported)
            {
                if (!s_LoggedUnsupportedWarning)
                {
                    Debug.LogWarning("Volumetric Fog is not supported on the current platform because it requires compute shaders and random-write access to its texture formats. Volumetric Fog is disabled.");
                    s_LoggedUnsupportedWarning = true;
                }
                Dispose(true);
                return;
            }

            // Tear down any passes from a previous call
            Dispose(true);

            {
                int maxLights = UniversalRenderPipeline.maxVisibleAdditionalLights;
                int lightCookiesVec4s = maxLights * 6 + CoreUtils.DivRoundUp(maxLights, 32);
                m_ZeroLightCookiesCB = new GraphicsBuffer(GraphicsBuffer.Target.Constant, lightCookiesVec4s, 16);
                m_ZeroLightCookiesCB.SetData(new Vector4[lightCookiesVec4s]);
            }

            m_GlobalsPass = new VolumetricFogGlobalsPass { renderPassEvent = RenderPassEvent.BeforeRenderingShadows };
            m_MinMaxZPass = new GenerateMinMaxZPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_VoxelizeGlobalFogPass = new VoxelizeGlobalFogPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_MainShadowMomentsPass = new MainShadowMomentsPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_AdditionalShadowMomentsPass = new AdditionalShadowMomentsPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_SliceZBinsPass = new SliceZBinsPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_LocalLightTapsPass = new LocalLightTapsPass(m_ZeroLightCookiesCB) { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_VoxelizeFogVolumesPass = new VoxelizeFogVolumesPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_LightingPass = new VolumetricLightingPass() { renderPassEvent = RenderPassEvent.AfterRenderingSkybox };
            m_ApplyPass = new ApplyVolumetricFogPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox + 1 };
            m_SSMSPass = new ScreenSpaceMultipleScatteringPass { renderPassEvent = RenderPassEvent.AfterRenderingSkybox + 1 };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (m_GlobalsPass == null)
                return;

            var fog = VolumeManager.instance.stack.GetComponent<FogVolumeComponent>();

            if (fog == null || !fog.volumetricFogEnabled.value || renderingData.cameraData.camera.orthographic ||
                renderingData.cameraData.renderType == CameraRenderType.Overlay || renderingData.cameraData.isPreviewCamera ||
                !CoreUtils.IsSceneViewFogEnabled(renderingData.cameraData.camera) ||
                CoreUtils.IsSceneLightingDisabled(renderingData.cameraData.camera) ||
                renderingData.cameraData.renderer.DebugHandler?.IsVolumetricFogAllowed == false)
                return;

            m_MinMaxZPass.ConfigureInput(ScriptableRenderPassInput.Depth);
            m_ApplyPass.ConfigureInput(ScriptableRenderPassInput.Depth);

            renderer.EnqueuePass(m_GlobalsPass);
            renderer.EnqueuePass(m_MinMaxZPass);
            if (VolumetricFogFrameData.k_ShadowMomentsFormat != GraphicsFormat.None)
            {
                renderer.EnqueuePass(m_MainShadowMomentsPass);
                renderer.EnqueuePass(m_AdditionalShadowMomentsPass);
            }
            renderer.EnqueuePass(m_SliceZBinsPass);
            renderer.EnqueuePass(m_VoxelizeGlobalFogPass);
            renderer.EnqueuePass(m_VoxelizeFogVolumesPass);
            renderer.EnqueuePass(m_LocalLightTapsPass);
            renderer.EnqueuePass(m_LightingPass);
            renderer.EnqueuePass(m_ApplyPass);
            renderer.EnqueuePass(m_SSMSPass);
        }

        protected override void Dispose(bool disposing)
        {
            if (m_GlobalsPass == null)
                return;

            m_VoxelizeGlobalFogPass.Dispose();
            m_LightingPass.Dispose();
            m_ApplyPass.Dispose();
            m_SSMSPass.Dispose();
            m_ZeroLightCookiesCB.Dispose();

            m_GlobalsPass = null;
            m_MinMaxZPass = null;
            m_VoxelizeGlobalFogPass = null;
            m_MainShadowMomentsPass = null;
            m_AdditionalShadowMomentsPass = null;
            m_SliceZBinsPass = null;
            m_LocalLightTapsPass = null;
            m_VoxelizeFogVolumesPass = null;
            m_LightingPass = null;
            m_ApplyPass = null;
            m_SSMSPass = null;
            m_ZeroLightCookiesCB = null;
        }
    }
}

#endif
