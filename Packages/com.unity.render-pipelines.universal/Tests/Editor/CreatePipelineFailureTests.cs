using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace UnityEditor.Rendering.Universal.Tests
{
    // The engine drops a pipeline whose creation throws without disposing it, so UniversalRenderPipelineAsset.CreatePipeline
    // must dispose it itself. Otherwise every later attempt fails on "Blitter is already initialized" instead of the real error.
    class CreatePipelineFailureTests
    {
        const string k_RendererError = "This test renderer always fails to create.";

        class ThrowingRendererData : ScriptableRendererData
        {
            protected override ScriptableRenderer Create() => throw new InvalidOperationException(k_RendererError);
        }

        ThrowingRendererData m_RendererData;
        UniversalRenderPipelineAsset m_PipelineAsset;
        RenderPipelineAsset m_PreviousQualityPipeline;
        bool m_PipelineOverridden;
        GameObject m_CameraGO;

        [SetUp]
        public void SetUp()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                Assert.Ignore("Requires URP to be the active render pipeline.");

            m_PreviousQualityPipeline = QualitySettings.renderPipeline;
            m_RendererData = ScriptableObject.CreateInstance<ThrowingRendererData>();
            m_PipelineAsset = UniversalRenderPipelineAsset.Create(m_RendererData);
            m_CameraGO = new GameObject("CreatePipelineFailureTestCamera") { hideFlags = HideFlags.HideAndDontSave };
            m_CameraGO.AddComponent<Camera>();
        }

        [TearDown]
        public void TearDown()
        {
            // Restore first: teardown also runs when setup throws part way through.
            if (m_PipelineOverridden)
            {
                QualitySettings.renderPipeline = m_PreviousQualityPipeline;
                m_PipelineOverridden = false;
            }

            if (m_CameraGO != null)
                Object.DestroyImmediate(m_CameraGO);
            if (m_PipelineAsset != null)
                Object.DestroyImmediate(m_PipelineAsset);
            if (m_RendererData != null)
                Object.DestroyImmediate(m_RendererData);
        }

        [Test]
        public void RendererCreationFailure_EveryAttemptReportsTheRendererError()
        {
            QualitySettings.renderPipeline = m_PipelineAsset;
            m_PipelineOverridden = true;

            // Each render tries to create the pipeline again.
            var camera = m_CameraGO.GetComponent<Camera>();
            for (int attempt = 0; attempt < 2; ++attempt)
            {
                LogAssert.Expect(LogType.Exception, new Regex(Regex.Escape(k_RendererError)));
                camera.Render();
            }

            Assert.IsNull(RenderPipelineManager.currentPipeline, "A pipeline whose renderer creation fails must not become the current pipeline.");
        }
    }
}
