#if SCREEN_SPACE_CONTACT_SHADOWS
using System.Collections.Generic;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
    // The number of samples each ray marches: 16, 32, 64 and 128, matching the kernels in ContactShadows.compute.
    internal enum ScreenSpaceContactShadowsQuality
    {
        Low,
        Medium,
        High,
        Ultra,
    }

    internal enum ScreenSpaceContactShadowsStatus
    {
        NotEvaluated,
        Running,
        NoMainLightShadows,
        VolumeInactive,
        XRUnsupported,
        NoDepthTexture,
        KernelsUnavailable,
        VisibilityFormatUnsupported,
        CameraUnsupported,
    }

    internal sealed class ScreenSpaceContactShadows
    {
        const float k_StatusTimeout = 2f;

        readonly Dictionary<Camera, (ScreenSpaceContactShadowsStatus status, float lastRenderTime)> m_CameraStatus = new();
        readonly List<Camera> m_StaleCameras = new();

        internal void ReportStatusIfNeeded(Camera camera, ScreenSpaceContactShadowsStatus status)
        {
            if (camera == null || (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView))
                return;

            if (!m_CameraStatus.ContainsKey(camera))
            {
                // Drop cameras that stopped rendering, so destroyed cameras do not accumulate.
                foreach (var entry in m_CameraStatus)
                {
                    if (entry.Key == null || !IsRecent(entry.Value.lastRenderTime))
                        m_StaleCameras.Add(entry.Key);
                }
                foreach (var stale in m_StaleCameras)
                    m_CameraStatus.Remove(stale);
                m_StaleCameras.Clear();
            }
            m_CameraStatus[camera] = (status, Time.realtimeSinceStartup);
        }

        static bool IsRecent(float time) => time >= 0f && Time.realtimeSinceStartup - time <= k_StatusTimeout;

        static ScreenSpaceContactShadowsStatus GetDebuggerStatus()
        {
            var debuggerStatus = ScreenSpaceContactShadowsStatus.NotEvaluated;
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset asset)
                return debuggerStatus;

            float debuggerStatusTime = -1f;
            foreach (var rendererData in asset.rendererDataList)
            {
                if (rendererData == null)
                    continue;
                foreach (var feature in rendererData.rendererFeatures)
                {
                    if (feature is not ScreenSpaceShadows { contactShadows: { } contactShadows })
                        continue;
                    foreach (var entry in contactShadows.m_CameraStatus)
                    {
                        var (status, lastRenderTime) = entry.Value;
                        if (entry.Key == null || !IsRecent(lastRenderTime))
                            continue;
                        if (status == ScreenSpaceContactShadowsStatus.Running)
                            return ScreenSpaceContactShadowsStatus.Running;
                        if (lastRenderTime > debuggerStatusTime)
                        {
                            debuggerStatus = status;
                            debuggerStatusTime = lastRenderTime;
                        }
                    }
                }
            }
            return debuggerStatus;
        }

        internal static bool isRunning => GetDebuggerStatus() == ScreenSpaceContactShadowsStatus.Running;

        internal static string statusDescription
        {
            get
            {
                var status = GetDebuggerStatus();
                switch (status)
                {
                    case ScreenSpaceContactShadowsStatus.Running:
                        return "Running.";
                    case ScreenSpaceContactShadowsStatus.NotEvaluated:
                        return "Off: no Game or Scene view camera with the Screen Space Shadows renderer feature rendered recently.";
                    case ScreenSpaceContactShadowsStatus.NoMainLightShadows:
                        return "Off: no main light with shadows.";
                    case ScreenSpaceContactShadowsStatus.VolumeInactive:
                        return "Off: the Screen Space Contact Shadows override is disabled or its Opacity is 0.";
                    case ScreenSpaceContactShadowsStatus.XRUnsupported:
                        return "Off: not supported in XR.";
                    case ScreenSpaceContactShadowsStatus.NoDepthTexture:
                        return "Off: the camera has no depth texture.";
                    case ScreenSpaceContactShadowsStatus.KernelsUnavailable:
                        return "Off: compute shaders are not supported, or the contact shadows compute shader is missing or failed to compile.";
                    case ScreenSpaceContactShadowsStatus.VisibilityFormatUnsupported:
                        return "Off: the device cannot write the contact shadows visibility texture format from compute shaders.";
                    default:
                        // CameraUnsupported only applies to preview and reflection cameras, which do not report a status.
                        Debug.Assert(false, $"Unexpected contact shadows status {status}.");
                        return string.Empty;
                }
            }
        }

        static class ShaderIDs
        {
            public static readonly int _ContactShadowsDepthTexture = Shader.PropertyToID("_ContactShadowsDepthTexture");
            public static readonly int _ContactShadowsShadowmapTexture = Shader.PropertyToID("_ContactShadowsShadowmapTexture");
            public static readonly int _ContactShadowsLightCoordinate = Shader.PropertyToID("_ContactShadowsLightCoordinate");
            public static readonly int _ContactShadowsParams = Shader.PropertyToID("_ContactShadowsParams");
            public static readonly int _ContactShadowsScreenSize = Shader.PropertyToID("_ContactShadowsScreenSize");
            public static readonly int _ContactShadowsSkipParams = Shader.PropertyToID("_ContactShadowsSkipParams");
            public static readonly int _ContactShadowsInvProjection = Shader.PropertyToID("_ContactShadowsInvProjection");
            public static readonly int _ContactShadowsShadowFade = Shader.PropertyToID("_ContactShadowsShadowFade");
            public static readonly int _MainLightShadowParams = Shader.PropertyToID("_MainLightShadowParams");
            public static readonly int _ContactShadowsMaxSmallScaleOffset = Shader.PropertyToID("_ContactShadowsMaxSmallScaleOffset");
            public static readonly int _ContactShadowsMaxLargeScaleOffset = Shader.PropertyToID("_ContactShadowsMaxLargeScaleOffset");
            public static readonly int _ContactShadowsOffsetTexture = Shader.PropertyToID("_ContactShadowsOffsetTexture");
            public static readonly int _ContactShadowsOffsetDepthTexture = Shader.PropertyToID("_ContactShadowsOffsetDepthTexture");
            public static readonly int _ContactShadowsFoldedShadowmapTexture = Shader.PropertyToID("_ContactShadowsFoldedShadowmapTexture");
            public static readonly int _ContactShadowsDebugMode = Shader.PropertyToID("_ContactShadowsDebugMode");
            public static readonly int _ContactShadowsDebugRanges = Shader.PropertyToID("_ContactShadowsDebugRanges");
            public static readonly int _ContactShadowsAxis = Shader.PropertyToID("_ContactShadowsAxis");
            public static readonly int _ContactShadowsMajorStart = Shader.PropertyToID("_ContactShadowsMajorStart");
            public static readonly int _ContactShadowsVisibilityTexture = Shader.PropertyToID("_ContactShadowsVisibilityTexture");
            public static readonly int _ContactShadowsFadeParams = Shader.PropertyToID("_ContactShadowsFadeParams");
            public static readonly int _ContactShadowsFoldParams = Shader.PropertyToID("_ContactShadowsFoldParams");
            public static readonly int _ContactShadowsTexelSize = Shader.PropertyToID("_ContactShadowsTexelSize");
            public static readonly int _BlitScaleBias = Shader.PropertyToID("_BlitScaleBias");
            public static readonly int _ScreenSpaceShadowmapTexture = Shader.PropertyToID("_ScreenSpaceShadowmapTexture");
        }

        // Passes of the Screen Space Shadows shader after its resolve pass.
        enum ShaderPasses
        {
            ContactShadowsFold = 1,
            ContactShadowsCompose,
            ContactShadowsDebug,
        }

        const string k_SkipShadowedKeyword = "CONTACT_SHADOWS_SKIP_SHADOWED";
        const string k_SkipShadowedFadedKeyword = "CONTACT_SHADOWS_SKIP_SHADOWED_FADED";
        const string k_BeyondShadowDistanceKeyword = "CONTACT_SHADOWS_BEYOND_SHADOW_DISTANCE";

        static readonly string[] k_KernelNames = { "MarchLow", "MarchMedium", "MarchHigh", "MarchUltra" };

        // Must match the march shader's image type per graphics API. WebGPU can report R8_UNorm LoadStore support while the shader declares float.
        static readonly GraphicsFormat k_VisibilityFormat = SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU
            ? GraphicsFormat.R32_SFloat
            : GraphicsFormat.R8_UNorm;

        static readonly bool s_VisibilityFormatSupported = SystemInfo.IsFormatSupported(k_VisibilityFormat, GraphicsFormatUsage.LoadStore);

        internal static bool isVisibilityFormatSupported => s_VisibilityFormatSupported;

        const int k_DebugModeScreenSpaceShadows = 1;
        const int k_DebugModeContactShadows = 2;
        const int k_DebugModeOffset = 3;
        const int k_DebugModeOffsetDepth = 4;

        internal const string k_OffsetPassName = "ContactShadowOffset";
        static readonly ShaderTagId k_OffsetShaderTagId = new ShaderTagId(k_OffsetPassName);

        class OffsetPassData
        {
            public RendererListHandle rendererList;
            public float maxSmallScaleOffset;
            public float maxLargeScaleOffset;
        }

        class ComposePassData
        {
            public Material material;
            public MaterialPropertyBlock propertyBlock;
            public TextureHandle offsetTexture;
        }

        class DebugPassData
        {
            public Material material;
            public MaterialPropertyBlock propertyBlock;
            public TextureHandle target;
            public TextureHandle visibility;
            public TextureHandle folded;
            public TextureHandle offsetTexture;
            public TextureHandle offsetDepth;
            public int mode;
            public Vector4 debugRanges;
        }

        class MarchPassData
        {
            public ComputeShader shader;
            public int kernel;
            public TextureHandle depthTexture;
            public TextureHandle shadowmapTexture;
            public TextureHandle visibility;
            public Vector4 lightCoordinate;
            public Vector4 marchParams;
            public Vector4 screenSize;
            public Vector4 skipParams;
            public Matrix4x4 invProjection;
            public LocalKeyword skipShadowedKeyword;
            public LocalKeyword skipShadowedFadedKeyword;
            public bool skipShadowed;
            public bool skipShadowedFaded;
            public int sliceCount;
            public readonly int[] sliceAxis = new int[ContactShadowsDispatchPlanner.k_MaxDispatches];
            public readonly int[] sliceMajorStart = new int[ContactShadowsDispatchPlanner.k_MaxDispatches];
            public readonly Vector3Int[] sliceGroups = new Vector3Int[ContactShadowsDispatchPlanner.k_MaxDispatches];
        }

        class FoldPassData
        {
            public Material material;
            public MaterialPropertyBlock propertyBlock;
            public TextureHandle target;
            public TextureHandle resolvedShadowmap;
            public TextureHandle visibility;
            public Vector4 fadeParams;
            public Vector4 foldParams;
            public Vector4 shadowFade;
            public Vector4 texelSize;
            public Matrix4x4 invProjection;
            public bool beyondShadowDistance;
            public Vector4 mainLightShadowParams;
            public LocalKeyword beyondShadowDistanceKeyword;
        }

        class RestorePassData
        {
            public Vector4 mainLightShadowParams;
        }

        // Set by the fold of the camera when it changes the main light shadow parameters, so the restore pass of the
        // same camera puts them back.
        class ContactShadowsFrameData : ContextItem
        {
            public bool restoreMainLightShadowParams;
            public Vector4 mainLightShadowParams;

            public override void Reset()
            {
                restoreMainLightShadowParams = false;
                mainLightShadowParams = default;
            }
        }

        // Puts back the main light shadow parameters after opaques, so later passes that sample the shadow map, such as
        // volumetric fog and transparents, fade it at the shadow distance again.
        internal sealed class RestoreShadowParamsPass : ScriptableRenderPass
        {
            internal RestoreShadowParamsPass()
            {
                profilingSampler = new ProfilingSampler("Restore Main Light Shadow Params");
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                if (!frameData.Contains<ContactShadowsFrameData>())
                    return;
                var restoreData = frameData.Get<ContactShadowsFrameData>();
                if (!restoreData.restoreMainLightShadowParams)
                    return;

                using (var builder = renderGraph.AddUnsafePass<RestorePassData>(passName, out var passData, profilingSampler))
                {
                    passData.mainLightShadowParams = restoreData.mainLightShadowParams;
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (RestorePassData data, UnsafeGraphContext context) =>
                    {
                        context.cmd.SetGlobalVector(ShaderIDs._MainLightShadowParams, data.mainLightShadowParams);
                    });
                }
            }
        }

        readonly MaterialPropertyBlock m_PropertyBlock = new MaterialPropertyBlock();
        readonly ProfilingSampler m_ContactShadowsSampler = new ProfilingSampler("Contact Shadows");
        readonly ProfilingSampler m_MarchSampler = new ProfilingSampler("March Contact Shadows");
        readonly ProfilingSampler m_FoldSampler = new ProfilingSampler("Fold Contact Shadows");
        readonly ProfilingSampler m_OffsetSampler = new ProfilingSampler("Draw Contact Shadow Offsets");
        readonly ProfilingSampler m_ComposeSampler = new ProfilingSampler("Compose Contact Shadow Depth");
        readonly ProfilingSampler m_DebugSampler = new ProfilingSampler("Blit Contact Shadows Debug");

        readonly ComputeShader m_MarchCS;
        readonly LocalKeyword m_BeyondShadowDistanceKeyword;
        readonly int[] m_Kernels = new int[k_KernelNames.Length];
        readonly ContactShadowsDispatchPlanner.DispatchSlice[] m_Slices = new ContactShadowsDispatchPlanner.DispatchSlice[ContactShadowsDispatchPlanner.k_MaxDispatches];
        readonly LocalKeyword m_SkipShadowedKeyword;
        readonly LocalKeyword m_SkipShadowedFadedKeyword;
        readonly RestoreShadowParamsPass m_RestoreShadowParamsPass = new RestoreShadowParamsPass();

        internal ScreenSpaceContactShadows(ComputeShader marchCS, Shader foldShader)
        {
            if (marchCS == null || !TryFindKernels(marchCS, m_Kernels))
                return;

            m_BeyondShadowDistanceKeyword = new LocalKeyword(foldShader, k_BeyondShadowDistanceKeyword);
            m_SkipShadowedKeyword = new LocalKeyword(marchCS, k_SkipShadowedKeyword);
            m_SkipShadowedFadedKeyword = new LocalKeyword(marchCS, k_SkipShadowedFadedKeyword);
            m_MarchCS = marchCS;
        }

        internal bool isValid => m_MarchCS != null;

        internal ScriptableRenderPass restoreShadowParamsPass => m_RestoreShadowParamsPass;

        static Vector2Int GetRenderedSize(in TextureDesc desc)
        {
            Vector4 size = PostProcessUtils.CalcShaderSourceSize(desc.width, desc.height, desc.useDynamicScale);
            return new Vector2Int(Mathf.Min(Mathf.CeilToInt(size.x), desc.width), Mathf.Min(Mathf.CeilToInt(size.y), desc.height));
        }

        // Same values as the main light shadow caster pass sets for receivers when it renders the shadow map.
        static Vector4 GetMainLightShadowParams(ContextContainer frameData, UniversalCameraData cameraData)
        {
            var lightData = frameData.Get<UniversalLightData>();
            var shadowData = frameData.Get<UniversalShadowData>();

            int mainLightIndex = lightData.mainLightIndex;
            Light light = mainLightIndex >= 0 && mainLightIndex < lightData.visibleLights.Length
                ? lightData.visibleLights[mainLightIndex].light
                : null;
            bool softShadows = light != null && light.shadows == LightShadows.Soft && shadowData.supportsSoftShadows;
            ShadowUtils.GetMainLightShadowParams(light, softShadows, out float softShadowsProp, out float shadowStrength);
            if (light != null)
            {
                VisibleLight mainLight = lightData.visibleLights[mainLightIndex];
                light.TryGetComponent(out UniversalAdditionalLightData additionalLightData);
                if (ShadowUtils.IsPCSSEnabled(ref mainLight, additionalLightData, shadowData.supportsSoftShadows, UniversalRenderPipeline.asset))
                    softShadowsProp = ShadowUtils.k_SoftShadowQualityPCSS;
            }
            float maxShadowDistanceSq = cameraData.maxShadowDistance * cameraData.maxShadowDistance;
            ShadowUtils.GetScaleAndBiasForLinearDistanceFade(maxShadowDistanceSq, shadowData.mainLightShadowCascadeBorder, out float fadeScale, out float fadeBias);
            return new Vector4(shadowStrength, softShadowsProp, fadeScale, fadeBias);
        }

        static bool TryFindKernels(ComputeShader shader, int[] kernels)
        {
            if (!SystemInfo.supportsComputeShaders)
                return false;

            // A shader that fails to compile still has its kernels, which then report as unsupported below.
            for (int i = 0; i < k_KernelNames.Length; ++i)
            {
                Debug.Assert(shader.HasKernel(k_KernelNames[i]), $"Kernel {k_KernelNames[i]} is not declared in {shader.name}.");
                kernels[i] = shader.FindKernel(k_KernelNames[i]);
            }

            for (int i = 0; i < kernels.Length; ++i)
            {
                if (!shader.IsSupported(kernels[i]))
                    return false;
            }
            return true;
        }

        TextureHandle RecordContactShadowOffset(RenderGraph renderGraph, ContextContainer frameData, Material material, TextureHandle depthTexture, float maxSmallScaleOffset, float maxLargeScaleOffset, out TextureHandle offsetTexture)
        {
            offsetTexture = TextureHandle.nullHandle;
            var resourceData = frameData.Get<UniversalResourceData>();

            // ZTest Equal needs the prepass depth as an attachment.
            var depthDesc = renderGraph.GetTextureDesc(depthTexture);
            int width = depthDesc.width;
            int height = depthDesc.height;
            bool depthTextureIsDepth = GraphicsFormatUtility.IsDepthFormat(depthDesc.format);
            if (!depthTextureIsDepth && resourceData.isActiveTargetBackBuffer)
                return TextureHandle.nullHandle;
            TextureHandle depthAttachment = depthTextureIsDepth ? depthTexture : resourceData.activeDepthTexture;
            if (!depthAttachment.IsValid())
                return TextureHandle.nullHandle;

            // The offset target is single sample at depth texture resolution, and render graph requires the depth
            // attachment to match it in size and sample count.
            var attachmentDesc = renderGraph.GetTextureDesc(depthAttachment);
            if (attachmentDesc.msaaSamples != MSAASamples.None || attachmentDesc.width != width || attachmentDesc.height != height)
                return TextureHandle.nullHandle;

            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();

            var offsetDesc = new TextureDesc(width, height)
            {
                name = "_ContactShadowsOffsetTexture",
                format = GraphicsFormat.R16_SFloat,
                clearBuffer = true,
                clearColor = Color.clear,
                useDynamicScale = depthDesc.useDynamicScale,
            };
            offsetTexture = renderGraph.CreateTexture(offsetDesc);

            using (var builder = renderGraph.AddRasterRenderPass<OffsetPassData>("Draw Contact Shadow Offsets", out var passData, m_OffsetSampler))
            {
                var drawingSettings = RenderingUtils.CreateDrawingSettings(k_OffsetShaderTagId, renderingData, cameraData, lightData, cameraData.defaultOpaqueSortFlags);
                drawingSettings.perObjectData = PerObjectData.None;
                // Like DepthOnlyPass, LOD cross-fade uses the dither texture instead of the stencil.
                drawingSettings.lodCrossFadeStencilMask = 0;
                LayerMask prepassLayerMask = cameraData.renderer is UniversalRenderer universalRenderer ? universalRenderer.prepassLayerMask : -1;
                var filteringSettings = new FilteringSettings(RenderQueueRange.opaque, prepassLayerMask);

                passData.rendererList = renderGraph.CreateRendererList(new RendererListParams(renderingData.cullResults, drawingSettings, filteringSettings));
                passData.maxSmallScaleOffset = maxSmallScaleOffset;
                passData.maxLargeScaleOffset = maxLargeScaleOffset;

                builder.UseRendererList(passData.rendererList);
                builder.SetRenderAttachment(offsetTexture, 0, AccessFlags.Write);
                builder.SetRenderAttachmentDepth(depthAttachment, AccessFlags.Read);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (OffsetPassData data, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalFloat(ShaderIDs._ContactShadowsMaxSmallScaleOffset, data.maxSmallScaleOffset);
                    context.cmd.SetGlobalFloat(ShaderIDs._ContactShadowsMaxLargeScaleOffset, data.maxLargeScaleOffset);
                    context.cmd.DrawRendererList(data.rendererList);
                });
            }

            var offsetDepthDesc = new TextureDesc(width, height)
            {
                name = "_ContactShadowsOffsetDepthTexture",
                format = GraphicsFormat.R32_SFloat,
                clearBuffer = false,
                useDynamicScale = depthDesc.useDynamicScale,
            };
            TextureHandle offsetDepth = renderGraph.CreateTexture(offsetDepthDesc);

            using (var builder = renderGraph.AddRasterRenderPass<ComposePassData>("Compose Contact Shadow Depth", out var passData, m_ComposeSampler))
            {
                passData.material = material;
                passData.propertyBlock = m_PropertyBlock;
                passData.offsetTexture = offsetTexture;

                builder.UseTexture(depthTexture, AccessFlags.Read);
                builder.UseTexture(offsetTexture, AccessFlags.Read);
                builder.SetRenderAttachment(offsetDepth, 0, AccessFlags.Write);

                builder.SetRenderFunc(static (ComposePassData data, RasterGraphContext context) =>
                {
                    data.propertyBlock.Clear();
                    data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsOffsetTexture, data.offsetTexture);
                    data.propertyBlock.SetVector(ShaderIDs._BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));

                    context.cmd.DrawProcedural(Matrix4x4.identity, data.material, (int)ShaderPasses.ContactShadowsCompose, MeshTopology.Triangles, 3, 1, data.propertyBlock);
                });
            }

            return offsetDepth;
        }

        internal void Record(RenderGraph renderGraph, ContextContainer frameData, TextureHandle resolvedShadowmap,
            Material foldMaterial, ScreenSpaceContactShadowsVolumeOverride volume)
        {
            using (new RenderGraphProfilingScope(renderGraph, m_ContactShadowsSampler))
                RecordPasses(renderGraph, frameData, resolvedShadowmap, foldMaterial, volume);
        }

        void RecordPasses(RenderGraph renderGraph, ContextContainer frameData, TextureHandle resolvedShadowmap,
            Material foldMaterial, ScreenSpaceContactShadowsVolumeOverride volume)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var resourceData = frameData.Get<UniversalResourceData>();
            if (!resourceData.cameraDepthTexture.IsValid())
            {
                ReportStatusIfNeeded(cameraData.camera, ScreenSpaceContactShadowsStatus.NoDepthTexture);
                return;
            }

            ReportStatusIfNeeded(cameraData.camera, ScreenSpaceContactShadowsStatus.Running);

            var contactShadowsFrameData = frameData.GetOrCreate<ContactShadowsFrameData>();
            Vector4 mainLightShadowParams = GetMainLightShadowParams(frameData, cameraData);
            // While the override is off, contact shadows only run for a debug view and leave the image unchanged.
            bool volumeActive = volume.IsActive();
            float opacity = volumeActive ? volume.opacity.value * mainLightShadowParams.x : 0f;
            bool beyondShadowDistance = volumeActive && volume.beyondShadowDistance.value;
            bool skipShadowedReceivers = volume.skipShadowedReceivers.value;
            var pipelineAsset = UniversalRenderPipeline.asset;

            TextureHandle depthTexture = resourceData.cameraDepthTexture;
            TextureHandle offsetTexture = TextureHandle.nullHandle;
            TextureHandle offsetDepth = TextureHandle.nullHandle;
            float maxSmallScaleOffset = volume.maxSmallScaleOffset.value;
            float maxLargeScaleOffset = volume.maxLargeScaleOffset.value;
            if (pipelineAsset.contactShadowOffset)
                offsetDepth = RecordContactShadowOffset(renderGraph, frameData, foldMaterial, depthTexture, maxSmallScaleOffset, maxLargeScaleOffset, out offsetTexture);

            // The Contact Shadows debug view, and an offset view that falls back to it because the offset passes did not
            // run, show the march at full strength even while the override is off, so they only skip receivers that full
            // opacity could not darken.
            var debugViewMode = UniversalRenderPipelineDebugDisplaySettings.Instance.screenSpaceShadowsSettings.viewMode;
            bool debugContactShadows = debugViewMode == ScreenSpaceShadowsDebugViewMode.ContactShadows ||
                (debugViewMode == ScreenSpaceShadowsDebugViewMode.ContactShadowOffset || debugViewMode == ScreenSpaceShadowsDebugViewMode.ContactShadowOffsetDepth) && !offsetTexture.IsValid();
            float skipOpacity = debugContactShadows ? Mathf.Max(opacity, mainLightShadowParams.x) : opacity;

            int kernelIndex = Mathf.Clamp((int)pipelineAsset.contactShadowQuality, 0, m_Kernels.Length - 1);
            var lightData = frameData.Get<UniversalLightData>();
            int mainLightIndex = lightData.mainLightIndex;
            if (mainLightIndex < 0 || mainLightIndex >= lightData.visibleLights.Length)
                return;

            TextureHandle marchDepth = offsetDepth.IsValid() ? offsetDepth : depthTexture;
            var depthDesc = renderGraph.GetTextureDesc(marchDepth);
            Vector2Int marchSize = GetRenderedSize(depthDesc);
            int marchWidth = marchSize.x;
            int marchHeight = marchSize.y;
            var input = new ContactShadowsDispatchPlanner.Input
            {
                viewProjection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true) * cameraData.GetViewMatrix(),
                lightDirectionTowardLight = -(Vector3)lightData.visibleLights[mainLightIndex].localToWorldMatrix.GetColumn(2),
                width = marchWidth,
                height = marchHeight,
                waveSize = ContactShadowsDispatchPlanner.k_WaveSize,
                flipProjectionY = SystemInfo.graphicsUVStartsAtTop,
            };
            var plan = ContactShadowsDispatchPlanner.Plan(input, m_Slices);
            if (!plan.valid)
                return;

            Matrix4x4 invProjection = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true).inverse;

            var visibilityDesc = new TextureDesc(depthDesc.width, depthDesc.height)
            {
                name = "_ContactShadowsVisibilityTexture",
                format = k_VisibilityFormat,
                enableRandomWrite = true,
                useDynamicScale = depthDesc.useDynamicScale,
            };
            TextureHandle visibility = renderGraph.CreateTexture(visibilityDesc);

            using (var builder = renderGraph.AddComputePass<MarchPassData>("March Contact Shadows", out var passData, m_MarchSampler))
            {
                passData.shader = m_MarchCS;
                passData.kernel = m_Kernels[kernelIndex];
                passData.depthTexture = marchDepth;
                passData.shadowmapTexture = resolvedShadowmap;
                passData.visibility = visibility;
                passData.lightCoordinate = plan.lightCoordinate;
                passData.marchParams = new Vector4(volume.thickness.value, 0f, volume.edgeSharpness.value, volume.selfShadowingTolerance.value);
                passData.screenSize = new Vector4(marchWidth, marchHeight, 1f / marchWidth, 1f / marchHeight);
                passData.sliceCount = plan.dispatchCount;
                for (int i = 0; i < plan.dispatchCount; ++i)
                {
                    passData.sliceAxis[i] = m_Slices[i].axis;
                    passData.sliceMajorStart[i] = m_Slices[i].majorStart;
                    passData.sliceGroups[i] = m_Slices[i].groupCount;
                }

                builder.UseTexture(marchDepth, AccessFlags.Read);
                builder.UseTexture(resolvedShadowmap, AccessFlags.Read);
                builder.UseTexture(visibility, AccessFlags.Write);
                builder.AllowGlobalStateModification(true);

                passData.skipParams = Vector4.zero;
                passData.skipShadowed = false;
                passData.skipShadowedFaded = false;
                passData.skipShadowedKeyword = m_SkipShadowedKeyword;
                passData.skipShadowedFadedKeyword = m_SkipShadowedFadedKeyword;
                if (skipShadowedReceivers)
                {
                    Vector4 skipShadowFade = beyondShadowDistance ? mainLightShadowParams : Vector4.zero;
                    // A custom shader can add both a small and a large scale offset, so allow their sum.
                    passData.skipParams = new Vector4(
                        1f - skipOpacity,
                        offsetDepth.IsValid() ? maxSmallScaleOffset + maxLargeScaleOffset : 0f,
                        skipShadowFade.z,
                        skipShadowFade.w);
                    passData.skipShadowed = !beyondShadowDistance;
                    passData.skipShadowedFaded = beyondShadowDistance;
                }
                passData.invProjection = invProjection;

                builder.SetRenderFunc(static (MarchPassData data, ComputeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetComputeVectorParam(data.shader, ShaderIDs._ContactShadowsLightCoordinate, data.lightCoordinate);
                    cmd.SetComputeVectorParam(data.shader, ShaderIDs._ContactShadowsParams, data.marchParams);
                    cmd.SetComputeVectorParam(data.shader, ShaderIDs._ContactShadowsScreenSize, data.screenSize);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, ShaderIDs._ContactShadowsDepthTexture, data.depthTexture);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, ShaderIDs._ContactShadowsVisibilityTexture, data.visibility);
                    cmd.SetComputeTextureParam(data.shader, data.kernel, ShaderIDs._ContactShadowsShadowmapTexture, data.shadowmapTexture);
                    cmd.SetComputeVectorParam(data.shader, ShaderIDs._ContactShadowsSkipParams, data.skipParams);
                    cmd.SetKeyword(data.shader, data.skipShadowedKeyword, data.skipShadowed);
                    cmd.SetKeyword(data.shader, data.skipShadowedFadedKeyword, data.skipShadowedFaded);
                    cmd.SetComputeMatrixParam(data.shader, ShaderIDs._ContactShadowsInvProjection, data.invProjection);

                    for (int i = 0; i < data.sliceCount; ++i)
                    {
                        cmd.SetComputeIntParam(data.shader, ShaderIDs._ContactShadowsAxis, data.sliceAxis[i]);
                        cmd.SetComputeIntParam(data.shader, ShaderIDs._ContactShadowsMajorStart, data.sliceMajorStart[i]);
                        var groups = data.sliceGroups[i];
                        cmd.DispatchCompute(data.shader, data.kernel, groups.x, groups.y, groups.z);
                    }
                });
            }

            var foldDesc = renderGraph.GetTextureDesc(resolvedShadowmap);
            foldDesc.name = "_ContactShadowsFoldedShadowmapTexture";
            foldDesc.clearBuffer = false;
            TextureHandle folded = renderGraph.CreateTexture(foldDesc);

            // UUM-85291: an unsafe pass like the resolve, so in Deferred it is not merged with the G-buffer and
            // deferred lighting passes.
            using (var builder = renderGraph.AddUnsafePass<FoldPassData>("Fold Contact Shadows", out var passData, m_FoldSampler))
            {
                passData.material = foldMaterial;
                passData.propertyBlock = m_PropertyBlock;
                passData.target = folded;
                passData.resolvedShadowmap = resolvedShadowmap;
                passData.visibility = visibility;
                passData.fadeParams = new Vector4(
                    volume.minDistance.value,
                    1f / Mathf.Max(volume.fadeInDistance.value, 1e-3f),
                    volume.maxDistance.value,
                    1f / Mathf.Max(volume.fadeOutDistance.value, 1e-3f));
                passData.foldParams = new Vector4(opacity, 1f, 0f, 0f);
                passData.beyondShadowDistance = beyondShadowDistance;
                passData.beyondShadowDistanceKeyword = m_BeyondShadowDistanceKeyword;
                passData.shadowFade = Vector4.zero;
                if (beyondShadowDistance)
                {
                    passData.shadowFade = new Vector4(mainLightShadowParams.z, mainLightShadowParams.w, 0f, 0f);
                    // The fold applies the shadow distance fade itself. Lit shaders fading again would also erase the
                    // contact shadows folded into the texture beyond the shadow distance.
                    passData.mainLightShadowParams = new Vector4(mainLightShadowParams.x, mainLightShadowParams.y, 0f, 0f);
                    contactShadowsFrameData.restoreMainLightShadowParams = true;
                    contactShadowsFrameData.mainLightShadowParams = mainLightShadowParams;
                }
                builder.AllowGlobalStateModification(true);
                Vector2Int foldSize = GetRenderedSize(foldDesc);
                passData.texelSize = new Vector4(1f / foldSize.x, 1f / foldSize.y, 0f, 0f);
                passData.invProjection = invProjection;

                builder.UseTexture(resolvedShadowmap, AccessFlags.Read);
                builder.UseTexture(visibility, AccessFlags.Read);
                builder.UseTexture(depthTexture, AccessFlags.Read);
                builder.UseTexture(folded, AccessFlags.WriteAll);
                builder.SetGlobalTextureAfterPass(folded, ShaderIDs._ScreenSpaceShadowmapTexture);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc(static (FoldPassData data, UnsafeGraphContext context) =>
                {
                    context.cmd.SetRenderTarget(data.target, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                    data.propertyBlock.Clear();
                    data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsShadowmapTexture, data.resolvedShadowmap);
                    data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsVisibilityTexture, data.visibility);
                    data.propertyBlock.SetVector(ShaderIDs._ContactShadowsFadeParams, data.fadeParams);
                    data.propertyBlock.SetVector(ShaderIDs._ContactShadowsFoldParams, data.foldParams);
                    data.propertyBlock.SetVector(ShaderIDs._ContactShadowsShadowFade, data.shadowFade);
                    context.cmd.SetKeyword(data.material, data.beyondShadowDistanceKeyword, data.beyondShadowDistance);
                    data.propertyBlock.SetVector(ShaderIDs._ContactShadowsTexelSize, data.texelSize);
                    data.propertyBlock.SetMatrix(ShaderIDs._ContactShadowsInvProjection, data.invProjection);
                    if (data.beyondShadowDistance)
                        context.cmd.SetGlobalVector(ShaderIDs._MainLightShadowParams, data.mainLightShadowParams);
                    data.propertyBlock.SetVector(ShaderIDs._BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));

                    context.cmd.DrawProcedural(Matrix4x4.identity, data.material, (int)ShaderPasses.ContactShadowsFold, MeshTopology.Triangles, 3, 1, data.propertyBlock);
                });
            }

            RecordDebugView(renderGraph, frameData, foldMaterial, depthTexture, visibility, folded, offsetTexture, offsetDepth, maxSmallScaleOffset, maxLargeScaleOffset);
        }

        void RecordDebugView(RenderGraph renderGraph, ContextContainer frameData, Material material, TextureHandle depthTexture,
            TextureHandle visibility, TextureHandle folded, TextureHandle offsetTexture, TextureHandle offsetDepth, float maxSmallScaleOffset, float maxLargeScaleOffset)
        {
            var viewMode = UniversalRenderPipelineDebugDisplaySettings.Instance.screenSpaceShadowsSettings.viewMode;
            if (viewMode == ScreenSpaceShadowsDebugViewMode.None)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var debugHandler = ScriptableRenderPass.GetActiveDebugHandler(cameraData);
            if (debugHandler == null)
                return;

            // Cameras on one renderer share the debug texture until the stack resolves it, so an overlay camera would
            // replace the view the base camera already set.
            if (cameraData.renderType == CameraRenderType.Overlay && debugHandler.IsCustomDebugTextureActive)
                return;

            int mode = viewMode switch
            {
                ScreenSpaceShadowsDebugViewMode.ScreenSpaceShadows => k_DebugModeScreenSpaceShadows,
                ScreenSpaceShadowsDebugViewMode.ContactShadowOffset when offsetTexture.IsValid() => k_DebugModeOffset,
                ScreenSpaceShadowsDebugViewMode.ContactShadowOffsetDepth when offsetDepth.IsValid() => k_DebugModeOffsetDepth,
                _ => k_DebugModeContactShadows,
            };

            var depthDesc = renderGraph.GetTextureDesc(depthTexture);
            var debugDesc = new TextureDesc(depthDesc.width, depthDesc.height)
            {
                name = "_ContactShadowsDebugTexture",
                format = GraphicsFormat.R8G8B8A8_UNorm,
                useDynamicScale = depthDesc.useDynamicScale,
            };
            TextureHandle debugTexture = renderGraph.CreateTexture(debugDesc);

            // UUM-85291: an unsafe pass for the same reason as the fold.
            using (var builder = renderGraph.AddUnsafePass<DebugPassData>("Blit Contact Shadows Debug", out var passData, m_DebugSampler))
            {
                passData.material = material;
                passData.propertyBlock = m_PropertyBlock;
                passData.target = debugTexture;
                passData.visibility = visibility;
                passData.folded = folded;
                passData.offsetTexture = offsetTexture;
                passData.offsetDepth = offsetDepth;
                passData.debugRanges = new Vector4(maxSmallScaleOffset,
                    maxSmallScaleOffset > 0f ? 1f / maxSmallScaleOffset : 0f,
                    maxLargeScaleOffset > 0f ? 1f / maxLargeScaleOffset : 0f, 0f);
                passData.mode = mode;

                if (mode == k_DebugModeScreenSpaceShadows)
                    builder.UseTexture(folded, AccessFlags.Read);
                if (mode == k_DebugModeOffset)
                    builder.UseTexture(offsetTexture, AccessFlags.Read);
                if (mode == k_DebugModeOffsetDepth)
                {
                    builder.UseTexture(offsetDepth, AccessFlags.Read);
                    builder.UseTexture(depthTexture, AccessFlags.Read);
                }
                builder.UseTexture(visibility, AccessFlags.Read);
                builder.UseTexture(debugTexture, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc(static (DebugPassData data, UnsafeGraphContext context) =>
                {
                    context.cmd.SetRenderTarget(data.target, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                    data.propertyBlock.Clear();
                    data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsVisibilityTexture, data.visibility);
                    if (data.mode == k_DebugModeScreenSpaceShadows)
                        data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsFoldedShadowmapTexture, data.folded);
                    if (data.mode == k_DebugModeOffset)
                        data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsOffsetTexture, data.offsetTexture);
                    if (data.mode == k_DebugModeOffsetDepth)
                        data.propertyBlock.SetTexture(ShaderIDs._ContactShadowsOffsetDepthTexture, data.offsetDepth);
                    data.propertyBlock.SetVector(ShaderIDs._ContactShadowsDebugRanges, data.debugRanges);
                    data.propertyBlock.SetInteger(ShaderIDs._ContactShadowsDebugMode, data.mode);
                    data.propertyBlock.SetVector(ShaderIDs._BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));
                    context.cmd.DrawProcedural(Matrix4x4.identity, data.material, (int)ShaderPasses.ContactShadowsDebug, MeshTopology.Triangles, 3, 1, data.propertyBlock);
                });
            }

            debugHandler.SetCustomDebugTexture(renderGraph, debugTexture);
        }
    }
}
#endif
