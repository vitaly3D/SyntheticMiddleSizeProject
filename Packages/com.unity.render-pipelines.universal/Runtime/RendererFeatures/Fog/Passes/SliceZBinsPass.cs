#if VOLUMETRIC_FOG

using UnityEngine.Rendering.RenderGraphModule;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    // Unions the Forward+ Z-bins over each fog slice, for the local light taps and the lighting kernels to walk the
    // cluster by. See UnionSliceZBins in VolumetricLightingSliceZBins.compute.
    internal class SliceZBinsPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int urp_ZBinBuffer = Shader.PropertyToID("urp_ZBinBuffer");
            public static readonly int urp_ZBins = Shader.PropertyToID("urp_ZBins");
        }

        // Must match GROUP_SIZE in VolumetricLightingSliceZBins.compute
        const int k_GroupSize = 64;

        ComputeShader m_Shader;
        int m_Kernel;

        class SliceZBinsPassData
        {
            public ComputeShader cs;
            public int kernel;
            public GraphicsBuffer zBinsBuffer;
            public Vector4 fpParams0, fpParams1, fpParams2;
            public Vector4 decodingParams;
            public int numKnots;
            public int wordsPerTile;
            public BufferHandle sliceZBins;
        }

        public SliceZBinsPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);

            m_Shader = resources.volumetricLightingSliceZBinsCS;
            if (m_Shader != null)
                m_Kernel = m_Shader.FindKernel("UnionSliceZBins");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            var renderer = (UniversalRenderer)cameraData.renderer;
            var forwardLights = renderer.forwardLights;

            fogData.applyLocalLights = m_Shader != null
                && fogData.lightFilter != VolumetricFogLightFilter.DirectionalOnly
                && RenderingUtils.usePersistentConstantBuffer
                && renderer.usesClusterLightLoop
                && forwardLights.additionalLightsConstantBuffer != null
                && forwardLights.zBinsBuffer != null
                && forwardLights.tileMasksBuffer != null;
            if (!fogData.applyLocalLights)
                return;

            {
                var pixelSize = cameraData.pixelRect.size;
                fogData.fpParams0 = new Vector4(forwardLights.zBinScale, forwardLights.zBinOffset, forwardLights.lightCount, forwardLights.directionalLightCount);
                fogData.fpParams1 = new Vector4(pixelSize.x / forwardLights.actualTileWidth, pixelSize.y / forwardLights.actualTileWidth, forwardLights.tileResolution.x, forwardLights.wordsPerTile);
                fogData.fpParams2 = new Vector4(forwardLights.binCount, forwardLights.tileResolution.x * forwardLights.tileResolution.y, forwardLights.tileResolution.y, 0);
            }

            using (var builder = renderGraph.AddComputePass<SliceZBinsPassData>("Volumetric Fog Slice Z-Bins", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.zBinsBuffer = forwardLights.zBinsBuffer;
                passData.fpParams0 = fogData.fpParams0;
                passData.fpParams1 = fogData.fpParams1;
                passData.fpParams2 = fogData.fpParams2;
                passData.decodingParams = fogData.fogColumnParams.decodingParams;
                passData.numKnots = fogData.fogColumnParams.numKnots;
                passData.wordsPerTile = forwardLights.wordsPerTile;

                passData.sliceZBins = renderGraph.CreateBuffer(new BufferDesc(
                    (passData.numKnots + 1) * (1 + passData.wordsPerTile), sizeof(uint)) { name = "Volumetric Fog Slice Z-Bins" });
                builder.UseBuffer(passData.sliceZBins, AccessFlags.Write);

                builder.SetRenderFunc(static (SliceZBinsPassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    if (RenderingUtils.useStructuredBuffer)
                        cmd.SetComputeBufferParam(cs, kernel, ShaderIDs.urp_ZBins, data.zBinsBuffer);
                    else
                        cmd.SetComputeConstantBufferParam(cs, ShaderIDs.urp_ZBinBuffer, data.zBinsBuffer, 0, UniversalRenderPipeline.maxZBinWords * 4);

                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams0, data.fpParams0);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams1, data.fpParams1);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams2, data.fpParams2);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogColumnRcpNumKnots, 1.0f / data.numKnots);
                    cmd.SetComputeBufferParam(cs, kernel, SharedIDs._SliceZBins, data.sliceZBins);
                    cmd.DispatchCompute(cs, kernel, CoreUtils.DivRoundUp(data.numKnots + 1, k_GroupSize), 1 + data.wordsPerTile, 1);
                });

                fogData.sliceZBins = passData.sliceZBins;
            }
        }
    }
}

#endif
