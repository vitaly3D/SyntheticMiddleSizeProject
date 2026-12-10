using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    class AdditionalLightShadowsRenderingModeTests
    {
        class CaptureShadowDataFeature : ScriptableRendererFeature
        {
            public Camera targetCamera;
            public bool captured;
            public RenderingMode renderingModeActual;
            public bool supportsAdditionalLightShadows;

            public override void Create() { }

            public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
            {
                if (renderingData.cameraData.camera != targetCamera)
                    return;

                captured = true;
                renderingModeActual = ((UniversalRenderer)renderer).renderingModeActual;
                var shadowData = renderingData.frameData.Get<UniversalShadowData>();
                supportsAdditionalLightShadows = shadowData.supportsAdditionalLightShadows;
            }
        }

        UniversalRendererData m_RendererData;
        UniversalRenderPipelineAsset m_PipelineAsset;
        CaptureShadowDataFeature m_CaptureFeature;
        RenderPipelineAsset m_PreviousQualityPipeline;
        bool m_PipelineOverridden;
        GameObject m_CameraGO;
        GameObject m_LightGO;
        Camera m_Camera;
        RenderTexture m_TargetTexture;

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsShadows)
                Assert.Ignore("Requires shadow support.");

            m_PreviousQualityPipeline = QualitySettings.renderPipeline;

            m_CaptureFeature = ScriptableObject.CreateInstance<CaptureShadowDataFeature>();
            m_RendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            m_RendererData.rendererFeatures.Add(m_CaptureFeature);
            m_PipelineAsset = UniversalRenderPipelineAsset.Create(m_RendererData);
            m_PipelineAsset.supportsAdditionalLightShadows = true;

            m_TargetTexture = new RenderTexture(64, 64, 24);
            m_CameraGO = new GameObject("AdditionalLightShadowsTestCamera") { hideFlags = HideFlags.HideAndDontSave };
            m_Camera = m_CameraGO.AddComponent<Camera>();
            m_Camera.targetTexture = m_TargetTexture;
            m_CameraGO.AddComponent<UniversalAdditionalCameraData>();
            m_CaptureFeature.targetCamera = m_Camera;

            m_LightGO = new GameObject("AdditionalLightShadowsTestLight") { hideFlags = HideFlags.HideAndDontSave };
            m_LightGO.transform.position = new Vector3(0.0f, 0.0f, 5.0f);
            var light = m_LightGO.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 10.0f;
            light.shadows = LightShadows.Soft;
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

            if (m_LightGO != null)
                Object.DestroyImmediate(m_LightGO);
            if (m_CameraGO != null)
                Object.DestroyImmediate(m_CameraGO);
            if (m_TargetTexture != null)
            {
                m_TargetTexture.Release();
                Object.DestroyImmediate(m_TargetTexture);
            }
            if (m_PipelineAsset != null)
                Object.DestroyImmediate(m_PipelineAsset);
            if (m_RendererData != null)
                Object.DestroyImmediate(m_RendererData);
            if (m_CaptureFeature != null)
                Object.DestroyImmediate(m_CaptureFeature);
        }

        // Forward/PerPixel is the control: it shows the point light reaches the shadow setup at all.
        [TestCase(RenderingMode.Forward, LightRenderingMode.PerPixel, true)]
        [TestCase(RenderingMode.Forward, LightRenderingMode.PerVertex, false)]
        [TestCase(RenderingMode.ForwardPlus, LightRenderingMode.PerVertex, true)]
        [TestCase(RenderingMode.DeferredPlus, LightRenderingMode.PerVertex, true)]
        [TestCase(RenderingMode.ForwardPlus, LightRenderingMode.Disabled, false)]
        [TestCase(RenderingMode.DeferredPlus, LightRenderingMode.Disabled, false)]
        public void PointLightShadows_AreSupported_OnlyWhenAdditionalLightsAreShadedPerPixel(
            RenderingMode renderingMode, LightRenderingMode additionalLightsMode, bool expectedSupported)
        {
            m_RendererData.renderingMode = renderingMode;
            m_PipelineAsset.additionalLightsRenderingMode = additionalLightsMode;
            QualitySettings.renderPipeline = m_PipelineAsset;
            m_PipelineOverridden = true;

            m_Camera.Render();

            Assert.IsTrue(m_CaptureFeature.captured, "The test camera was not rendered by URP.");
            var actualMode = m_CaptureFeature.renderingModeActual;
            if (actualMode != renderingMode)
                Assert.Inconclusive($"{renderingMode} is not supported on this device; URP used {actualMode}.");

            Assert.AreEqual(expectedSupported, m_CaptureFeature.supportsAdditionalLightShadows,
                $"{renderingMode} with {additionalLightsMode} additional lights: the cluster light loop shades " +
                "additional lights per pixel, so it must render their shadows; only the per-vertex loop has none.");
        }
    }
}
