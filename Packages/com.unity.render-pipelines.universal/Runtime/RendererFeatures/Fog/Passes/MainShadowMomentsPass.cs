#if VOLUMETRIC_FOG

using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
    // Builds the 4-moment shadow maps of the main light's cascades, one array slice per cascade with a full mip
    // chain, and the per-cascade data the volumetric lighting pass needs to sample them.
    internal class MainShadowMomentsPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _MainLightShadowmapDepth = Shader.PropertyToID("_MainLightShadowmapDepth");
            public static readonly int _MainShadowMoments = Shader.PropertyToID("_MainShadowMoments");
            public static readonly int _CascadeAtlasRects = Shader.PropertyToID("_CascadeAtlasRects");
            public static readonly int _MomentsResolution = Shader.PropertyToID("_MomentsResolution");
            public static readonly int _TexelsPerMoment = Shader.PropertyToID("_TexelsPerMoment");
        }

        // The fog columns are much coarser than the shadow atlas, so the moments are stored at a lower resolution.
        const int k_MaxMomentsResolution = 512;

        ComputeShader m_Shader;
        int m_Kernel;
        readonly Vector4[] m_CascadeAtlasRects = new Vector4[VolumetricFogFrameData.k_MaxShadowCascades];

        class MainShadowMomentsPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle shadowmap;
            public TextureHandle moments;
            public Vector4[] cascadeAtlasRects;
            public int numCascades;
            public int momentsResolution;
            public int texelsPerMoment;
        }

        public MainShadowMomentsPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            m_Shader = resources.mainShadowMomentsCS;
            if (m_Shader != null)
                m_Kernel = m_Shader.FindKernel("ConvertShadowmapToMoments");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var shadowData = frameData.Get<UniversalShadowData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (fogData.numMainShadowSamples == 0)
                return;

            // The main light shadow pass binds the default shadow texture when it renders no shadowmap.
            if (!resourceData.mainShadowsTexture.IsValid() ||
                resourceData.mainShadowsTexture == renderGraph.defaultResources.defaultShadowTexture)
                return;

            int numCascades = shadowData.mainLightShadowCascadesCount;
            int tileResolution = shadowData.mainLightShadowResolution;
            int texelsPerMoment = Mathf.Max(1, tileResolution / k_MaxMomentsResolution);
            int momentsResolution = CoreUtils.DivRoundUp(tileResolution, texelsPerMoment);

            // The cascade tiles are laid out in the atlas as in ShadowUtils.ExtractDirectionalLightMatrix.
            float atlasToSliceScaleX = (float)shadowData.mainLightRenderTargetWidth / tileResolution;
            float atlasToSliceScaleY = (float)shadowData.mainLightRenderTargetHeight / tileResolution;
            for (int i = 0; i < numCascades; ++i)
            {
                int tileX = i % 2;
                int tileY = i / 2;
                m_CascadeAtlasRects[i] = new Vector4(tileX * tileResolution, tileY * tileResolution, tileResolution, 0f);
                fogData.mainShadowMomentsAtlasToSlice[i] = new Vector4(atlasToSliceScaleX, atlasToSliceScaleY, -tileX, -tileY);
            }
            fogData.mainShadowMomentsNumCascades = numCascades;

            using (var builder = renderGraph.AddUnsafePass<MainShadowMomentsPassData>("Main Shadow Moments", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.cascadeAtlasRects = m_CascadeAtlasRects;
                passData.numCascades = numCascades;
                passData.momentsResolution = momentsResolution;
                passData.texelsPerMoment = texelsPerMoment;

                passData.shadowmap = resourceData.mainShadowsTexture;
                builder.UseTexture(passData.shadowmap, AccessFlags.Read);

                passData.moments = renderGraph.CreateTexture(new TextureDesc(momentsResolution, momentsResolution)
                {
                    format = VolumetricFogFrameData.k_ShadowMomentsFormat,
                    dimension = TextureDimension.Tex2DArray,
                    slices = numCascades,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 16,
                    enableRandomWrite = true,
                    name = "Main Shadow Moments"
                });
                builder.UseTexture(passData.moments, AccessFlags.Write);

                builder.SetRenderFunc(static (MainShadowMomentsPassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._CascadeAtlasRects, data.cascadeAtlasRects);
                    cmd.SetComputeIntParam(cs, ShaderIDs._MomentsResolution, data.momentsResolution);
                    cmd.SetComputeIntParam(cs, ShaderIDs._TexelsPerMoment, data.texelsPerMoment);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._MainLightShadowmapDepth, data.shadowmap);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._MainShadowMoments, data.moments);

                    int groups = CoreUtils.DivRoundUp(data.momentsResolution, 8);
                    cmd.DispatchCompute(cs, kernel, groups, groups, data.numCascades);
                    cmd.GenerateMips(data.moments);
                });

                fogData.mainShadowMoments = passData.moments;
            }
        }
    }
}

#endif
