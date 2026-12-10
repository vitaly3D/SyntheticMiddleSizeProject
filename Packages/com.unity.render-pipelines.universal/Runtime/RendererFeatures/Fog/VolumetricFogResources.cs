#if VOLUMETRIC_FOG

using System;

namespace UnityEngine.Rendering.Universal
{
    [Serializable]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [Categorization.CategoryInfo(Name = "R: Volumetric Fog Resources", Order = 1000), HideInInspector]
    internal sealed class VolumetricFogResources : IRenderPipelineResources
    {
        public int version => 0;

        bool IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild => true;

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/GenerateMinMaxZ.compute")]
        private ComputeShader m_GenerateMinMaxZCS;

        public ComputeShader generateMinMaxZCS
        {
            get => m_GenerateMinMaxZCS;
            set => this.SetValueAndNotify(ref m_GenerateMinMaxZCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/MainShadowMoments.compute")]
        private ComputeShader m_MainShadowMomentsCS;

        public ComputeShader mainShadowMomentsCS
        {
            get => m_MainShadowMomentsCS;
            set => this.SetValueAndNotify(ref m_MainShadowMomentsCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/AdditionalShadowMoments.compute")]
        private ComputeShader m_AdditionalShadowMomentsCS;

        public ComputeShader additionalShadowMomentsCS
        {
            get => m_AdditionalShadowMomentsCS;
            set => this.SetValueAndNotify(ref m_AdditionalShadowMomentsCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/LocalLightTaps.compute")]
        private ComputeShader m_LocalLightTapsCS;

        public ComputeShader localLightTapsCS
        {
            get => m_LocalLightTapsCS;
            set => this.SetValueAndNotify(ref m_LocalLightTapsCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/VolumetricLighting.compute")]
        private ComputeShader m_VolumetricLightingCS;

        public ComputeShader volumetricLightingCS
        {
            get => m_VolumetricLightingCS;
            set => this.SetValueAndNotify(ref m_VolumetricLightingCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/VolumetricLightingSliceZBins.compute")]
        private ComputeShader m_VolumetricLightingSliceZBinsCS;

        public ComputeShader volumetricLightingSliceZBinsCS
        {
            get => m_VolumetricLightingSliceZBinsCS;
            set => this.SetValueAndNotify(ref m_VolumetricLightingSliceZBinsCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/VolumeVoxelization.compute")]
        private ComputeShader m_VolumeVoxelizationCS;

        public ComputeShader volumeVoxelizationCS
        {
            get => m_VolumeVoxelizationCS;
            set => this.SetValueAndNotify(ref m_VolumeVoxelizationCS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/ApplyVolumetricFog.shader")]
        private Shader m_ApplyVolumetricFogPS;

        public Shader applyVolumetricFogPS
        {
            get => m_ApplyVolumetricFogPS;
            set => this.SetValueAndNotify(ref m_ApplyVolumetricFogPS, value);
        }

        [SerializeField, ResourcePath("Runtime/RendererFeatures/Fog/Shaders/ScreenSpaceMultipleScattering.shader")]
        private Shader m_ScreenSpaceMultipleScatteringPS;

        public Shader screenSpaceMultipleScatteringPS
        {
            get => m_ScreenSpaceMultipleScatteringPS;
            set => this.SetValueAndNotify(ref m_ScreenSpaceMultipleScatteringPS, value);
        }
    }
}

#endif
