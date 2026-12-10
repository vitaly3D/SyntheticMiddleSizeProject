using NUnit.Framework;
using UnityEngine.Rendering.Universal;

namespace UnityEngine.Rendering.Tests
{
    class CameraMemorylessTargetTests
    {
        const int k_Size = 64;

        RenderPipelineAsset m_PreviousDefault;
        RenderPipelineAsset m_PreviousQuality;
        UniversalRendererData m_RendererData;
        UniversalRenderPipelineAsset m_PipelineAsset;
        RenderTexture m_PreviousActive;
        RenderTexture m_Target;
        RenderTexture m_Copy;
        Texture2D m_Readback;
        GameObject m_CameraGO;

        [SetUp]
        public void SetUp()
        {
            m_PreviousDefault = GraphicsSettings.defaultRenderPipeline;
            m_PreviousQuality = QualitySettings.renderPipeline;
            m_PreviousActive = RenderTexture.active;

            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Cannot run: there is no graphics device to draw with.");

            // The test projects don't all use URP
            m_RendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            m_PipelineAsset = UniversalRenderPipelineAsset.Create(m_RendererData);
            GraphicsSettings.defaultRenderPipeline = m_PipelineAsset;
            QualitySettings.renderPipeline = m_PipelineAsset;
        }

        [TearDown]
        public void TearDown()
        {
            RenderTexture.active = m_PreviousActive;
            GraphicsSettings.defaultRenderPipeline = m_PreviousDefault;
            QualitySettings.renderPipeline = m_PreviousQuality;

            if (m_CameraGO != null)
                Object.DestroyImmediate(m_CameraGO);
            if (m_Readback != null)
                Object.DestroyImmediate(m_Readback);
            if (m_Copy != null)
            {
                m_Copy.Release();
                Object.DestroyImmediate(m_Copy);
            }
            if (m_Target != null)
            {
                m_Target.Release();
                Object.DestroyImmediate(m_Target);
            }
            if (m_PipelineAsset != null)
                Object.DestroyImmediate(m_PipelineAsset);
            if (m_RendererData != null)
                Object.DestroyImmediate(m_RendererData);
        }

        // UUM-163707
        [TestCase(RenderTextureMemoryless.MSAA)]
        [TestCase(RenderTextureMemoryless.Depth | RenderTextureMemoryless.MSAA)]
        [TestCase(RenderTextureMemoryless.Depth)]
        public void CameraRendersIntoMemorylessMSAATarget(RenderTextureMemoryless memorylessMode)
        {
            m_Target = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 4,
                memorylessMode = memorylessMode,
                hideFlags = HideFlags.HideAndDontSave,
            };
            m_Target.Create();

            m_CameraGO = new GameObject("MemorylessTargetTestCamera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = m_CameraGO.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.blue;
            camera.cullingMask = 0;
            camera.targetTexture = m_Target;

            camera.Render();

            // Memoryless render textures can't be read back directly
            m_Copy = new RenderTexture(k_Size, k_Size, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
            Graphics.Blit(m_Target, m_Copy);

            m_Readback = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            RenderTexture.active = m_Copy;
            m_Readback.ReadPixels(new Rect(k_Size / 2, k_Size / 2, 1, 1), 0, 0, false);
            m_Readback.Apply();

            Assert.AreEqual(new Color32(0, 0, 255, 255), (Color32)m_Readback.GetPixel(0, 0));
        }
    }
}
