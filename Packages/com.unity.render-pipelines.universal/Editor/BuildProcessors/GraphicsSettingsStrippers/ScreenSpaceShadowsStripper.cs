#if SCREEN_SPACE_CONTACT_SHADOWS
using UnityEditor.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering
{
    class ScreenSpaceShadowsResourcesStripper : IRenderPipelineGraphicsSettingsStripper<ScreenSpaceShadowsResources>
    {
        public bool active => URPBuildData.instance.buildingPlayerForUniversalRenderPipeline;

        public bool CanRemoveSettings(ScreenSpaceShadowsResources resources)
        {
            if (GraphicsSettings.TryGetRenderPipelineSettings<URPShaderStrippingSetting>(out var urpShaderStrippingSettings) && !urpShaderStrippingSettings.stripUnusedVariants)
                return false;

            foreach (var rendererData in URPBuildData.instance.rendererDataList)
            {
                if (rendererData is not UniversalRendererData)
                    continue;

                foreach (var rendererFeature in rendererData.rendererFeatures)
                {
                    if (rendererFeature is ScreenSpaceShadows { isActive: true })
                        return false;
                }
            }

            return true;
        }
    }
}
#endif
