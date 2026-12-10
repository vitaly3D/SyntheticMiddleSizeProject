using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal
{
    // A camera set to the automatic mode at runtime in a stripped build keeps the Start Exposure, as with a missing shader.
    class AutomaticExposureResourcesStripper : IRenderPipelineGraphicsSettingsStripper<UniversalRenderPipelineAutomaticExposureResources>
    {
        public bool active => URPBuildData.instance.buildingPlayerForUniversalRenderPipeline;

        public bool CanRemoveSettings(UniversalRenderPipelineAutomaticExposureResources resources)
        {
            if (!GraphicsSettings.TryGetRenderPipelineSettings<URPShaderStrippingSetting>(out var urpShaderStrippingSettings)
                || !urpShaderStrippingSettings.stripUnusedPostProcessingVariants)
                return false;

            if (GraphicsSettings.TryGetRenderPipelineSettings<URPExposureSettings>(out var exposureSettings) && !exposureSettings.UseExposure)
                return true;

            if ((ShaderBuildPreprocessor.volumeFeatures & VolumeFeatures.AutomaticExposure) == 0)
                return true;

            // Only the Universal Renderer measures the exposure.
            foreach (var rendererData in URPBuildData.instance.rendererDataList)
            {
                if (rendererData is UniversalRendererData)
                    return false;
            }

            return true;
        }
    }
}
