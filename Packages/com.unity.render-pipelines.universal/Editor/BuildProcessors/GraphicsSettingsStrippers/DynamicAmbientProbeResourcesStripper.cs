#if DYNAMIC_AMBIENT_PROBE
using UnityEditor.Rendering.Universal;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering
{
    class DynamicAmbientProbeResourcesStripper : IRenderPipelineGraphicsSettingsStripper<DynamicAmbientProbeResources>
    {
        public bool active => URPBuildData.instance.buildingPlayerForUniversalRenderPipeline;

        public bool CanRemoveSettings(DynamicAmbientProbeResources settings) => false;
    }
}
#endif
