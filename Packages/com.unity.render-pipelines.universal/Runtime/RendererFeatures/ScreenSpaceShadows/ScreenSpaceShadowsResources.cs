#if SCREEN_SPACE_CONTACT_SHADOWS
using System;

namespace UnityEngine.Rendering.Universal
{
    [Serializable]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [Categorization.CategoryInfo(Name = "R: Screen Space Shadows Resources", Order = 1020)]
    [Categorization.ElementInfo(Order = 0)]
    [HideInInspector]
    internal sealed class ScreenSpaceShadowsResources : IRenderPipelineResources
    {
        [SerializeField, ResourcePath("Runtime/RendererFeatures/ScreenSpaceShadows/Shaders/ContactShadows.compute")]
        ComputeShader m_ContactShadowsCS;

        public ComputeShader contactShadowsCS
        {
            get => m_ContactShadowsCS;
            set => this.SetValueAndNotify(ref m_ContactShadowsCS, value);
        }

        public bool isAvailableInPlayerBuild => true;

        [SerializeField, HideInInspector]
        int m_Version = 0;

        public int version => m_Version;
    }
}
#endif
