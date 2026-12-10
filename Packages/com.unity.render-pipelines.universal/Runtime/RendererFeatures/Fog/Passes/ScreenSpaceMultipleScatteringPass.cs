#if VOLUMETRIC_FOG

using System;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
    internal class ScreenSpaceMultipleScatteringPass : ScriptableRenderPass, IDisposable
    {
        static class ShaderIDs
        {
            public static readonly int _ScatterHalfRes = Shader.PropertyToID("_ScatterHalfRes");
            public static readonly int _ScatterQuarterRes = Shader.PropertyToID("_ScatterQuarterRes");
            public static readonly int _BlurSource = Shader.PropertyToID("_BlurSource");
            public static readonly int _BlurStep = Shader.PropertyToID("_BlurStep");
            public static readonly int _OpticalFogOpacity = Shader.PropertyToID("_OpticalFogOpacity");
            public static readonly int _MultipleScatteringIntensity = Shader.PropertyToID("_MultipleScatteringIntensity");
        }

        const int k_MaxLod = 2;

        Material m_Material;
        LocalKeyword m_DisableTexture2DXArrayKeyword;
        MaterialPropertyBlock m_BlurPropertyBlock = new MaterialPropertyBlock();

        class PassData
        {
            public Material material;
            public TextureHandle cameraColor;
            public TextureHandle scatterHalfRes;
            public TextureHandle scatterQuarterRes;
            public TextureHandle opticalFogOpacity;
            public float intensity;
        }

        class BlurPassData
        {
            public Material material;
            public MaterialPropertyBlock propertyBlock;
            public int shaderPass;
            public TextureHandle source;
            public Vector4 step;
        }

        public ScreenSpaceMultipleScatteringPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            var shader = resources != null ? resources.screenSpaceMultipleScatteringPS : null;
            if (shader != null)
            {
                m_Material = CoreUtils.CreateEngineMaterial(shader);
                m_DisableTexture2DXArrayKeyword = new LocalKeyword(shader, ShaderKeywordStrings.DisableTexture2DXArray);
            }
        }

        public void Dispose()
        {
            CoreUtils.Destroy(m_Material);
            m_Material = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Material == null)
                return;

            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (fogData.multipleScatteringIntensity <= 0.0f)
                return;
            if (!fogData.opticalFogOpacity.IsValid())
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();

            var cameraColor = resourceData.activeColorTexture;

            bool sourceIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;
            m_Material.SetKeyword(m_DisableTexture2DXArrayKeyword, !sourceIsArray);

            // Gaussian pyramid levels 1 and 2 of the camera color. Level 0 is the camera color
            // itself, which the composite blends against in place, and the LOD never exceeds k_MaxLod.
            TextureDesc blurDesc = renderGraph.GetTextureDesc(cameraColor);
            blurDesc.msaaSamples = MSAASamples.None;
            blurDesc.useMipMap = false;
            blurDesc.autoGenerateMips = false;
            blurDesc.enableRandomWrite = false;

            TextureHandle blurSource = cameraColor;
            TextureHandle scatterHalfRes = TextureHandle.nullHandle;
            for (int level = 1; level <= k_MaxLod; level++)
            {
                blurDesc.width = Mathf.Max(1, blurDesc.width >> 1);
                blurDesc.height = Mathf.Max(1, blurDesc.height >> 1);
                blurDesc.name = "Volumetric Fog SSMS Horizontal Blur";
                TextureHandle horizontalBlur = renderGraph.CreateTexture(blurDesc);
                blurDesc.name = level == 1 ? "Volumetric Fog SSMS Half Res" : "Volumetric Fog SSMS Quarter Res";
                TextureHandle blurred = renderGraph.CreateTexture(blurDesc);

                for (int shaderPass = 1; shaderPass <= 2; shaderPass++)
                {
                    bool horizontal = shaderPass == 1;
                    using (var builder = renderGraph.AddRasterRenderPass<BlurPassData>(horizontal ? "Volumetric Fog SSMS Downsample Blur Horizontal" : "Volumetric Fog SSMS Blur Vertical", out var passData))
                    {
                        passData.material = m_Material;
                        passData.propertyBlock = m_BlurPropertyBlock;
                        passData.shaderPass = shaderPass;
                        passData.source = horizontal ? blurSource : horizontalBlur;
                        passData.step = horizontal ? new Vector4(1.0f / blurDesc.width, 0, 0, 0) : new Vector4(0, 1.0f / blurDesc.height, 0, 0);
                        builder.UseTexture(passData.source, AccessFlags.Read);
                        builder.SetRenderAttachment(horizontal ? horizontalBlur : blurred, 0, AccessFlags.WriteAll);

                        builder.SetRenderFunc(static (BlurPassData data, RasterGraphContext context) =>
                        {
                            data.propertyBlock.SetTexture(ShaderIDs._BlurSource, data.source);
                            data.propertyBlock.SetVector(ShaderIDs._BlurStep, data.step);
                            data.propertyBlock.SetVector(ShaderPropertyId.blitScaleBias, new Vector4(1, 1, 0, 0));
                            context.cmd.DrawProcedural(Matrix4x4.identity, data.material, data.shaderPass, MeshTopology.Triangles, 3, 1, data.propertyBlock);
                        });
                    }
                }

                blurSource = blurred;
                if (level == 1)
                    scatterHalfRes = blurred;
            }

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Volumetric Fog SSMS", out var passData))
            {
                builder.SetRenderAttachment(cameraColor, 0, AccessFlags.ReadWrite);

                passData.material = m_Material;
                passData.cameraColor = cameraColor;
                passData.scatterHalfRes = scatterHalfRes;
                builder.UseTexture(passData.scatterHalfRes, AccessFlags.Read);
                passData.scatterQuarterRes = blurSource;
                builder.UseTexture(passData.scatterQuarterRes, AccessFlags.Read);
                passData.opticalFogOpacity = fogData.opticalFogOpacity;
                builder.UseTexture(passData.opticalFogOpacity, AccessFlags.Read);
                passData.intensity = Mathf.Min(fogData.multipleScatteringIntensity, k_MaxLod);

                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                {
                    RTHandle colorHdl = data.cameraColor;
                    Vector2 viewportScale = colorHdl.useScaling
                        ? new Vector2(colorHdl.rtHandleProperties.rtHandleScale.x, colorHdl.rtHandleProperties.rtHandleScale.y)
                        : Vector2.one;

                    data.material.SetVector(ShaderPropertyId.blitScaleBias, new Vector4(viewportScale.x, viewportScale.y, 0, 0));
                    data.material.SetTexture(ShaderIDs._ScatterHalfRes, data.scatterHalfRes);
                    data.material.SetTexture(ShaderIDs._ScatterQuarterRes, data.scatterQuarterRes);
                    data.material.SetTexture(ShaderIDs._OpticalFogOpacity, data.opticalFogOpacity);
                    data.material.SetFloat(ShaderIDs._MultipleScatteringIntensity, data.intensity);

                    context.cmd.DrawProcedural(Matrix4x4.identity, data.material, 0, MeshTopology.Triangles, 3, 1);
                });
            }
        }
    }
}

#endif
