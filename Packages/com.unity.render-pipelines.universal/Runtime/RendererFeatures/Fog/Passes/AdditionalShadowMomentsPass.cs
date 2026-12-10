#if VOLUMETRIC_FOG

using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
    // Builds the 4-moment shadow map of the additional lights' shadow atlas, slice by slice with a full mip chain, and
    // the per-slice data the volumetric lighting pass needs to sample it.
    internal class AdditionalShadowMomentsPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _AdditionalLightsShadowmapDepth = Shader.PropertyToID("_AdditionalLightsShadowmapDepth");
            public static readonly int _AdditionalShadowMoments = Shader.PropertyToID("_AdditionalShadowMoments");
            public static readonly int _ShadowSliceRects = Shader.PropertyToID("_ShadowSliceRects");
            public static readonly int _ShadowSliceDepthParams = Shader.PropertyToID("_ShadowSliceDepthParams");
            public static readonly int _TexelsPerMoment = Shader.PropertyToID("_TexelsPerMoment");
        }

        // The fog columns are much coarser than the shadow atlas, so the moments are stored at a lower resolution.
        const int k_MaxMomentsResolution = 1024;

        ComputeShader m_Shader;
        int m_Kernel;
        Vector4[] m_SliceRects;
        Vector4[] m_SliceDepthParams;
        Vector4[] m_SliceUVRects;

        class AdditionalShadowMomentsPassData
        {
            public ComputeShader cs;
            public int kernel;
            public TextureHandle shadowmap;
            public TextureHandle moments;
            public Vector4[] sliceRects;
            public Vector4[] sliceDepthParams;
            public int numSlices;
            public int groupsPerSlice;
            public int texelsPerMoment;
        }

        public AdditionalShadowMomentsPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            m_Shader = resources.additionalShadowMomentsCS;
            if (m_Shader != null)
                m_Kernel = m_Shader.FindKernel("ConvertShadowAtlasToMoments");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var shadowData = frameData.Get<UniversalShadowData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (fogData.numLocalShadowSamples == 0)
                return;

            // The additional lights shadow pass binds the default shadow texture when it renders no atlas.
            if (!resourceData.additionalShadowsTexture.IsValid() ||
                resourceData.additionalShadowsTexture == renderGraph.defaultResources.defaultShadowTexture)
                return;

            var shadowPass = shadowData.shadowPassGroup?.additionalLightShadowmapPass;
            if (shadowPass == null)
                return;

            int numSlices = shadowPass.m_ShadowSliceToAdditionalLightIndex.Count;
            int atlasWidth = shadowPass.m_RenderTargetWidth;
            int atlasHeight = shadowPass.m_RenderTargetHeight;
            if (numSlices == 0 || atlasWidth == 0 || atlasHeight == 0)
                return;

            int maxSlices = UniversalRenderPipeline.maxVisibleAdditionalLights;
            if (m_SliceRects == null || m_SliceRects.Length != maxSlices)
            {
                m_SliceRects = new Vector4[maxSlices];
                m_SliceDepthParams = new Vector4[maxSlices];
                m_SliceUVRects = new Vector4[maxSlices];
            }
            numSlices = Mathf.Min(numSlices, maxSlices);

            int texelsPerMoment = Mathf.Max(1, Mathf.Max(atlasWidth, atlasHeight) / k_MaxMomentsResolution);
            int momentsWidth = CoreUtils.DivRoundUp(atlasWidth, texelsPerMoment);
            int momentsHeight = CoreUtils.DivRoundUp(atlasHeight, texelsPerMoment);

            bool reversedZ = SystemInfo.usesReversedZBuffer;
            int maxResolution = 0;
            for (int i = 0; i < maxSlices; ++i)
            {
                m_SliceRects[i] = Vector4.zero;
                m_SliceDepthParams[i] = Vector4.zero;
                m_SliceUVRects[i] = Vector4.zero;
                if (i >= numSlices)
                    continue;

                Vector4 shadowParams = shadowPass.m_AdditionalLightIndexToShadowParams[shadowPass.m_ShadowSliceToAdditionalLightIndex[i]];
                if (ShadowUtils.FastApproximately(shadowParams.x, 0.0f) || ShadowUtils.FastApproximately(shadowParams.w, -1.0f))
                    continue;

                ShadowSliceData slice = shadowPass.m_AdditionalLightsShadowSlices[i];
                if (slice.resolution <= 0)
                    continue;

                Matrix4x4 projection = slice.projectionMatrix;
                float near = projection.m23 / (projection.m22 - 1.0f);
                float far = projection.m23 / (projection.m22 + 1.0f);
                if (!(near > 0.0f) || !(far > near))
                    continue;

                float rcpFar = 1.0f / far;
                float decodeScale = reversedZ ? (far - near) / (near * far) : (near - far) / (near * far);
                float decodeBias = reversedZ ? rcpFar : 1.0f / near;
                m_SliceRects[i] = new Vector4(slice.offsetX, slice.offsetY, slice.resolution, 0.0f);
                m_SliceDepthParams[i] = new Vector4(decodeScale, decodeBias, rcpFar, 0.0f);
                m_SliceUVRects[i] = new Vector4((float)slice.offsetX / atlasWidth, (float)slice.offsetY / atlasHeight, (float)slice.resolution / atlasWidth, rcpFar);
                maxResolution = Mathf.Max(maxResolution, slice.resolution);
            }
            if (maxResolution == 0)
                return;

            using (var builder = renderGraph.AddUnsafePass<AdditionalShadowMomentsPassData>("Additional Shadow Moments", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.sliceRects = m_SliceRects;
                passData.sliceDepthParams = m_SliceDepthParams;
                passData.numSlices = numSlices;
                passData.groupsPerSlice = CoreUtils.DivRoundUp(CoreUtils.DivRoundUp(maxResolution, texelsPerMoment), 8);
                passData.texelsPerMoment = texelsPerMoment;

                passData.shadowmap = resourceData.additionalShadowsTexture;
                builder.UseTexture(passData.shadowmap, AccessFlags.Read);

                // Cleared so that the mips of the atlas's unused regions hold valid moments.
                passData.moments = renderGraph.CreateTexture(new TextureDesc(momentsWidth, momentsHeight)
                {
                    format = VolumetricFogFrameData.k_ShadowMomentsFormat,
                    useMipMap = true,
                    autoGenerateMips = false,
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 16,
                    enableRandomWrite = true,
                    clearBuffer = true,
                    name = "Additional Shadow Moments"
                });
                builder.UseTexture(passData.moments, AccessFlags.Write);

                builder.SetRenderFunc(static (AdditionalShadowMomentsPassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._ShadowSliceRects, data.sliceRects);
                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._ShadowSliceDepthParams, data.sliceDepthParams);
                    cmd.SetComputeIntParam(cs, ShaderIDs._TexelsPerMoment, data.texelsPerMoment);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._AdditionalLightsShadowmapDepth, data.shadowmap);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._AdditionalShadowMoments, data.moments);

                    cmd.DispatchCompute(cs, kernel, data.groupsPerSlice, data.groupsPerSlice, data.numSlices);
                    cmd.GenerateMips(data.moments);
                });

                fogData.additionalShadowMoments = passData.moments;
                fogData.additionalShadowMomentsSliceRects = m_SliceUVRects;
                fogData.additionalShadowMomentsParams = new Vector4((float)atlasWidth / atlasHeight, 1.0f / momentsWidth, 1.0f / momentsHeight, 0.0f);
            }
        }
    }
}

#endif
