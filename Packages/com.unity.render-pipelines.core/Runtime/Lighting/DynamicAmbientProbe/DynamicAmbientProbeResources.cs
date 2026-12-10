using System;

namespace UnityEngine.Rendering
{
    [Serializable]
    [SupportedOnRenderPipeline]
    [Categorization.CategoryInfo(Name = "R: Dynamic Ambient Probe", Order = 1000), HideInInspector]
    sealed class DynamicAmbientProbeResources : IRenderPipelineResources
    {
        [SerializeField, HideInInspector]
        int m_Version = 1;

        int IRenderPipelineGraphicsSettings.version => m_Version;

        [ResourcePath("Runtime/Lighting/DynamicAmbientProbe/AmbientProbeConvolution.shader")]
        public Shader m_ConvolutionShader;

        [ResourcePath("Runtime/Lighting/DynamicAmbientProbe/AmbientProbeCopy.compute")]
        public ComputeShader m_PackedProbeCopyShader;

        [ResourcePath("Runtime/PathTracing/Meshes/SkyBoxMesh.mesh")]
        public Mesh m_SkyBoxMesh;

        [ResourcePath("Runtime/PathTracing/Meshes/6FaceSkyboxMesh.mesh")]
        public Mesh m_SixFaceSkyBoxMesh;

        [ResourcePath("Runtime/PathTracing/Environment/SolidColor.shader")]
        public Shader m_SolidColorShader;

        public Shader convolutionShader
        {
            get => m_ConvolutionShader;
            set => this.SetValueAndNotify(ref m_ConvolutionShader, value, nameof(m_ConvolutionShader));
        }

        public ComputeShader packedProbeCopyShader
        {
            get => m_PackedProbeCopyShader;
            set => this.SetValueAndNotify(ref m_PackedProbeCopyShader, value, nameof(m_PackedProbeCopyShader));
        }

        public Mesh skyBoxMesh
        {
            get => m_SkyBoxMesh;
            set => this.SetValueAndNotify(ref m_SkyBoxMesh, value, nameof(m_SkyBoxMesh));
        }

        public Mesh sixFaceSkyBoxMesh
        {
            get => m_SixFaceSkyBoxMesh;
            set => this.SetValueAndNotify(ref m_SixFaceSkyBoxMesh, value, nameof(m_SixFaceSkyBoxMesh));
        }

        public Shader solidColorShader
        {
            get => m_SolidColorShader;
            set => this.SetValueAndNotify(ref m_SolidColorShader, value, nameof(m_SolidColorShader));
        }
    }
}
