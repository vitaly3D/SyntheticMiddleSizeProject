#if URP_SHADOW_CACHING
using System;

namespace UnityEngine.Rendering.Universal
{
    [Serializable]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [Categorization.CategoryInfo(Name = "R: Shadow Map Cache", Order = 1000), HideInInspector]
    internal sealed class ShadowMapCacheRuntimeResources : IRenderPipelineResources
    {
        public int version => 1;

        bool IRenderPipelineGraphicsSettings.isAvailableInPlayerBuild => true;

        [SerializeField, ResourcePath("Shaders/Utils/ShadowMapCachePageCopy.shader")]
        Shader m_PageCopyPS;

        public Shader pageCopyPS
        {
            get => m_PageCopyPS;
            set => this.SetValueAndNotify(ref m_PageCopyPS, value);
        }
    }
}
#endif
