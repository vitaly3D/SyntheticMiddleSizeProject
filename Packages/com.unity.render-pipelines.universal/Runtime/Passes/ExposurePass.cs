using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal.Internal
{
    internal class ExposurePass : ScriptableRenderPass
    {
        class PassData
        {
            internal float exposureMultiplier;
            internal bool writeExposure;
            internal TextureHandle exposureMultiplierTexture;
        }

        private TextureHandle CreateTexture(RenderGraph renderGraph)
        {
            var exposureDescriptor = new TextureDesc(1, 1);
            exposureDescriptor.name = "_ExposureMultiplierTexture";
            exposureDescriptor.format = GraphicsFormat.R32G32_SFloat;
            exposureDescriptor.filterMode = FilterMode.Point;
            exposureDescriptor.wrapMode = TextureWrapMode.Clamp;
            exposureDescriptor.useMipMap = false;
            exposureDescriptor.autoGenerateMips = false;
            exposureDescriptor.bindTextureMS = false;
            exposureDescriptor.clearBuffer = false;
            return renderGraph.CreateTexture(exposureDescriptor);
        }

        // Same rule as the other camera histories: the second pass of XR multi-pass renders the frame again.
        static bool IsNewFrame(UniversalCameraData cameraData)
        {
#if ENABLE_VR && ENABLE_XR_MODULE
            if (cameraData.xr.enabled)
                return cameraData.xr.isFirstCameraPass;
#endif
            return true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var probe = cameraData.cameraType == CameraType.Reflection ? cameraData.camera.reflectionProbeRendered : null;

            var exposure = cameraData.exposure;
            if (!exposure.useExposure)
            {
                // This capture is not pre-exposed. Reset the probe's EV so it doesn't keep the value from an earlier
                // capture made with exposure enabled, which would be applied once exposure is enabled again.
                if (probe != null)
                    probe.exposureValue = 0f;
                return;
            }

            float exposureMultiplier = Mathf.Pow(2.0f, -exposure.fixedExposure);
            var resourceData = frameData.Get<UniversalResourceData>();

            bool isNewFrame = IsNewFrame(cameraData);
            bool usesBaseExposure = exposure.usesBaseExposure;
            // An overlay camera that uses the exposure of its base camera reads the history of that camera, but does not own it.
            var exposureHistory = usesBaseExposure ? null : exposure.history;

            // Swap on the same renders as the other camera histories, so the previous exposure is the one
            // that last frame's color history was pre-exposed with.
            exposureHistory?.Update(isNewFrame);
            bool hasPreviousExposure = exposureHistory != null && exposureHistory.hasPreviousFrame;

            if (exposureHistory != null)
            {
                resourceData.exposureMultiplier = renderGraph.ImportTexture(exposureHistory.GetCurrentTexture());
                resourceData.previousExposureMultiplier = hasPreviousExposure
                    ? renderGraph.ImportTexture(exposureHistory.GetPreviousTexture())
                    : resourceData.exposureMultiplier;
            }
            else if (usesBaseExposure)
            {
                resourceData.exposureMultiplier = renderGraph.ImportTexture(exposure.history.GetAppliedTexture());
                resourceData.previousExposureMultiplier = resourceData.exposureMultiplier;
            }
            else
            {
                resourceData.exposureMultiplier = CreateTexture(renderGraph);
                resourceData.previousExposureMultiplier = resourceData.exposureMultiplier;
            }

            // Automatic exposure measures this frame before post-processing and writes the exposure of the next frame.
            // Until it has measured a frame, the camera uses the fixed exposure. The second pass of XR multi-pass of a
            // camera cut frame reads the next exposure too, to apply it.
            bool isAutomatic = exposureHistory != null && exposure.measuresExposure;
            if (isAutomatic && (isNewFrame || exposureHistory.isNextApplied))
                resourceData.nextExposureMultiplier = renderGraph.ImportTexture(exposureHistory.GetNextTexture());

            if (probe != null)
                probe.exposureValue = exposure.fixedExposure;

            // A camera cut renders with the fixed exposure, and automatic exposure applies the exposure it measures from
            // it within the frame. The second pass of XR multi-pass renders with the exposure that the first pass started with.
            bool writeExposure = !usesBaseExposure &&
                (!isAutomatic || (isNewFrame && (!exposureHistory.isCurrentMeasured || exposure.resetHistoryRequested)));
            using (var builder = renderGraph.AddRasterRenderPass(writeExposure ? "Set Fixed Exposure" : "Set Exposure", out PassData passData))
            {
                passData.exposureMultiplier = exposureMultiplier;
                passData.writeExposure = writeExposure;
                passData.exposureMultiplierTexture = resourceData.exposureMultiplier;
                if (writeExposure)
                {
                    builder.SetRenderAttachment(resourceData.exposureMultiplier, 0);
                }
                else
                {
                    // Only binds the measured exposure, so keep the pass although it writes nothing.
                    builder.UseTexture(resourceData.exposureMultiplier);
                    builder.AllowPassCulling(false);
                }
                builder.SetRenderFunc<PassData>(static (data, context) =>
                {
                    if (data.writeExposure)
                        context.cmd.ClearRenderTarget(false, true, new Color(data.exposureMultiplier, 1 / data.exposureMultiplier, 0));
                });
                builder.SetGlobalTextureAfterPass(resourceData.exposureMultiplier, ShaderPropertyId.exposureMultiplierTexture);
            }
        }
    }
}
