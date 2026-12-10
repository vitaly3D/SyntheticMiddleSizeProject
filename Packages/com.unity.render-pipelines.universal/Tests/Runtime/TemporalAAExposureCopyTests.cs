#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.Universal.Tests
{
    class TemporalAAExposureCopyTests
    {
        Material m_Material;
        Texture2D m_Exposure;
        RenderTexture m_Target;
        Texture2D m_Readback;

        [SetUp]
        public void SetUp()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                Assert.Ignore("The TAA exposure copy draws with the URP Blitter.");
            if (!SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.Render))
                Assert.Ignore("Exposure requires a device that renders to RG32F.");

            m_Material = CoreUtils.CreateEngineMaterial(PostProcessData.GetDefaultPostProcessData().shaders.temporalAntialiasingPS);
            m_Exposure = new Texture2D(1, 1, TextureFormat.RGFloat, false, true);
            m_Target = new RenderTexture(1, 1, 0, GraphicsFormat.R32G32_SFloat);
            m_Target.Create();
            m_Readback = new Texture2D(1, 1, TextureFormat.RGFloat, false, true);
        }

        [TearDown]
        public void TearDown()
        {
            CoreUtils.Destroy(m_Material);
            Object.DestroyImmediate(m_Exposure);
            if (m_Target != null)
                m_Target.Release();
            Object.DestroyImmediate(m_Target);
            Object.DestroyImmediate(m_Readback);
        }

        [Description("TAA draws the exposure that it keeps for its history, so the copy must keep both channels of the exposure.")]
        [Test]
        public void TemporalAA_ExposureCopy_KeepsHistoryExposure()
        {
            m_Exposure.SetPixel(0, 0, new Color(0.25f, 4f, 0f, 0f));
            m_Exposure.Apply();

            var cmd = new CommandBuffer();
            cmd.SetRenderTarget(m_Target);
            cmd.ClearRenderTarget(false, true, Color.clear);
            TemporalAA.DrawExposureCopy(CommandBufferHelpers.GetRasterCommandBuffer(cmd), m_Material, m_Exposure);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();

            var previous = RenderTexture.active;
            RenderTexture.active = m_Target;
            m_Readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;

            var copied = m_Readback.GetPixel(0, 0);
            Assert.That(copied.r, Is.EqualTo(0.25f));
            Assert.That(copied.g, Is.EqualTo(4f));
        }
    }
}
#endif
