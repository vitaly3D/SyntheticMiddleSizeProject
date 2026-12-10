using System;

namespace UnityEngine.Rendering.Universal
{
    [Serializable]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [Categorization.CategoryInfo(Name = "R: Automatic Exposure Resources", Order = 1000), HideInInspector]
    internal sealed class UniversalRenderPipelineAutomaticExposureResources : IRenderPipelineResources
    {
        public int version => 0;

        bool IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild => true;

        [SerializeField, ResourcePath("Shaders/PostProcessing/AutomaticExposure.compute")]
        ComputeShader m_AutomaticExposureCS;

        public ComputeShader automaticExposureCS
        {
            get => m_AutomaticExposureCS;
            set => this.SetValueAndNotify(ref m_AutomaticExposureCS, value);
        }

        [SerializeField, ResourcePath("Shaders/PostProcessing/AutomaticExposure.shader")]
        Shader m_AutomaticExposurePS;

        public Shader automaticExposurePS
        {
            get => m_AutomaticExposurePS;
            set => this.SetValueAndNotify(ref m_AutomaticExposurePS, value);
        }
    }
}
