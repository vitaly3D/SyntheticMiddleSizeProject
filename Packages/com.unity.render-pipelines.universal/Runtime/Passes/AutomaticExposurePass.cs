using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal.Internal
{
    // Measures the camera color before post-processing and writes the exposure of the next frame into the exposure history.
    internal class AutomaticExposurePass : ScriptableRenderPass
    {
        // The measurement samples a grid with the aspect ratio of the camera target and at most this many texels on its
        // longer side. Both paths reduce the grid in two passes, which covers up to 256 texels per side.
        const int k_MaxGridSize = 128;
        const int k_PrePassGroupSize = 8;
        // Each compute reduction group reduces 32x32 texels, and each fragment reduction texel 16x16 texels.
        const int k_ReductionTileSize = 32;
        const int k_FragmentReductionTileSize = 16;
        const string k_PrePassKernelName = "KPrePass";
        const string k_ReductionKernelName = "KReduction";
        const string k_ReductionEvaluateKernelName = "KReductionEvaluate";
        const string k_ReductionEvaluateDebugKernelName = "KReductionEvaluateDebug";
        const int k_FragmentPrePassShaderPass = 0;
        const int k_FragmentReductionShaderPass = 1;
        const int k_FragmentEvaluateShaderPass = 2;
        const int k_FragmentCopyShaderPass = 3;
        const int k_FragmentDebugDataShaderPass = 4;
        const int k_FragmentApplyShaderPass = 5;
        // A camera that animates in edit mode, such as a Scene view with Always Refresh, adapts by this time per render:
        // a repaint does not run the edit mode player loop, so Time.frameCount and Time.deltaTime do not change.
        const float k_EditModeDeltaTime = 0.033f;

        static readonly int k_SourceTextureID = Shader.PropertyToID("_SourceTexture");
        static readonly int k_ExposureTextureID = Shader.PropertyToID("_ExposureTexture");
        static readonly int k_InputTextureID = Shader.PropertyToID("_InputTexture");
        static readonly int k_OutputTextureID = Shader.PropertyToID("_OutputTexture");
        static readonly int k_SourceParamsID = Shader.PropertyToID("_SourceParams");
        static readonly int k_ExposureParamsID = Shader.PropertyToID("_ExposureParams");
        static readonly int k_AdaptationParamsID = Shader.PropertyToID("_AdaptationParams");
        static readonly int k_MeteringParamsID = Shader.PropertyToID("_MeteringParams");
        static readonly int k_DebugDataTextureID = Shader.PropertyToID("_DebugDataTexture");
        static readonly int k_GridParamsID = Shader.PropertyToID("_GridParams");

        // The compute shader writes RG16F intermediates and the RG32F exposure history.
        static readonly bool s_SupportsComputeFormats = SystemInfo.supportsComputeShaders
            && SystemInfo.IsFormatSupported(GraphicsFormat.R16G16_SFloat, GraphicsFormatUsage.LoadStore)
            && SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.LoadStore);

        // Elsewhere the fragment shader renders the RG16F intermediates and the RG32F exposure history.
        static readonly bool s_SupportsFragmentPath = SystemInfo.IsFormatSupported(GraphicsFormat.R16G16_SFloat, GraphicsFormatUsage.Render)
            && SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.Render);

        static readonly bool s_IsSupported = s_SupportsComputeFormats || s_SupportsFragmentPath;

        bool m_UsesFragmentPath;
        ComputeShader m_ComputeShader;
        int m_PrePassKernel;
        int m_ReductionKernel;
        int m_ReductionEvaluateKernel;
        int m_ReductionEvaluateDebugKernel;
        LocalKeyword m_DisableTexture2DXArrayKeyword;
        Material m_Material;
        LocalKeyword m_SourceTextureArrayKeyword;
        readonly MaterialPropertyBlock m_PropertyBlock = new();

        class PassData
        {
            internal ComputeShader computeShader;
            internal int prePassKernel;
            internal int reductionKernel;
            internal int reductionEvaluateKernel;
            internal LocalKeyword disableTexture2DXArrayKeyword;
            internal Vector4 exposureParams;
            internal Vector4 adaptationParams;
            internal Vector4 meteringParams;
            internal Vector2Int gridSize;
            internal TextureHandle source;
            internal TextureHandle exposure;
            internal TextureHandle nextExposure;
            internal TextureHandle prePassTexture;
            internal TextureHandle reductionTexture;
            internal TextureHandle debugData;
        }

        class FragmentPassData
        {
            internal Material material;
            internal int shaderPass;
            internal MaterialPropertyBlock propertyBlock;
            internal LocalKeyword sourceTextureArrayKeyword;
            internal Vector4 exposureParams;
            internal Vector4 adaptationParams;
            internal Vector4 meteringParams;
            internal Vector4 gridParams;
            internal TextureHandle source;
            internal TextureHandle exposure;
            internal TextureHandle input;
            internal XRPass xr;
        }

        class CopyPassData
        {
            internal TextureHandle source;
            internal TextureHandle destination;
        }

        // True when the platform can run automatic exposure. Otherwise cameras keep the fixed exposure.
        internal static bool isSupported => s_IsSupported;

        // True when automatic exposure runs the fragment shader instead of the compute shader.
        internal bool usesFragmentPath => m_UsesFragmentPath;

        // Why a camera does not measure its exposure. Cameras that do not measure use the fixed exposure.
        internal enum InactiveReason
        {
            None,
            ExposureDisabled,
            FixedMode,
            OverlayCamera,
            UnsupportedRenderer,
            NotSupported,
            NoAdditionalCameraData,
            AssetHdrDisabled,
            CameraHdrDisabled,
            HdrDisabled,
            TileOnlyRenderer,
            MissingComputeShader,
            MissingFragmentShader,
        }

        // A camera measures its exposure when it is a base camera with an exposure history that renders in HDR, with the
        // automatic mode set and the shader of its path available. Other cameras use the fixed exposure.
        internal static InactiveReason GetInactiveReason(UniversalCameraData cameraData, bool useExposure, ExposureVolume.Mode mode)
        {
            if (!useExposure)
                return InactiveReason.ExposureDisabled;

            if (mode != ExposureVolume.Mode.Automatic)
                return InactiveReason.FixedMode;

            // Overlay cameras use the exposure of their base camera.
            if (cameraData.renderType != CameraRenderType.Base)
                return InactiveReason.OverlayCamera;

            if (cameraData.renderer == null || !cameraData.renderer.SupportsExposure())
                return InactiveReason.UnsupportedRenderer;

            if (!s_IsSupported)
                return InactiveReason.NotSupported;

            // The exposure history belongs to the Universal Additional Camera Data of the camera.
            if (cameraData.historyManager == null)
                return InactiveReason.NoAdditionalCameraData;

            // The exposure is decided before the Rendering Debugger applies its settings to the camera.
            if (!cameraData.isHdrEnabled || UniversalRenderPipeline.IsHdrDisabledByDebugSettings(cameraData.isPreviewCamera))
            {
                var asset = UniversalRenderPipeline.asset;
                if (asset != null && !asset.supportsHDR)
                    return InactiveReason.AssetHdrDisabled;
                if (cameraData.camera != null && !cameraData.camera.allowHDR)
                    return InactiveReason.CameraHdrDisabled;

                // HDR is disabled elsewhere, such as in the Rendering Debugger.
                return InactiveReason.HdrDisabled;
            }

            // Tile-Only mode keeps the camera color in tile memory, where the measurement cannot read it.
            if (cameraData.renderer is UniversalRenderer { useTileOnlyMode: true })
                return InactiveReason.TileOnlyRenderer;

            return cameraData.renderer is UniversalRenderer renderer ? renderer.missingAutomaticExposureShaderReason : InactiveReason.None;
        }

        // Same checks as GetInactiveReason, from the camera components, for cameras that are not rendering.
        // Does not check the exposure settings and the volume stack, which depend on the rendered camera.
        internal static InactiveReason GetInactiveReason(Camera camera)
        {
            camera.TryGetComponent<UniversalAdditionalCameraData>(out var additionalCameraData);
            if (additionalCameraData != null && additionalCameraData.renderType != CameraRenderType.Base)
                return InactiveReason.OverlayCamera;

            var asset = UniversalRenderPipeline.asset;
            var renderer = additionalCameraData != null ? additionalCameraData.scriptableRenderer : asset != null ? asset.scriptableRenderer : null;
            if (renderer == null || !renderer.SupportsExposure())
                return InactiveReason.UnsupportedRenderer;

            if (!s_IsSupported)
                return InactiveReason.NotSupported;

            if (additionalCameraData == null)
                return InactiveReason.NoAdditionalCameraData;

            if (asset != null && !asset.supportsHDR)
                return InactiveReason.AssetHdrDisabled;
            if (!camera.allowHDR)
                return InactiveReason.CameraHdrDisabled;

            return InactiveReason.None;
        }

        // Explains why a camera that is set to automatic exposure does not measure it.
        internal static string GetInactiveReasonMessage(InactiveReason reason)
        {
            switch (reason)
            {
                case InactiveReason.UnsupportedRenderer:
                    return "the Camera uses a renderer that does not apply exposure.";
                case InactiveReason.NotSupported:
                    return "this platform cannot render to RG16F and RG32F textures.";
                case InactiveReason.NoAdditionalCameraData:
                    return "the Camera has no Universal Additional Camera Data component, which holds the exposure history.";
                case InactiveReason.AssetHdrDisabled:
                    return "HDR is disabled in the active Render Pipeline Asset.";
                case InactiveReason.CameraHdrDisabled:
                    return "HDR is disabled on the Camera.";
                case InactiveReason.HdrDisabled:
                    return "the Camera does not render in HDR.";
                case InactiveReason.TileOnlyRenderer:
                    return "the Camera uses a renderer in Tile-Only mode, which keeps the camera color in tile memory.";
                default:
                    return string.Empty;
            }
        }

        public AutomaticExposurePass()
        {
            profilingSampler = new ProfilingSampler("Automatic Exposure");
            m_UsesFragmentPath = !s_SupportsComputeFormats;
            if (!s_IsSupported ||
                !GraphicsSettings.TryGetRenderPipelineSettings<UniversalRenderPipelineAutomaticExposureResources>(out var resources))
                return;

            // Both paths apply the exposure measured after a camera cut with the fragment shader.
            var shader = resources.automaticExposurePS;
            if (shader == null)
            {
                Debug.LogError("Automatic exposure is missing its fragment shader in the URP global settings, so cameras use the Start Exposure instead.");
                return;
            }

            m_Material = CoreUtils.CreateEngineMaterial(shader);
            m_SourceTextureArrayKeyword = new LocalKeyword(shader, "_SOURCE_TEXTURE_ARRAY");
            if (usesFragmentPath)
                return;

            m_ComputeShader = resources.automaticExposureCS;
            if (m_ComputeShader == null)
            {
                Debug.LogError("Automatic exposure is missing its compute shader in the URP global settings, so cameras use the Start Exposure instead.");
                return;
            }

            if (!SupportsComputeKernels(m_ComputeShader))
            {
                m_ComputeShader = null;
                m_UsesFragmentPath = true;
                return;
            }

            m_PrePassKernel = m_ComputeShader.FindKernel(k_PrePassKernelName);
            m_ReductionKernel = m_ComputeShader.FindKernel(k_ReductionKernelName);
            m_ReductionEvaluateKernel = m_ComputeShader.FindKernel(k_ReductionEvaluateKernelName);
            m_ReductionEvaluateDebugKernel = m_ComputeShader.FindKernel(k_ReductionEvaluateDebugKernelName);
            m_DisableTexture2DXArrayKeyword = new LocalKeyword(m_ComputeShader, ShaderKeywordStrings.DisableTexture2DXArray);
        }

        // False on graphics APIs that the compute shader is not compiled for, such as GLES and WebGPU, and for a
        // compute shader that failed to compile. The exposure is then measured with the fragment shader.
        internal static bool SupportsComputeKernels(ComputeShader shader)
        {
            return SupportsKernel(shader, k_PrePassKernelName) &&
                SupportsKernel(shader, k_ReductionKernelName) &&
                SupportsKernel(shader, k_ReductionEvaluateKernelName) &&
                SupportsKernel(shader, k_ReductionEvaluateDebugKernelName);
        }

        static bool SupportsKernel(ComputeShader shader, string name)
        {
            return shader.HasKernel(name) && shader.IsSupported(shader.FindKernel(name));
        }

        // Why the shaders that were found when the pass was created cannot run automatic exposure, or None when they can.
        internal InactiveReason missingShaderReason =>
            m_Material == null ? InactiveReason.MissingFragmentShader :
            m_UsesFragmentPath ? (s_SupportsFragmentPath ? InactiveReason.None : InactiveReason.NotSupported) :
            m_ComputeShader == null ? InactiveReason.MissingComputeShader :
            InactiveReason.None;

        // Scales the target down to k_MaxGridSize texels on its longer side, and keeps smaller targets at their own size.
        internal static Vector2Int GetGridSize(int targetWidth, int targetHeight)
        {
            float scale = Mathf.Min(1f, (float)k_MaxGridSize / Mathf.Max(targetWidth, targetHeight));
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(targetWidth * scale)), Mathf.Max(1, Mathf.RoundToInt(targetHeight * scale)));
        }

        internal static Vector4 GetGridParams(Vector2Int gridSize)
        {
            return new Vector4(gridSize.x, gridSize.y, 1f / gridSize.x, 1f / gridSize.y);
        }

        // In play mode, a render that repeats the frame, such as a redraw of the paused Game view, adapts by no time.
        internal static float GetAdaptationDeltaTime(bool isPlaying, int lastMeasuredFrame, int frameCount, float frameDeltaTime)
        {
            if (!isPlaying)
                return k_EditModeDeltaTime;

            return lastMeasuredFrame != frameCount ? frameDeltaTime : 0f;
        }

        public void Dispose()
        {
            CoreUtils.Destroy(m_Material);
            m_Material = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            // The exposure pass sets the next exposure only for cameras that run automatic exposure this frame, which
            // requires its shaders.
            if (!resourceData.nextExposureMultiplier.IsValid() || !resourceData.cameraColor.IsValid())
                return;

            var exposure = cameraData.exposure;
            bool fragmentPath = exposure.usesFragmentPath;
            var exposureHistory = exposure.history;

            // Render requests and previews, such as the faces of a captured cubemap, keep the exposure of the camera
            // instead of measuring their own view, so the camera adapts only from its own renders.
            if (cameraData.camera.isProcessingRenderRequest || cameraData.isPreviewCamera)
            {
                AddExposureCopy(renderGraph, "Hold Exposure", fragmentPath, resourceData.exposureMultiplier, resourceData.nextExposureMultiplier);
                exposureHistory.MarkNextAsCopyOfCurrent();
                return;
            }

            // The second pass of XR multi-pass repeats a camera cut frame, so it applies the exposure the first pass measured.
            if (exposureHistory.isNextApplied)
            {
                ApplyMeasuredExposure(renderGraph, resourceData, cameraData.xr, exposureHistory);
                return;
            }

            bool outputDebugData = IsDebugDataRequested(cameraData);
            var exposureParams = new Vector4(exposure.compensation, exposure.limitMin, exposure.limitMax, 1.0f);
            var adaptationParams = new Vector4(
                exposure.adaptationSpeedDarkToLight,
                exposure.adaptationSpeedLightToDark,
                exposure.adaptationDeltaTime,
                exposure.adaptProgressively ? 1f : 0f);
            // The camera color of a Gamma project holds gamma-encoded values.
            float isGammaEncoded = QualitySettings.activeColorSpace == ColorSpace.Gamma ? 1f : 0f;
            var meteringParams = new Vector4(ColorUtils.s_LightMeterCalibrationConstant, 0f, (float)exposure.meteringMode, isGammaEncoded);
            var gridSize = GetGridSize(cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height);

            if (fragmentPath)
            {
                var debugData = outputDebugData ? renderGraph.ImportTexture(exposureHistory.GetDebugDataTexture()) : TextureHandle.nullHandle;
                RecordFragmentPasses(renderGraph, resourceData, exposureParams, adaptationParams, meteringParams, gridSize, debugData);
            }
            else
            {
                RecordComputePass(renderGraph, resourceData, exposureParams, adaptationParams, meteringParams, gridSize, outputDebugData, exposureHistory);
            }

            exposureHistory.MarkNextAsMeasured(exposure.frameIndex);
            if (outputDebugData)
                exposureHistory.MarkDebugDataWritten(exposure.frameIndex);

            if (exposure.resetHistoryRequested)
                ApplyMeasuredExposure(renderGraph, resourceData, cameraData.xr, exposureHistory);
        }

        void RecordComputePass(RenderGraph renderGraph, UniversalResourceData resourceData, Vector4 exposureParams, Vector4 adaptationParams, Vector4 meteringParams,
            Vector2Int gridSize, bool outputDebugData, ExposureHistory exposureHistory)
        {
            using (var builder = renderGraph.AddComputePass<PassData>("Automatic Exposure", out var passData, profilingSampler))
            {
                passData.computeShader = m_ComputeShader;
                passData.prePassKernel = m_PrePassKernel;
                passData.reductionKernel = m_ReductionKernel;
                passData.reductionEvaluateKernel = outputDebugData ? m_ReductionEvaluateDebugKernel : m_ReductionEvaluateKernel;
                passData.disableTexture2DXArrayKeyword = m_DisableTexture2DXArrayKeyword;
                passData.exposureParams = exposureParams;
                passData.adaptationParams = adaptationParams;
                passData.meteringParams = meteringParams;
                passData.gridSize = gridSize;

                passData.source = resourceData.cameraColor;
                builder.UseTexture(passData.source, AccessFlags.Read);
                passData.exposure = resourceData.exposureMultiplier;
                builder.UseTexture(passData.exposure, AccessFlags.Read);
                passData.nextExposure = resourceData.nextExposureMultiplier;
                builder.UseTexture(passData.nextExposure, AccessFlags.Write);

                passData.prePassTexture = builder.CreateTransientTexture(new TextureDesc(gridSize.x, gridSize.y)
                {
                    format = GraphicsFormat.R16G16_SFloat,
                    enableRandomWrite = true,
                    name = "Automatic Exposure Pre Pass",
                });
                passData.reductionTexture = builder.CreateTransientTexture(new TextureDesc(
                    CoreUtils.DivRoundUp(gridSize.x, k_ReductionTileSize), CoreUtils.DivRoundUp(gridSize.y, k_ReductionTileSize))
                {
                    format = GraphicsFormat.R16G16_SFloat,
                    enableRandomWrite = true,
                    name = "Automatic Exposure Reduction",
                });

                passData.debugData = TextureHandle.nullHandle;
                if (outputDebugData)
                {
                    passData.debugData = renderGraph.ImportTexture(exposureHistory.GetDebugDataTexture());
                    builder.UseTexture(passData.debugData, AccessFlags.Write);
                }

                // Sets the keyword that selects the texture array variant.
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData data, ComputeGraphContext context) => ExecutePass(data, context.cmd));
            }
        }

        // A camera cut applies the exposure measured from the cut frame within that frame. The camera color is scaled to
        // it before post-processing, and the passes that follow and the overlay cameras read the next texture. The current
        // texture keeps the exposure the frame started with, since the next frame converts this frame's histories from it.
        void ApplyMeasuredExposure(RenderGraph renderGraph, UniversalResourceData resourceData, XRPass xr, ExposureHistory exposureHistory)
        {
            var colorDesc = renderGraph.GetTextureDesc(resourceData.cameraColor);
            bool isTextureArray = colorDesc.dimension == TextureDimension.Tex2DArray;
            int sliceCount = isTextureArray ? colorDesc.slices : 1;
            for (int slice = 0; slice < sliceCount; slice++)
            {
                using (var builder = renderGraph.AddRasterRenderPass<FragmentPassData>("Apply Measured Exposure", out var passData))
                {
                    passData.material = m_Material;
                    passData.shaderPass = k_FragmentApplyShaderPass;
                    passData.propertyBlock = m_PropertyBlock;
                    passData.source = TextureHandle.nullHandle;
                    passData.exposure = resourceData.exposureMultiplier;
                    builder.UseTexture(passData.exposure, AccessFlags.Read);
                    passData.input = resourceData.nextExposureMultiplier;
                    builder.UseTexture(passData.input, AccessFlags.Read);
                    passData.xr = xr;
                    // The blend reads the camera color. A draw covers one slice of a texture array, such as both eyes of XR single-pass instanced.
                    builder.SetRenderAttachment(resourceData.cameraColor, 0, AccessFlags.ReadWrite, 0, isTextureArray ? slice : -1);
                    builder.SetRenderFunc(static (FragmentPassData data, RasterGraphContext context) =>
                    {
                        // Single-pass instancing would draw the slice once per view, and the multiplicative blend would apply the exposure twice.
                        data.xr.StopSinglePass(context.cmd);
                        ExecuteFragmentPass(data, context.cmd);
                        data.xr.StartSinglePass(context.cmd);
                    });
                    builder.SetGlobalTextureAfterPass(resourceData.nextExposureMultiplier, ShaderPropertyId.exposureMultiplierTexture);
                }
            }

            resourceData.exposureMultiplier = resourceData.nextExposureMultiplier;
            exposureHistory.MarkNextAsApplied();
        }

        // GLES 3.0 without copy_image cannot copy textures, so the fragment path renders the copy.
        void AddExposureCopy(RenderGraph renderGraph, string passName, bool fragmentPath, TextureHandle source, TextureHandle destination)
        {
            if (fragmentPath)
            {
                AddFragmentPass(renderGraph, passName, k_FragmentCopyShaderPass, TextureHandle.nullHandle, destination,
                    source, Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero);
                return;
            }

            using (var builder = renderGraph.AddUnsafePass<CopyPassData>(passName, out var passData))
            {
                passData.source = source;
                builder.UseTexture(passData.source, AccessFlags.Read);
                passData.destination = destination;
                builder.UseTexture(passData.destination, AccessFlags.Write);
                builder.SetRenderFunc(static (CopyPassData data, UnsafeGraphContext context) => context.cmd.CopyTexture(data.source, data.destination));
            }
        }

        // The measurement writes debug data only while an exposure debug view reads it.
        static bool IsDebugDataRequested(UniversalCameraData cameraData)
        {
            var debugHandler = cameraData.renderer.DebugHandler;
            return debugHandler != null && debugHandler.IsExposureReadoutActiveForCamera(cameraData);
        }

        // Renders the pre-pass, the reduction and the evaluation of the next exposure, and the debug data when it is valid.
        void RecordFragmentPasses(RenderGraph renderGraph, UniversalResourceData resourceData, Vector4 exposureParams, Vector4 adaptationParams, Vector4 meteringParams,
            Vector2Int gridSize, TextureHandle debugData)
        {
            using (new RenderGraphProfilingScope(renderGraph, profilingSampler))
            {
                var prePassTexture = renderGraph.CreateTexture(new TextureDesc(gridSize.x, gridSize.y)
                {
                    format = GraphicsFormat.R16G16_SFloat,
                    name = "Automatic Exposure Pre Pass",
                });
                var reductionTexture = renderGraph.CreateTexture(new TextureDesc(
                    CoreUtils.DivRoundUp(gridSize.x, k_FragmentReductionTileSize), CoreUtils.DivRoundUp(gridSize.y, k_FragmentReductionTileSize))
                {
                    format = GraphicsFormat.R16G16_SFloat,
                    name = "Automatic Exposure Reduction",
                });

                var gridParams = GetGridParams(gridSize);
                AddFragmentPass(renderGraph, "Automatic Exposure Pre Pass", k_FragmentPrePassShaderPass, resourceData.cameraColor, prePassTexture,
                    resourceData.exposureMultiplier, exposureParams, adaptationParams, meteringParams, gridParams);
                AddFragmentPass(renderGraph, "Automatic Exposure Reduction", k_FragmentReductionShaderPass, prePassTexture, reductionTexture,
                    TextureHandle.nullHandle, exposureParams, adaptationParams, meteringParams, gridParams);
                AddFragmentPass(renderGraph, "Automatic Exposure Evaluate", k_FragmentEvaluateShaderPass, reductionTexture, resourceData.nextExposureMultiplier,
                    resourceData.exposureMultiplier, exposureParams, adaptationParams, meteringParams, gridParams);
                if (debugData.IsValid())
                    AddFragmentPass(renderGraph, "Automatic Exposure Debug Data", k_FragmentDebugDataShaderPass, reductionTexture, debugData,
                        resourceData.exposureMultiplier, exposureParams, adaptationParams, meteringParams, gridParams);
            }
        }

        // The pre-pass reads the camera color as its source. The reduction and evaluation read the previous level as their input.
        void AddFragmentPass(RenderGraph renderGraph, string passName, int shaderPass, TextureHandle input, TextureHandle output,
            TextureHandle exposure, Vector4 exposureParams, Vector4 adaptationParams, Vector4 meteringParams, Vector4 gridParams)
        {
            using (var builder = renderGraph.AddRasterRenderPass<FragmentPassData>(passName, out var passData))
            {
                bool isPrePass = shaderPass == k_FragmentPrePassShaderPass;
                passData.material = m_Material;
                passData.shaderPass = shaderPass;
                passData.propertyBlock = m_PropertyBlock;
                passData.sourceTextureArrayKeyword = m_SourceTextureArrayKeyword;
                passData.exposureParams = exposureParams;
                passData.adaptationParams = adaptationParams;
                passData.meteringParams = meteringParams;
                passData.gridParams = gridParams;
                passData.source = isPrePass ? input : TextureHandle.nullHandle;
                passData.input = isPrePass ? TextureHandle.nullHandle : input;
                if (input.IsValid())
                    builder.UseTexture(input, AccessFlags.Read);
                passData.exposure = exposure;
                if (exposure.IsValid())
                    builder.UseTexture(exposure, AccessFlags.Read);
                builder.SetRenderAttachment(output, 0, AccessFlags.WriteAll);

                // Sets the keyword that selects the texture array variant.
                builder.AllowGlobalStateModification(isPrePass);
                builder.SetRenderFunc(static (FragmentPassData data, RasterGraphContext context) => ExecuteFragmentPass(data, context.cmd));
            }
        }

        static void ExecuteFragmentPass(FragmentPassData data, RasterCommandBuffer cmd)
        {
            var properties = data.propertyBlock;
            properties.Clear();
            properties.SetVector(k_ExposureParamsID, data.exposureParams);
            properties.SetVector(k_AdaptationParamsID, data.adaptationParams);
            properties.SetVector(k_GridParamsID, data.gridParams);
            if (data.exposure.IsValid())
                properties.SetTexture(k_ExposureTextureID, data.exposure);
            if (data.input.IsValid())
                properties.SetTexture(k_InputTextureID, data.input);

            if (data.source.IsValid())
            {
                RTHandle source = data.source;
                bool isTextureArray = source.rt.dimension == TextureDimension.Tex2DArray;
                cmd.SetKeyword(data.material, data.sourceTextureArrayKeyword, isTextureArray);
                var meteringParams = data.meteringParams;
                meteringParams.y = isTextureArray ? source.rt.volumeDepth : 1;
                properties.SetVector(k_SourceParamsID, GetSourceParams(source));
                properties.SetVector(k_MeteringParamsID, meteringParams);
                properties.SetTexture(k_SourceTextureID, source);
            }

            cmd.DrawProcedural(Matrix4x4.identity, data.material, data.shaderPass, MeshTopology.Triangles, 3, 1, properties);
        }

        static Vector4 GetSourceParams(RTHandle source)
        {
            Vector2 sourceScale = source.useScaling ? new Vector2(source.rtHandleProperties.rtHandleScale.x, source.rtHandleProperties.rtHandleScale.y) : Vector2.one;
            return new Vector4(sourceScale.x, sourceScale.y,
                sourceScale.x - 0.5f / source.rt.width, sourceScale.y - 0.5f / source.rt.height);
        }

        static void ExecutePass(PassData data, ComputeCommandBuffer cmd)
        {
            var cs = data.computeShader;

            RTHandle source = data.source;
            var sourceParams = GetSourceParams(source);
            bool isTextureArray = source.rt.dimension == TextureDimension.Tex2DArray;
            cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !isTextureArray);
            var meteringParams = data.meteringParams;
            meteringParams.y = isTextureArray ? source.rt.volumeDepth : 1;

            cmd.SetComputeVectorParam(cs, k_SourceParamsID, sourceParams);
            cmd.SetComputeVectorParam(cs, k_ExposureParamsID, data.exposureParams);
            cmd.SetComputeVectorParam(cs, k_AdaptationParamsID, data.adaptationParams);
            cmd.SetComputeVectorParam(cs, k_MeteringParamsID, meteringParams);
            cmd.SetComputeVectorParam(cs, k_GridParamsID, GetGridParams(data.gridSize));

            cmd.SetComputeTextureParam(cs, data.prePassKernel, k_SourceTextureID, data.source);
            cmd.SetComputeTextureParam(cs, data.prePassKernel, k_ExposureTextureID, data.exposure);
            cmd.SetComputeTextureParam(cs, data.prePassKernel, k_OutputTextureID, data.prePassTexture);
            cmd.DispatchCompute(cs, data.prePassKernel,
                CoreUtils.DivRoundUp(data.gridSize.x, k_PrePassGroupSize), CoreUtils.DivRoundUp(data.gridSize.y, k_PrePassGroupSize), 1);

            cmd.SetComputeTextureParam(cs, data.reductionKernel, k_InputTextureID, data.prePassTexture);
            cmd.SetComputeTextureParam(cs, data.reductionKernel, k_OutputTextureID, data.reductionTexture);
            cmd.DispatchCompute(cs, data.reductionKernel,
                CoreUtils.DivRoundUp(data.gridSize.x, k_ReductionTileSize), CoreUtils.DivRoundUp(data.gridSize.y, k_ReductionTileSize), 1);

            cmd.SetComputeTextureParam(cs, data.reductionEvaluateKernel, k_ExposureTextureID, data.exposure);
            cmd.SetComputeTextureParam(cs, data.reductionEvaluateKernel, k_InputTextureID, data.reductionTexture);
            cmd.SetComputeTextureParam(cs, data.reductionEvaluateKernel, k_OutputTextureID, data.nextExposure);
            if (data.debugData.IsValid())
                cmd.SetComputeTextureParam(cs, data.reductionEvaluateKernel, k_DebugDataTextureID, data.debugData);
            cmd.DispatchCompute(cs, data.reductionEvaluateKernel, 1, 1, 1);
        }
    }
}
