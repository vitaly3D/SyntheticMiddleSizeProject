#if VOLUMETRIC_FOG

using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    internal class GenerateMinMaxZPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _InputTexture = Shader.PropertyToID("_InputTexture");
            public static readonly int _OutputTexture = Shader.PropertyToID("_OutputTexture");
            public static readonly int _MinMaxZPixelsPerColumn = Shader.PropertyToID("_MinMaxZPixelsPerColumn");
        }

        ComputeShader m_Shader;
        int m_MinMaxZKernel;
        int m_ColumnMinMaxZKernel;
        LocalKeyword m_DisableTexture2DArrayKeyword;

        class GenerateMinMaxZPassData
        {
            public ComputeShader cs;
            public LocalKeyword disableTexture2DArrayKeyword;
            public bool depthIsArray;
            public int minMaxZKernel;
            public int columnMinMaxZKernel;

            public int intermediateMaskW;
            public int intermediateMaskH;

            public int maskW;
            public int maskH;

            public int numViews;

            public Vector4 zBufferParams;
            public Vector4 encodingParams;
            public Vector2 pixelsPerColumn;
            public int numKnots;

            public TextureHandle depthTexture;
            public TextureHandle minMaxZ8xBuffer;
            public TextureHandle maxZBuffer;
        }

        public GenerateMinMaxZPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            m_Shader = resources.generateMinMaxZCS;
            m_MinMaxZKernel = m_Shader.FindKernel("ComputeMinMaxZ");
            m_ColumnMinMaxZKernel = m_Shader.FindKernel("ComputeColumnMinMaxZ");
            m_DisableTexture2DArrayKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.DisableTexture2DXArray);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!resourceData.cameraDepthTexture.IsValid())
                return;

            var cs = m_Shader;

            int screenWidth = cameraData.cameraTargetDescriptor.width;
            int screenHeight = cameraData.cameraTargetDescriptor.height;

            int intermediateMaskW = CoreUtils.DivRoundUp(screenWidth, 8);
            int intermediateMaskH = CoreUtils.DivRoundUp(screenHeight, 8);

            ref readonly var fogColumnParams = ref fogData.fogColumnParams;
            int maskW = fogColumnParams.numColumnsX;
            int maskH = fogColumnParams.numColumnsY;

            bool depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;
            int slices = depthIsArray ? Mathf.Max(cameraData.cameraTargetDescriptor.volumeDepth, 1) : 1;
            var texDimension = depthIsArray ? TextureDimension.Tex2DArray : TextureDimension.Tex2D;

            using (var builder = renderGraph.AddUnsafePass<GenerateMinMaxZPassData>("Generate Min Max Z", out var passData))
            {
                passData.cs = cs;
                passData.disableTexture2DArrayKeyword = m_DisableTexture2DArrayKeyword;
                passData.depthIsArray = depthIsArray;
                passData.minMaxZKernel = m_MinMaxZKernel;
                passData.columnMinMaxZKernel = m_ColumnMinMaxZKernel;

                passData.intermediateMaskW = intermediateMaskW;
                passData.intermediateMaskH = intermediateMaskH;
                passData.maskW = maskW;
                passData.maskH = maskH;
                passData.numViews = slices;
                passData.pixelsPerColumn = fogColumnParams.pixelsPerColumn;
                passData.encodingParams = fogColumnParams.encodingParams;
                passData.numKnots = fogColumnParams.numKnots;

                passData.zBufferParams = RenderingUtils.ComputeZBufferParams(cameraData.camera);

                // Input texture
                passData.depthTexture = resourceData.cameraDepthTexture;
                builder.UseTexture(passData.depthTexture, AccessFlags.Read);

                // Output textures
                passData.minMaxZ8xBuffer = builder.CreateTransientTexture(
                    new TextureDesc(intermediateMaskW, intermediateMaskH)
                    {
                        format = GraphicsFormat.R32G32_SFloat,
                        enableRandomWrite = true,
                        slices = slices,
                        dimension = texDimension,
                        name = "Min Max Z 8x"
                    });

                passData.maxZBuffer = renderGraph.CreateTexture(
                    new TextureDesc(maskW, maskH)
                    {
                        format = GraphicsFormat.R32G32B32A32_SFloat,
                        enableRandomWrite = true,
                        slices = slices,
                        dimension = texDimension,
                        name = "Fog Column Schedule"
                    });
                builder.UseTexture(passData.maxZBuffer, AccessFlags.ReadWrite);
                // Transparent surfaces read the column knot schedules through the fog sampling API
                builder.SetGlobalTextureAfterPass(passData.maxZBuffer, SharedIDs._MaxZMaskTexture);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (GenerateMinMaxZPassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;

                    cmd.SetKeyword(cs, data.disableTexture2DArrayKeyword, !data.depthIsArray);

                    cmd.SetComputeVectorParam(cs, SharedIDs._ZBufferParams, data.zBufferParams);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._MinMaxZPixelsPerColumn, data.pixelsPerColumn);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthEncodingParams, data.encodingParams);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);

                    // --- Kernel 1: Downsample 8x8 to the depth range ---
                    int kernel = data.minMaxZKernel;
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._CameraDepthTexture, data.depthTexture);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._OutputTexture, data.minMaxZ8xBuffer);
                    cmd.DispatchCompute(cs, kernel, data.intermediateMaskW, data.intermediateMaskH, data.numViews);

                    // --- Kernel 2: Knot schedule over each column's opaque depth range ---
                    kernel = data.columnMinMaxZKernel;
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._InputTexture, data.minMaxZ8xBuffer);
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._OutputTexture, data.maxZBuffer);
                    cmd.DispatchCompute(cs, kernel, CoreUtils.DivRoundUp(data.maskW, 8), CoreUtils.DivRoundUp(data.maskH, 8), data.numViews);
                });

                fogData.maxZMaskTexture = passData.maxZBuffer;
            }
        }
    }
}

#endif
