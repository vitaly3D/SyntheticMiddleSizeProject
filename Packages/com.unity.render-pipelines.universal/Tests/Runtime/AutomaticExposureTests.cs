#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Utils;

namespace UnityEngine.Rendering.Universal.Tests
{
    [TestFixture(MeasurementPath.Compute)]
    [TestFixture(MeasurementPath.Fragment)]
    class AutomaticExposureTests
    {
        public enum MeasurementPath
        {
            Compute,
            Fragment,
        }

        // A uniform screen of this luminance meters at EV100 log2(8 * 100 / 12.5) = 6.
        const float k_Luminance = 8f;
        const float k_MeteredEV100 = 6f;
        // The measured exposure is used one render later, so a few renders reach a stable value.
        const int k_RenderCount = 4;
        // A fixed delta time and speed make one step of progressive adaptation predictable.
        const float k_DeltaTime = 0.1f;
        const float k_SpeedDarkToLight = 3f;
        const float k_SpeedLightToDark = 1f;

        const string k_DivideByZeroShaderPath = "Packages/com.unity.render-pipelines.universal/Tests/Runtime/AutomaticExposureDivideByZero.shader";
        const string k_OtherApiKernelsPath = "Packages/com.unity.render-pipelines.universal/Tests/Runtime/AutomaticExposureOtherApiKernels.compute";

        URPExposureSettings m_ExposureSettings;
        bool m_UseExposure;
        RenderTexture m_Target;
        GameObject m_CameraObject;
        GameObject m_QuadObject;
        GameObject m_VolumeObject;
        Material m_Material;
        VolumeProfile m_Profile;
        ExposureVolume m_Exposure;
        readonly List<GameObject> m_OverlayCameraObjects = new();
        GameObject m_OverlayQuadObject;
        Material m_OverlayMaterial;
        Texture2D m_StripeTexture;
        Texture2D m_BorderTexture;
        RenderPipelineAsset m_PreviousRenderPipeline;
        UniversalRenderPipelineAsset m_TestAsset;
        ScriptableRendererData m_TestRendererData;
        OnTilePostProcessFeature m_OnTilePostProcess;
        readonly MeasurementPath m_Path;
        RenderTexture m_RequestTarget;
        UniversalRenderPipelineAutomaticExposureResources m_ExposureResources;
        ComputeShader m_ProjectComputeShader;
        RenderTexture m_ReadoutTarget;
        readonly List<UnityEngine.Object> m_CreatedObjects = new();
        bool m_RealtimeReflectionProbes;

        public AutomaticExposureTests(MeasurementPath path)
        {
            m_Path = path;
        }

        [SetUp]
        public void SetUp()
        {
            m_RealtimeReflectionProbes = QualitySettings.realtimeReflectionProbes;
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
                Assert.Ignore("Automatic exposure requires URP.");
            if (!asset.supportsHDR)
                Assert.Ignore("Automatic exposure requires HDR, which the active URP asset turns off.");
            if (!AutomaticExposurePass.isSupported)
                Assert.Ignore("Automatic exposure is not supported on this platform.");
            bool usesFragmentPath = asset.scriptableRenderer is UniversalRenderer { automaticExposureUsesFragmentPath: true };
            if (m_Path == MeasurementPath.Compute && usesFragmentPath)
                Assert.Ignore("This platform measures the exposure with the fragment shader.");
            if (!GraphicsSettings.TryGetRenderPipelineSettings(out m_ExposureSettings))
                Assert.Ignore("The project has no URP exposure settings.");

            m_UseExposure = m_ExposureSettings.UseExposure;
            m_ExposureSettings.UseExposure = true;

            m_Target = new RenderTexture(64, 64, 24, GraphicsFormat.R16G16B16A16_SFloat);

            m_CameraObject = new GameObject("Automatic Exposure Camera");
            var camera = m_CameraObject.AddComponent<Camera>();
            camera.targetTexture = m_Target;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.orthographic = true;
            camera.orthographicSize = 1f;
            // Only the explicit renders of the tests measure the exposure.
            camera.enabled = false;
            m_CameraObject.AddComponent<UniversalAdditionalCameraData>();

            // Unlit is not pre-exposed, so emit the luminance from a black Lit surface without specular.
            m_Material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m_Material.SetColor("_BaseColor", Color.black);
            m_Material.SetColor("_EmissionColor", new Color(k_Luminance, k_Luminance, k_Luminance, 1f));
            m_Material.EnableKeyword("_EMISSION");
            m_Material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m_Material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m_QuadObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_QuadObject.GetComponent<MeshRenderer>().sharedMaterial = m_Material;
            m_QuadObject.transform.position = new Vector3(0f, 0f, 1f);
            m_QuadObject.transform.localScale = new Vector3(4f, 4f, 1f);

            m_Profile = ScriptableObject.CreateInstance<VolumeProfile>();
            m_Exposure = m_Profile.Add<ExposureVolume>();
            m_Exposure.mode.Override(ExposureVolume.Mode.Automatic);
            m_Exposure.adaptationMode.Override(ExposureVolume.AdaptationMode.Fixed);
            // The default volume profile of the project can set its own Start Exposure.
            m_Exposure.fixedExposure.Override(0f);

            m_VolumeObject = new GameObject("Automatic Exposure Volume");
            var volume = m_VolumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            volume.sharedProfile = m_Profile;

            if (m_Path == MeasurementPath.Fragment && !usesFragmentPath)
                UseFragmentPath();
        }

        [TearDown]
        public void TearDown()
        {
            Time.captureDeltaTime = 0f;
            var debugSettings = UniversalRenderPipelineDebugDisplaySettings.Instance;
            debugSettings.lightingSettings.showExposureReadout = false;
            debugSettings.materialSettings.materialDebugMode = DebugMaterialMode.None;
            QualitySettings.realtimeReflectionProbes = m_RealtimeReflectionProbes;
            if (m_ExposureSettings != null)
                m_ExposureSettings.UseExposure = m_UseExposure;
            // Before the project pipeline is restored, so its renderer gets the compute shader again.
            if (m_ExposureResources != null)
                m_ExposureResources.automaticExposureCS = m_ProjectComputeShader;
            if (m_TestAsset != null)
                QualitySettings.renderPipeline = m_PreviousRenderPipeline;

            foreach (var overlayCameraObject in m_OverlayCameraObjects)
            {
                UnityEngine.Object.DestroyImmediate(overlayCameraObject);
            }
            m_OverlayCameraObjects.Clear();
            UnityEngine.Object.DestroyImmediate(m_StripeTexture);
            UnityEngine.Object.DestroyImmediate(m_BorderTexture);
            UnityEngine.Object.DestroyImmediate(m_TestAsset);
            UnityEngine.Object.DestroyImmediate(m_TestRendererData);
            UnityEngine.Object.DestroyImmediate(m_OnTilePostProcess);
            UnityEngine.Object.DestroyImmediate(m_OverlayQuadObject);
            UnityEngine.Object.DestroyImmediate(m_OverlayMaterial);
            UnityEngine.Object.DestroyImmediate(m_VolumeObject);
            UnityEngine.Object.DestroyImmediate(m_Profile);
            UnityEngine.Object.DestroyImmediate(m_QuadObject);
            UnityEngine.Object.DestroyImmediate(m_Material);
            UnityEngine.Object.DestroyImmediate(m_CameraObject);
            if (m_Target != null)
                m_Target.Release();
            UnityEngine.Object.DestroyImmediate(m_Target);
            if (m_RequestTarget != null)
                m_RequestTarget.Release();
            UnityEngine.Object.DestroyImmediate(m_RequestTarget);
            if (m_ReadoutTarget != null)
                m_ReadoutTarget.Release();
            UnityEngine.Object.DestroyImmediate(m_ReadoutTarget);

            // Reverse order, so materials go before their shaders.
            for (int i = m_CreatedObjects.Count - 1; i >= 0; i--)
            {
                if (m_CreatedObjects[i] is RenderTexture renderTexture)
                    renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(m_CreatedObjects[i]);
            }
            m_CreatedObjects.Clear();
        }

        [Description("A uniform screen converges to the exposure that maps its luminance to the meter's mid grey.")]
        [Test]
        public void Render_UniformLuminance_ConvergesToMeteredExposure()
        {
            var history = Render(k_RenderCount);

            Assert.That(history.isCurrentMeasured, Is.True);
            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("A uniform screen converges to the meter's mid grey after post-processing linearizes the camera color, in Gamma as in Linear color space.")]
        [Test]
        public void Render_UniformLuminance_ConvergesToMidGreyInEitherColorSpace()
        {
            Render(k_RenderCount);

            // Post-processing reads the camera color of a Gamma project as sRGB.
            float luminance = ReadCenterLuminance(m_Target);
            if (QualitySettings.activeColorSpace == ColorSpace.Gamma)
                luminance = Mathf.GammaToLinearSpace(luminance);

            Assert.That(luminance, Is.EqualTo(k_Luminance * Mathf.Pow(2f, -k_MeteredEV100)).Within(2).Percent);
        }

        [Description("Passes injected up to Before Rendering Post Processing, such as a full-screen fog, are part of the image that automatic exposure measures, as in HDRP.")]
        [TestCase(RenderPassEvent.AfterRenderingTransparents)]
        [TestCase(RenderPassEvent.BeforeRenderingPostProcessing)]
        public void Render_InjectedPass_IsMeasured(RenderPassEvent passEvent)
        {
            // Draws the quad again, four times brighter, so the image meters two stops higher.
            var brighterMaterial = new Material(m_Material);
            m_CreatedObjects.Add(brighterMaterial);
            brighterMaterial.SetColor("_EmissionColor", new Color(4f * k_Luminance, 4f * k_Luminance, 4f * k_Luminance, 1f));
            var feature = ScriptableObject.CreateInstance<DrawRendererFeature>();
            m_CreatedObjects.Add(feature);
            feature.drawPass.renderPassEvent = passEvent;
            feature.drawPass.drawnRenderer = m_QuadObject.GetComponent<MeshRenderer>();
            feature.drawPass.material = brighterMaterial;
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.rendererFeatures.Add(feature);
            UseRendererData(rendererData);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -(k_MeteredEV100 + 2f))).Within(1).Percent);
        }

        class DrawRendererFeature : ScriptableRendererFeature
        {
            internal readonly DrawRendererPass drawPass = new DrawRendererPass();

            public override void Create()
            {
            }

            public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
            {
                renderer.EnqueuePass(drawPass);
            }
        }

        class DrawRendererPass : ScriptableRenderPass
        {
            internal Renderer drawnRenderer;
            internal Material material;

            class PassData
            {
                internal Renderer drawnRenderer;
                internal Material material;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();
                using (var builder = renderGraph.AddRasterRenderPass<PassData>("Draw Brighter Quad", out var passData))
                {
                    passData.drawnRenderer = drawnRenderer;
                    passData.material = material;
                    builder.SetRenderAttachment(resourceData.activeColorTexture, 0);
                    builder.SetRenderFunc(static (PassData data, RasterGraphContext context) => context.cmd.DrawRenderer(data.drawnRenderer, data.material, 0, 0));
                }
            }
        }

        [Description("The first frame has no measurement yet, so it is exposed with the fixed exposure.")]
        [Test]
        public void Render_FirstFrame_UsesFixedExposure()
        {
            m_Exposure.fixedExposure.Override(2f);

            var history = Render(1);

            Assert.That(history.isCurrentMeasured, Is.False);
            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -2f)).Within(1).Percent);
        }

        [Description("The measurement writes the next texture, so the passes after it still read the exposure of the previous render.")]
        [Test]
        public void Render_Measurement_KeepsPreviousExposure()
        {
            m_Exposure.fixedExposure.Override(2f);

            var history = Render(2);

            Assert.That(history.hasPreviousFrame, Is.True);
            Assert.That(ReadExposureMultiplier(history.GetPreviousTexture()), Is.EqualTo(Mathf.Pow(2f, -2f)).Within(1).Percent);
        }

        [Description("A positive compensation lowers the exposure value, which brightens the image.")]
        [Test]
        public void Render_Compensation_OffsetsMeteredExposure()
        {
            m_Exposure.compensation.Override(1f);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -(k_MeteredEV100 - 1f))).Within(1).Percent);
        }

        [Description("The exposure value stays within the limits even when the metered value is outside them.")]
        [Test]
        public void Render_LimitMax_ClampsMeteredExposure()
        {
            m_Exposure.limitMax.Override(4f);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -4f)).Within(1).Percent);
        }

        [Description("The exposure value stays within the limits even when the metered value is below them.")]
        [Test]
        public void Render_LimitMin_ClampsMeteredExposure()
        {
            m_Exposure.limitMin.Override(8f);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -8f)).Within(1).Percent);
        }

        [Description("Limits outside the range of the Fixed Exposure clamp to that range, so the exposure stays finite and above zero.")]
        [TestCase(200f, ExposureVolume.k_MaxFixedExposure)]
        [TestCase(-200f, ExposureVolume.k_MinFixedExposure)]
        public void Render_LimitsOutOfRange_ClampToFixedExposureRange(float limit, float clampedEV100)
        {
            m_Exposure.limitMin.Override(limit);
            m_Exposure.limitMax.Override(limit);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -clampedEV100)).Within(1).Percent);
        }

        [Description("Progressive adaptation moves the exposure toward the metered value at the dark to light speed.")]
        [UnityTest]
        public IEnumerator Render_Progressive_AdaptsTowardMeteredExposure()
        {
            UseProgressiveAdaptation();
            yield return null;

            var history = Render(1);

            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -AdaptedEV100(0f, k_MeteredEV100, k_SpeedDarkToLight))).Within(1).Percent);
        }

        [Description("Progressive adaptation moves the exposure toward a darker metered value at the light to dark speed.")]
        [UnityTest]
        public IEnumerator Render_ProgressiveLightToDark_AdaptsTowardMeteredExposure()
        {
            const float startEV100 = 10f;
            UseProgressiveAdaptation();
            m_Exposure.fixedExposure.Override(startEV100);
            yield return null;

            var history = Render(1);

            float adaptedEV100 = AdaptedEV100(startEV100, k_MeteredEV100, k_SpeedLightToDark);
            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -adaptedEV100)).Within(1).Percent);
        }

        [Description("A render that repeats the frame adapts by no time, so the exposure does not move further.")]
        [UnityTest]
        public IEnumerator Render_SameFrame_DoesNotAdaptAgain()
        {
            UseProgressiveAdaptation();
            yield return null;

            var history = Render(2);

            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -AdaptedEV100(0f, k_MeteredEV100, k_SpeedDarkToLight))).Within(1).Percent);
        }

        [Description("A camera cut measures the frame it renders with the fixed exposure, and jumps to the metered value without adapting.")]
        [Test]
        public void Render_ResetHistory_MeasuresWithoutAdapting()
        {
            Render(k_RenderCount);
            m_Exposure.fixedExposure.Override(2f);
            m_Exposure.adaptationMode.Override(ExposureVolume.AdaptationMode.Progressive);
            m_CameraObject.GetComponent<UniversalAdditionalCameraData>().resetHistory = true;

            var history = Render(1);

            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("A camera cut applies the exposure it measures within the cut frame, so the frame shows the metered exposure instead of the fixed one.")]
        [TestCase(1)]
        [TestCase(4)]
        public void Render_ResetHistory_AppliesMeasuredExposureInCutFrame(int msaaSamples)
        {
            m_Target.Release();
            m_Target.antiAliasing = msaaSamples;
            m_Target.Create();
            Render(k_RenderCount);
            m_Exposure.fixedExposure.Override(2f);
            m_CameraObject.GetComponent<UniversalAdditionalCameraData>().resetHistory = true;

            var history = Render(1);

            Assert.That(ReadCenterLuminance(m_Target), Is.EqualTo(k_Luminance * Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
            // The current texture keeps the exposure that the passes before the measurement rendered with, since it becomes
            // the previous exposure of the next frame. The next texture holds the applied exposure.
            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -2f)).Within(1).Percent);
            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("In a camera cut frame, overlay cameras expose their objects with the exposure that their base camera applied.")]
        [Test]
        public void Render_ResetHistory_OverlayCameraUsesAppliedExposure()
        {
            const int overlayLayer = 1;
            const float overlayLuminance = 4f;
            var baseCamera = m_CameraObject.GetComponent<Camera>();
            baseCamera.cullingMask = ~(1 << overlayLayer);

            m_OverlayMaterial = new Material(m_Material);
            m_OverlayMaterial.SetColor("_EmissionColor", new Color(overlayLuminance, overlayLuminance, overlayLuminance, 1f));
            m_OverlayQuadObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_OverlayQuadObject.layer = overlayLayer;
            m_OverlayQuadObject.GetComponent<MeshRenderer>().sharedMaterial = m_OverlayMaterial;
            m_OverlayQuadObject.transform.position = new Vector3(0f, 0f, 1f);

            var overlayCameraObject = new GameObject("Automatic Exposure Overlay Camera");
            m_OverlayCameraObjects.Add(overlayCameraObject);
            var overlayCamera = overlayCameraObject.AddComponent<Camera>();
            overlayCamera.orthographic = true;
            overlayCamera.orthographicSize = 1f;
            overlayCamera.cullingMask = 1 << overlayLayer;
            overlayCameraObject.AddComponent<UniversalAdditionalCameraData>().renderType = CameraRenderType.Overlay;
            var baseCameraData = m_CameraObject.GetComponent<UniversalAdditionalCameraData>();
            baseCameraData.cameraStack.Add(overlayCamera);

            for (int i = 0; i < k_RenderCount; i++)
            {
                baseCamera.Render();
            }

            // The cut frame renders with Start Exposure 2 until the base camera applies the metered exposure.
            m_Exposure.fixedExposure.Override(2f);
            baseCameraData.resetHistory = true;
            baseCamera.Render();

            Assert.That(ReadCenterLuminance(m_Target), Is.EqualTo(overlayLuminance * Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("The frame after a camera cut converts the SSR temporal history from the exposure the cut frame wrote it with.")]
        [UnityTest]
        public IEnumerator Render_ScreenSpaceReflectionTemporalFiltering_FrameAfterCut_ScalesHistoryToCurrentExposure()
        {
            UseScreenSpaceReflection();
            m_Profile.TryGet<ScreenSpaceReflectionVolumeSettings>(out var ssr);
            ssr.temporalFiltering.Override(true);
            ssr.resolution.Override(ScreenSpaceReflectionVolumeSettings.Resolution.Full);
            // Stripes about one pixel wide in the reflection keep the neighborhood box of the filter open, so it does not
            // clamp a stale history.
            m_StripeTexture = new Texture2D(128, 1, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
            var pixels = new Color32[m_StripeTexture.width];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = i % 2 == 0 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            }
            m_StripeTexture.SetPixels32(pixels);
            m_StripeTexture.Apply();
            m_Material.SetTexture("_EmissionMap", m_StripeTexture);

            // The filter keeps 5 % of each frame, so the history needs about a hundred frames to settle.
            const int k_SettleRenderCount = 120;
            for (int i = 0; i < k_SettleRenderCount; i++)
            {
                yield return null;
                Render(1);
            }
            float steadyLuminance = ReadFloorReflectionLuminance(m_Target);

            // The cut frame renders with Start Exposure 0, several stops brighter than the metered exposure.
            m_Exposure.fixedExposure.Override(0f);
            m_CameraObject.GetComponent<UniversalAdditionalCameraData>().resetHistory = true;
            yield return null;
            Render(1);
            yield return null;
            Render(1);

            Assert.That(ReadFloorReflectionLuminance(m_Target), Is.EqualTo(steadyLuminance).Within(5).Percent);
        }

        [Description("A camera cut applies the measured exposure before TAA, so TAA stores the exposure its color has and the next frame continues from the same image.")]
        [UnityTest]
        public IEnumerator Render_ResetHistory_TemporalAAStoresAppliedExposure()
        {
            var cameraData = UseStripedTemporalAA(TemporalAAQuality.VeryLow);
            // TAA updates its history once per frame, so render each frame separately.
            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }
            Color steadyColor = ReadCenterColor(cameraData.historyManager.GetHistoryForRead<TaaHistory>().GetAccumulationTexture());

            m_Exposure.fixedExposure.Override(2f);
            cameraData.resetHistory = true;
            yield return null;
            var history = Render(1);

            var taaHistory = cameraData.historyManager.GetHistoryForRead<TaaHistory>();
            var comparer = new ColorEqualityComparer(0.01f * steadyColor.b);
            Assert.That(ReadCenterColor(taaHistory.GetAccumulationTexture()), Is.EqualTo(steadyColor).Using(comparer));
            float storedExposure = ReadExposureMultiplier(taaHistory.GetAccumulationExposureTexture(0));
            Assert.That(storedExposure, Is.EqualTo(ReadExposureMultiplier(history.GetAppliedTexture())).Within(1).Percent);

            yield return null;
            Render(1);

            var accumulation = cameraData.historyManager.GetHistoryForRead<TaaHistory>().GetAccumulationTexture();
            Assert.That(ReadCenterColor(accumulation), Is.EqualTo(steadyColor).Using(comparer));
        }

        [Description("The 2D Renderer does not run the exposure passes, so its cameras keep no exposure history.")]
        [Test]
        public void Render_Renderer2D_KeepsNoExposureHistory()
        {
            UseRendererData(ScriptableObject.CreateInstance<Renderer2DData>());

            m_CameraObject.GetComponent<Camera>().Render();

            var historyManager = m_CameraObject.GetComponent<UniversalAdditionalCameraData>().historyManager;
            Assert.That(historyManager.GetHistoryForRead<ExposureHistory>(), Is.Null);
        }

        [Description("The Exposure override inspector does not list cameras of the 2D Renderer as fixable, because no fix makes them apply exposure.")]
        [Test]
        public void GetInactiveReason_Renderer2DCamera_IsUnsupportedRenderer()
        {
            UseRendererData(ScriptableObject.CreateInstance<Renderer2DData>());

            var reason = AutomaticExposurePass.GetInactiveReason(m_CameraObject.GetComponent<Camera>());

            Assert.That(reason, Is.EqualTo(AutomaticExposurePass.InactiveReason.UnsupportedRenderer));
        }

        [Description("Turning TAA on allocates its history, which is not a camera cut, so the frame keeps the measured exposure.")]
        [Test]
        public void Render_TemporalAAAllocation_KeepsMeasuredExposure()
        {
            var cameraData = m_CameraObject.GetComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            Render(k_RenderCount);
            m_Exposure.fixedExposure.Override(2f);

            cameraData.antialiasing = AntialiasingMode.TemporalAntiAliasing;
            var history = Render(1);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("Every overlay camera of a stack exposes its objects with the automatic exposure of its base camera.")]
        [TestCase(1)]
        [TestCase(2)]
        public void Render_OverlayCamera_UsesBaseCameraExposure(int overlayCount)
        {
            const int overlayLayer = 1;
            const float overlayLuminance = 4f;
            var baseCamera = m_CameraObject.GetComponent<Camera>();
            baseCamera.cullingMask = ~(1 << overlayLayer);

            m_OverlayMaterial = new Material(m_Material);
            m_OverlayMaterial.SetColor("_EmissionColor", new Color(overlayLuminance, overlayLuminance, overlayLuminance, 1f));
            m_OverlayQuadObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_OverlayQuadObject.layer = overlayLayer;
            m_OverlayQuadObject.GetComponent<MeshRenderer>().sharedMaterial = m_OverlayMaterial;
            m_OverlayQuadObject.transform.position = new Vector3(0f, 0f, 1f);

            // Stacks skip disabled overlay cameras, and URP never renders an overlay camera on its own.
            // Every overlay draws the quad again, so the center shows the exposure of the last one.
            for (int i = 0; i < overlayCount; i++)
            {
                var overlayCameraObject = new GameObject("Automatic Exposure Overlay Camera");
                m_OverlayCameraObjects.Add(overlayCameraObject);
                var overlayCamera = overlayCameraObject.AddComponent<Camera>();
                overlayCamera.orthographic = true;
                overlayCamera.orthographicSize = 1f;
                overlayCamera.cullingMask = 1 << overlayLayer;
                var overlayCameraData = overlayCameraObject.AddComponent<UniversalAdditionalCameraData>();
                overlayCameraData.renderType = CameraRenderType.Overlay;
                m_CameraObject.GetComponent<UniversalAdditionalCameraData>().cameraStack.Add(overlayCamera);
            }

            // Every camera of the stack advances the history version, so Render() could not read the history afterwards.
            for (int i = 0; i < k_RenderCount; i++)
            {
                baseCamera.Render();
            }

            Assert.That(ReadCenterLuminance(m_Target), Is.EqualTo(overlayLuminance * Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        // Very High filters the center color across the stripes, so it is left out.
        [Description("TAA scales its history to the exposure of the current frame, so its output follows an exposure change at once.")]
        [UnityTest]
        public IEnumerator Render_TemporalAA_ScalesHistoryToCurrentExposure(
            [Values(TemporalAAQuality.VeryLow, TemporalAAQuality.Medium, TemporalAAQuality.High)] TemporalAAQuality quality)
        {
            var cameraData = UseStripedTemporalAA(quality);
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);
            m_Exposure.fixedExposure.Override(2f);

            // TAA updates its history once per frame, so render each frame separately.
            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }

            m_Exposure.fixedExposure.Override(0f);
            yield return null;
            Render(1);

            var accumulation = cameraData.historyManager.GetHistoryForRead<TaaHistory>().GetAccumulationTexture();
            Assert.That(ReadCenterColor(accumulation), Is.EqualTo(new Color(0f, 0f, k_Luminance, 1f)).Using(new ColorEqualityComparer(0.01f * k_Luminance)));
        }

        [Description("A second render within a frame advances the exposure history but keeps the TAA history, so TAA scales its history from the exposure it was written with.")]
        [UnityTest]
        public IEnumerator Render_TemporalAA_SameFrame_ScalesHistoryFromItsExposure()
        {
            var cameraData = UseStripedTemporalAA(TemporalAAQuality.VeryLow);
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);
            m_Exposure.fixedExposure.Override(2f);

            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }

            // This render sees the exposure change, but the history stays the one written at EV100 2.
            m_Exposure.fixedExposure.Override(0f);
            Render(1);
            yield return null;
            Render(1);

            // The camera target is clamped by the LDR color grading, so read the TAA output from the history.
            var accumulation = cameraData.historyManager.GetHistoryForRead<TaaHistory>().GetAccumulationTexture();
            Assert.That(ReadCenterColor(accumulation), Is.EqualTo(new Color(0f, 0f, k_Luminance, 1f)).Using(new ColorEqualityComparer(0.01f * k_Luminance)));
        }

        [Description("SSR before opaques reflects last frame's color, so it scales that color to the exposure of the current frame.")]
        [UnityTest]
        public IEnumerator Render_ScreenSpaceReflection_ScalesLastFrameColorToCurrentExposure()
        {
            const float k_ChangedEV100 = 3f;
            UseScreenSpaceReflection();
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);

            // SSR before opaques needs a color history, which the first render does not have.
            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }

            m_Exposure.fixedExposure.Override(k_ChangedEV100);
            yield return null;
            Render(1);
            float changedLuminance = ReadCenterLuminance(m_Target);

            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }
            float steadyLuminance = ReadCenterLuminance(m_Target);

            // The floor shows the reflected quad, which is brighter than the environment reflection.
            Assert.That(steadyLuminance, Is.GreaterThan(0.5f * k_Luminance * Mathf.Pow(2f, -k_ChangedEV100)));
            Assert.That(changedLuminance, Is.EqualTo(steadyLuminance).Within(2).Percent);
        }

        [Description("SSR before opaques clamps the reflected color after it scales last frame's color to the current exposure.")]
        [UnityTest]
        public IEnumerator Render_ScreenSpaceReflection_ClampsReflectedColorAtCurrentExposure()
        {
            const float k_MaxColorValue = 0.25f;
            UseScreenSpaceReflection();
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);
            m_Profile.TryGet(out ScreenSpaceReflectionVolumeSettings ssr);
            ssr.clampReflectedColor.Override(true);
            ssr.maxColorValue.Override(k_MaxColorValue);

            // The quad is pre-exposed to 1 at EV100 3 and to 8 at EV100 0, both above the clamp.
            m_Exposure.fixedExposure.Override(3f);
            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }

            m_Exposure.fixedExposure.Override(0f);
            yield return null;
            Render(1);
            float changedLuminance = ReadCenterLuminance(m_Target);

            for (int i = 0; i < k_RenderCount; i++)
            {
                yield return null;
                Render(1);
            }
            float steadyLuminance = ReadCenterLuminance(m_Target);

            Assert.That(steadyLuminance, Is.EqualTo(k_MaxColorValue).Within(2).Percent);
            Assert.That(changedLuminance, Is.EqualTo(steadyLuminance).Within(2).Percent);
        }

        [Description("The frame after a camera cut converts last frame's color from the exposure it was rendered with.")]
        [UnityTest]
        public IEnumerator Render_ScreenSpaceReflection_FrameAfterCut_ScalesLastFrameColorToCurrentExposure()
        {
            UseScreenSpaceReflection();
            for (int i = 0; i < 16; i++)
            {
                yield return null;
                Render(1);
            }
            float steadyLuminance = ReadCenterLuminance(m_Target);

            // The cut frame renders with Start Exposure 0, about 4 stops brighter than the metered exposure.
            m_Exposure.fixedExposure.Override(0f);
            m_CameraObject.GetComponent<UniversalAdditionalCameraData>().resetHistory = true;
            yield return null;
            Render(1);
            yield return null;
            Render(1);

            Assert.That(ReadCenterLuminance(m_Target), Is.EqualTo(steadyLuminance).Within(5).Percent);
        }

        [Description("SSR temporal filtering blends a history written with last frame's exposure, so it scales that history to the exposure of the current frame.")]
        [UnityTest]
        public IEnumerator Render_ScreenSpaceReflectionTemporalFiltering_ScalesHistoryToCurrentExposure()
        {
            const float k_ChangedEV100 = 3f;
            UseScreenSpaceReflection();
            m_Profile.TryGet<ScreenSpaceReflectionVolumeSettings>(out var ssr);
            ssr.temporalFiltering.Override(true);
            ssr.resolution.Override(ScreenSpaceReflectionVolumeSettings.Resolution.Full);
            // Stripes about one pixel wide in the reflection keep the neighborhood box of the filter open, so it does not
            // clamp a stale history.
            m_StripeTexture = new Texture2D(128, 1, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
            var pixels = new Color32[m_StripeTexture.width];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = i % 2 == 0 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            }
            m_StripeTexture.SetPixels32(pixels);
            m_StripeTexture.Apply();
            m_Material.SetTexture("_EmissionMap", m_StripeTexture);
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);

            // The filter keeps 5 % of each frame, so the history needs about a hundred frames to settle.
            const int k_SettleRenderCount = 120;
            for (int i = 0; i < k_SettleRenderCount; i++)
            {
                yield return null;
                Render(1);
            }

            m_Exposure.fixedExposure.Override(k_ChangedEV100);
            yield return null;
            Render(1);
            float changedLuminance = ReadFloorReflectionLuminance(m_Target);

            for (int i = 0; i < k_SettleRenderCount; i++)
            {
                yield return null;
                Render(1);
            }
            float steadyLuminance = ReadFloorReflectionLuminance(m_Target);

            Assert.That(steadyLuminance, Is.GreaterThan(0.25f * k_Luminance * Mathf.Pow(2f, -k_ChangedEV100)));
            Assert.That(changedLuminance, Is.EqualTo(steadyLuminance).Within(2).Percent);
        }

        [Description("Without exposure, TAA keeps no exposure for its history, so it does not need a device that renders to RG32F.")]
        [Test]
        public void Render_TemporalAAWithoutExposure_AllocatesNoExposureTexture()
        {
            var cameraData = UseStripedTemporalAA(TemporalAAQuality.VeryLow);
            m_ExposureSettings.UseExposure = false;

            m_CameraObject.GetComponent<Camera>().Render();

            var history = cameraData.historyManager.GetHistoryForRead<TaaHistory>();
            Assert.That(history.GetAccumulationTexture(), Is.Not.Null);
            Assert.That(history.GetAccumulationExposureTexture(0), Is.Null);
        }

        [Description("A Tile-Only renderer keeps the camera color in tile memory, so its cameras keep the fixed exposure.")]
        [Test]
        public void Render_TileOnlyRenderer_KeepsFixedExposure()
        {
            if (Display.main.requiresSrgbBlitToBackbuffer)
                Assert.Ignore("Tile-Only Mode falls back to normal rendering when the display requires an sRGB present blit.");

            m_Exposure.fixedExposure.Override(2f);
            UseTileOnlyRenderer();

            var history = Render(k_RenderCount);

            Assert.That(history.isCurrentMeasured, Is.False);
            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -2f)).Within(1).Percent);
        }

        [Description("Render requests keep the exposure of the camera, so the views they capture share one exposure and the camera adapts from its own renders.")]
        [UnityTest]
        public IEnumerator SubmitRenderRequest_KeepsCameraExposure()
        {
            var history = Render(k_RenderCount);
            UseProgressiveAdaptation();
            // Four times brighter, so the scene meters two stops higher.
            m_Material.SetColor("_EmissionColor", new Color(4f * k_Luminance, 4f * k_Luminance, 4f * k_Luminance, 1f));
            m_RequestTarget = new RenderTexture(m_Target.descriptor);
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = m_RequestTarget };
            var camera = m_CameraObject.GetComponent<Camera>();
            yield return null;

            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderPipeline.SubmitRenderRequest(camera, request);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);

            Render(1);

            float adaptedEV100 = AdaptedEV100(k_MeteredEV100, k_MeteredEV100 + 2f, k_SpeedDarkToLight);
            Assert.That(ReadExposureMultiplier(history.GetNextTexture()), Is.EqualTo(Mathf.Pow(2f, -adaptedEV100)).Within(1).Percent);
        }

        // The view is two stops brighter around a dark center that covers about half of it. Every pixel weighs the
        // same in Average, and the dark center weighs more in Center Weighted, so it meters lower.
        [Description("The metering mode of the volume sets how the pixels of the frame weigh in the measurement.")]
        [TestCase(ExposureVolume.MeteringMode.Average, 6.97f)]
        [TestCase(ExposureVolume.MeteringMode.CenterWeighted, 6.79f)]
        public void Render_BrightBorder_MetersByMeteringMode(ExposureVolume.MeteringMode meteringMode, float meteredEV100)
        {
            UseBrightBorder();
            m_Exposure.meteringMode.Override(meteringMode);

            var history = Render(k_RenderCount);

            Assert.That(-Mathf.Log(ReadExposureMultiplier(history.GetCurrentTexture()), 2f), Is.EqualTo(meteredEV100).Within(0.03f));
        }

        [Description("Volumes that do not set the metering mode meter center-weighted, as before the metering mode existed.")]
        [Test]
        public void Render_BrightBorder_DefaultsToCenterWeighted()
        {
            UseBrightBorder();

            var history = Render(k_RenderCount);

            Assert.That(-Mathf.Log(ReadExposureMultiplier(history.GetCurrentTexture()), 2f), Is.EqualTo(6.79f).Within(0.03f));
        }

        // The shorter side of the view is 85 grid texels, which do not fill the last reduction group of either path. Along
        // both of its ends, a band of 5 grid texels is two stops brighter, and Average weighs every texel the same.
        [Description("The measurement covers the whole view of a camera target that is not square.")]
        [TestCase(256, 170)]
        [TestCase(170, 256)]
        public void Render_NonSquareTarget_MetersWholeView(int width, int height)
        {
            const int k_BandSize = 10;
            UseTarget(width, height);
            var bandTexture = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point };
            m_CreatedObjects.Add(bandTexture);
            int shortSide = Mathf.Min(width, height);
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int position = width < height ? x : y;
                    bool isBand = position < k_BandSize || position >= shortSide - k_BandSize;
                    pixels[y * width + x] = isBand ? Color.white : new Color(0.25f, 0.25f, 0.25f, 1f);
                }
            }
            bandTexture.SetPixels(pixels);
            bandTexture.Apply();
            m_Material.SetTexture("_EmissionMap", bandTexture);
            m_Material.SetColor("_EmissionColor", new Color(4f * k_Luminance, 4f * k_Luminance, 4f * k_Luminance, 1f));
            m_Exposure.meteringMode.Override(ExposureVolume.MeteringMode.Average);

            var history = Render(k_RenderCount);

            float bandFraction = 2f * k_BandSize / shortSide;
            Assert.That(-Mathf.Log(ReadExposureMultiplier(history.GetCurrentTexture()), 2f), Is.EqualTo(k_MeteredEV100 + 2f * bandFraction).Within(0.03f));
        }

        [Description("The fragment path samples the same points with the same weights as the compute path, so both measure the same value.")]
        [Test]
        public void Render_NonUniformLuminance_FragmentPathMatchesComputePath([Values] ExposureVolume.MeteringMode meteringMode)
        {
            if (m_Path != MeasurementPath.Compute)
                Assert.Ignore("Compares the fragment path with the compute path.");

            m_Exposure.meteringMode.Override(meteringMode);
            UseGradient();
            UseRendererData(ScriptableObject.CreateInstance<UniversalRendererData>());
            float computeEV100 = -Mathf.Log(ReadExposureMultiplier(Render(k_RenderCount).GetCurrentTexture()), 2f);

            UseFragmentPath();
            float fragmentEV100 = -Mathf.Log(ReadExposureMultiplier(Render(k_RenderCount).GetCurrentTexture()), 2f);

            Assert.That(fragmentEV100, Is.EqualTo(computeEV100).Within(0.01f));
        }

        [Description("One pixel that a shader renders as infinite or NaN does not replace the measured exposure of the rest of the screen.")]
        [Test]
        public void Render_NonFinitePixel_KeepsMeasuredExposure([Values(float.PositiveInfinity, float.NaN)] float pixelValue)
        {
            // One pixel of the 64x64 target, off center.
            const int pixel = 12;
            const float pixelSize = 2f / 64f;
            const float pixelCenter = -1f + (pixel + 0.5f) * pixelSize;

            bool allowAsyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(k_DivideByZeroShaderPath);
            var material = new Material(shader);
            var pixelObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            try
            {
                // 1 / 0 is infinite and 0 / 0 is NaN.
                material.SetFloat("_Numerator", float.IsNaN(pixelValue) ? 0f : 1f);
                material.SetFloat("_Denominator", 0f);
                pixelObject.GetComponent<MeshRenderer>().sharedMaterial = material;
                pixelObject.transform.position = new Vector3(pixelCenter, pixelCenter, 0.5f);
                pixelObject.transform.localScale = new Vector3(pixelSize, pixelSize, 1f);

                var history = Render(k_RenderCount);

                float renderedValue = ReadColor(m_Target, pixel, pixel).g;
                bool isRenderedValueNonFinite = float.IsNaN(pixelValue) ? float.IsNaN(renderedValue) : float.IsPositiveInfinity(renderedValue);
                Assert.That(isRenderedValueNonFinite, Is.True, $"The camera rendered {renderedValue} instead of {pixelValue}.");
                Assert.That(-Mathf.Log(ReadExposureMultiplier(history.GetCurrentTexture()), 2f), Is.EqualTo(k_MeteredEV100).Within(0.05f));
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = allowAsyncCompilation;
                UnityEngine.Object.DestroyImmediate(pixelObject);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Description("A frame where every sample is infinite or NaN has nothing to measure, so the exposure stays where it is.")]
        [Test]
        public void Render_AllPixelsNonFinite_KeepsCurrentExposure([Values(float.PositiveInfinity, float.NaN)] float pixelValue)
        {
            m_Exposure.fixedExposure.Override(2f);

            bool allowAsyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(k_DivideByZeroShaderPath);
            var material = new Material(shader);
            var screenObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            try
            {
                material.SetFloat("_Numerator", float.IsNaN(pixelValue) ? 0f : 1f);
                material.SetFloat("_Denominator", 0f);
                screenObject.GetComponent<MeshRenderer>().sharedMaterial = material;
                screenObject.transform.position = new Vector3(0f, 0f, 0.5f);
                screenObject.transform.localScale = new Vector3(2f, 2f, 1f);

                var history = Render(k_RenderCount);

                Assert.That(history.isCurrentMeasured, Is.True);
                Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -2f)).Within(1).Percent);
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = allowAsyncCompilation;
                UnityEngine.Object.DestroyImmediate(screenObject);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // A device that runs compute shaders measures with the fragment shader when the compute kernels are not compiled
        // for its graphics API, as on GLES and WebGPU. A renderer created with such kernels takes that path.
        void UseFragmentPath()
        {
            if (!SystemInfo.IsFormatSupported(GraphicsFormat.R16G16_SFloat, GraphicsFormatUsage.Render) ||
                !SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.Render))
                Assert.Ignore("This platform cannot render the textures of the fragment path.");

            m_ExposureResources = GraphicsSettings.GetRenderPipelineSettings<UniversalRenderPipelineAutomaticExposureResources>();
            m_ProjectComputeShader = m_ExposureResources.automaticExposureCS;
            m_ExposureResources.automaticExposureCS = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(k_OtherApiKernelsPath);
            UseRendererData(ScriptableObject.CreateInstance<UniversalRendererData>());

            var asset = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            Assert.That(asset.scriptableRenderer is UniversalRenderer { automaticExposureUsesFragmentPath: true }, Is.True);
        }

        // Luminance from 1/16 to 48 on a target larger than the grid, so the bilinear taps matter, with a grid that does not
        // fill the reduction groups. Its EV100 is not linear across the view, so the metering modes measure different values.
        void UseGradient()
        {
            UseTarget(301, 173);
            var gradient = new Texture2D(m_Target.width, m_Target.height, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point };
            m_CreatedObjects.Add(gradient);
            var pixels = new Color[gradient.width * gradient.height];
            for (int y = 0; y < gradient.height; y++)
            {
                for (int x = 0; x < gradient.width; x++)
                {
                    float position = (float)x / (gradient.width - 1);
                    float luminance = Mathf.Pow(2f, 8f * position * position - 4f) * (1 + y % 3);
                    pixels[y * gradient.width + x] = new Color(luminance, luminance, luminance, 1f);
                }
            }
            gradient.SetPixels(pixels);
            gradient.Apply();
            m_Material.SetTexture("_EmissionMap", gradient);
            m_Material.SetColor("_EmissionColor", Color.white);
        }

        // On-Tile Post Processing lets the Tile-Only renderer render in HDR, which automatic exposure needs.
        void UseTileOnlyRenderer()
        {
            m_OnTilePostProcess = ScriptableObject.CreateInstance<OnTilePostProcessFeature>();
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.postProcessData = null;
            rendererData.rendererFeatures.Add(m_OnTilePostProcess);
            rendererData.tileOnlyMode = true;
            UseRendererData(rendererData);
        }

        // The renderer of the project may have no Post-process Data, which skips TAA even when the camera requests it.
        void UsePostProcessingRenderer()
        {
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.postProcessData = PostProcessData.GetDefaultPostProcessData();
            UseRendererData(rendererData);
        }

        // A mirror floor reflects the quad at the center of the view. SSR skips orthographic cameras, and reads the
        // intermediate camera color, which a camera rendering straight to its target does not have.
        void UseScreenSpaceReflection()
        {
            var ssrFeature = ScriptableObject.CreateInstance<ScreenSpaceReflectionRendererFeature>();
            m_CreatedObjects.Add(ssrFeature);
            var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            rendererData.intermediateTextureMode = IntermediateTextureMode.Always;
            rendererData.rendererFeatures.Add(ssrFeature);
            UseRendererData(rendererData);

            var ssr = m_Profile.Add<ScreenSpaceReflectionVolumeSettings>();
            ssr.mode.Override(ScreenSpaceReflectionVolumeSettings.ReflectionMode.OpaquesOnly);
            // Short linear steps with a thick tolerance hit the quad on every platform.
            ssr.marchingMethod.Override(ScreenSpaceReflectionVolumeSettings.MarchingMethod.Linear);
            ssr.maxRayLength.Override(5f);
            ssr.objectThickness.Override(0.5f);
            ssr.temporalFiltering.Override(false);

            var camera = m_CameraObject.GetComponent<Camera>();
            camera.orthographic = false;
            camera.fieldOfView = 60f;
            m_CameraObject.transform.SetPositionAndRotation(new Vector3(0f, 1f, 0f), Quaternion.Euler(20f, 0f, 0f));

            m_QuadObject.transform.position = new Vector3(0f, 1f, 4f);
            m_QuadObject.transform.localScale = new Vector3(8f, 4f, 1f);
            // SSR reprojects last frame's color with the motion vectors, which must not move these static objects.
            m_QuadObject.GetComponent<MeshRenderer>().motionVectorGenerationMode = MotionVectorGenerationMode.Camera;

            var floorMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m_CreatedObjects.Add(floorMaterial);
            floorMaterial.SetColor("_BaseColor", Color.white);
            floorMaterial.SetFloat("_Metallic", 1f);
            floorMaterial.SetFloat("_Smoothness", 1f);
            var floorObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_CreatedObjects.Add(floorObject);
            floorObject.GetComponent<MeshRenderer>().sharedMaterial = floorMaterial;
            floorObject.GetComponent<MeshRenderer>().motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            floorObject.transform.SetPositionAndRotation(new Vector3(0f, 0f, 2f), Quaternion.Euler(90f, 0f, 0f));
            floorObject.transform.localScale = new Vector3(8f, 8f, 1f);
        }

        UniversalAdditionalCameraData UseStripedTemporalAA(TemporalAAQuality quality)
        {
            UsePostProcessingRenderer();

            // Stripes one pixel wide put dark pixels around every lit pixel, so the TAA color box does not clamp a stale history.
            // From Medium up TAA works in YCoCg, and blue stripes keep the chroma of the box open too.
            m_StripeTexture = new Texture2D(m_Target.width, m_Target.height, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
            var pixels = new Color32[m_Target.width * m_Target.height];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = i % 2 == 0 ? new Color32(0, 0, 255, 255) : new Color32(0, 0, 0, 255);
            }
            m_StripeTexture.SetPixels32(pixels);
            m_StripeTexture.Apply();
            m_Material.SetTexture("_EmissionMap", m_StripeTexture);
            // The quad covers the view exactly, so every pixel samples one texel. Without object motion vectors, the
            // rescale does not offset where TAA reads its history.
            m_QuadObject.transform.localScale = new Vector3(2f, 2f, 1f);
            m_QuadObject.GetComponent<MeshRenderer>().motionVectorGenerationMode = MotionVectorGenerationMode.Camera;

            var cameraData = m_CameraObject.GetComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.TemporalAntiAliasing;
            cameraData.taaSettings.quality = quality;
            cameraData.taaSettings.jitterScale = 0f;
            // The default variance clamp narrows the box below the lit stripes.
            cameraData.taaSettings.varianceClampScale = 10f;
            return cameraData;
        }

        // The quad covers the view exactly, with a center square at k_MeteredEV100 inside a border two stops brighter.
        void UseBrightBorder()
        {
            const int k_HalfDarkSize = 23;
            m_BorderTexture = new Texture2D(m_Target.width, m_Target.height, TextureFormat.RGBAHalf, false, true) { filterMode = FilterMode.Point };
            var pixels = new Color[m_Target.width * m_Target.height];
            for (int y = 0; y < m_Target.height; y++)
            {
                for (int x = 0; x < m_Target.width; x++)
                {
                    bool isDark = Mathf.Abs(x + 0.5f - m_Target.width / 2) < k_HalfDarkSize && Mathf.Abs(y + 0.5f - m_Target.height / 2) < k_HalfDarkSize;
                    pixels[y * m_Target.width + x] = isDark ? new Color(0.25f, 0.25f, 0.25f, 1f) : Color.white;
                }
            }
            m_BorderTexture.SetPixels(pixels);
            m_BorderTexture.Apply();
            m_Material.SetTexture("_EmissionMap", m_BorderTexture);
            m_Material.SetColor("_EmissionColor", new Color(4f * k_Luminance, 4f * k_Luminance, 4f * k_Luminance, 1f));
            m_QuadObject.transform.localScale = new Vector3(2f, 2f, 1f);
        }

        // Replaces the 64x64 camera target, and scales the quad to cover the new view exactly.
        void UseTarget(int width, int height)
        {
            var camera = m_CameraObject.GetComponent<Camera>();
            camera.targetTexture = null;
            m_Target.Release();
            UnityEngine.Object.DestroyImmediate(m_Target);
            m_Target = new RenderTexture(width, height, 24, GraphicsFormat.R16G16B16A16_SFloat);
            camera.targetTexture = m_Target;
            m_QuadObject.transform.localScale = new Vector3(2f * width / height, 2f, 1f);
        }

        // The renderer reads the automatic exposure resources when it is created. A later call replaces the earlier asset.
        void UseRendererData(ScriptableRendererData rendererData)
        {
            var previousAsset = m_TestAsset;
            var previousRendererData = m_TestRendererData;
            if (previousAsset == null)
                m_PreviousRenderPipeline = QualitySettings.renderPipeline;

            m_TestRendererData = rendererData;
            m_TestAsset = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            m_TestAsset.m_RendererDataList[0] = rendererData;
            m_TestAsset.supportsHDR = true;
            QualitySettings.renderPipeline = m_TestAsset;

            UnityEngine.Object.DestroyImmediate(previousAsset);
            UnityEngine.Object.DestroyImmediate(previousRendererData);
        }

        void UseProgressiveAdaptation()
        {
            m_Exposure.adaptationMode.Override(ExposureVolume.AdaptationMode.Progressive);
            m_Exposure.adaptationSpeedDarkToLight.Override(k_SpeedDarkToLight);
            m_Exposure.adaptationSpeedLightToDark.Override(k_SpeedLightToDark);
            Time.captureDeltaTime = k_DeltaTime;
        }

        // One step of the exponential adaptation from an exposure value toward the metered one.
        static float AdaptedEV100(float startEV100, float meteredEV100, float speed)
        {
            return startEV100 + (meteredEV100 - startEV100) * (1f - Mathf.Pow(2f, -k_DeltaTime * speed));
        }

        [Description("With the exposure readout on, the measurement writes the current, measured and target EV100 to the debug data texture.")]
        [Test]
        public void Render_ExposureReadout_WritesDebugData()
        {
            m_Exposure.compensation.Override(1f);
            SetExposureReadout(true);

            var history = Render(k_RenderCount);

            Assert.That(history.debugDataFrame, Is.EqualTo(Time.frameCount));
            var data = ReadDebugData(history.GetDebugDataTexture());
            Assert.That(data.x, Is.EqualTo(k_MeteredEV100 - 1f).Within(0.05f));
            Assert.That(data.y, Is.EqualTo(k_MeteredEV100).Within(0.05f));
            Assert.That(data.z, Is.EqualTo(k_MeteredEV100 - 1f).Within(0.05f));
            Assert.That(data.w, Is.EqualTo(1f));
        }

        [Description("The target EV100 in the debug data is before the limits, so the readout can show that the limits clamp it.")]
        [Test]
        public void Render_ExposureReadout_TargetIsBeforeLimits()
        {
            m_Exposure.limitMax.Override(4f);
            SetExposureReadout(true);

            var history = Render(k_RenderCount);

            var data = ReadDebugData(history.GetDebugDataTexture());
            Assert.That(data.x, Is.EqualTo(4f).Within(0.05f));
            Assert.That(data.z, Is.EqualTo(k_MeteredEV100).Within(0.05f));
        }

        [Description("Without the exposure readout, the measurement does not write debug data.")]
        [Test]
        public void Render_ExposureReadoutOff_DoesNotWriteDebugData()
        {
            var history = Render(k_RenderCount);

            Assert.That(history.debugDataFrame, Is.EqualTo(-1));
        }

        [Description("The exposure readout only shows the exposure, so turning it on does not change the measured exposure.")]
        [Test]
        public void Render_ExposureReadout_KeepsMeasuredExposure()
        {
            SetExposureReadout(true);

            var history = Render(k_RenderCount);

            Assert.That(ReadExposureMultiplier(history.GetCurrentTexture()), Is.EqualTo(Mathf.Pow(2f, -k_MeteredEV100)).Within(1).Percent);
        }

        [Description("The exposure readout draws its panel at the top left of the camera output and leaves the rest of the image as it is.")]
        [Test]
        public void Render_ExposureReadout_DrawsPanelAtTopLeft()
        {
            var scene = RenderReadoutTarget(false);
            var readout = RenderReadoutTarget(true);

            Assert.That(scene.topLeft.g, Is.GreaterThan(0f));
            Assert.That(readout.topLeft.g, Is.LessThan(0.5f * scene.topLeft.g));
            Assert.That(readout.bottomLeft.g, Is.EqualTo(scene.bottomLeft.g).Within(1).Percent);
        }

        [Description("Material debug modes replace the lit image, so the exposure readout is not drawn over them.")]
        [Test]
        public void Render_ExposureReadoutWithMaterialDebugMode_DoesNotDrawPanel()
        {
            UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings.materialDebugMode = DebugMaterialMode.Emission;
            var scene = RenderReadoutTarget(false);
            var readout = RenderReadoutTarget(true);

            Assert.That(readout.topLeft.g, Is.EqualTo(scene.topLeft.g).Within(1).Percent);
        }

        [Description("The Rendering Debugger shows the status in a message box, which wraps long reasons, and marks the reasons that need a fix as warnings like the panel on screen.")]
        [Test]
        public void ExposureStatus_InactiveReason_ShowsMessageBoxWithSeverity()
        {
            var status = DebugDisplaySettingsLighting.WidgetFactory.CreateExposureStatus(UniversalRenderPipelineDebugDisplaySettings.Instance.lightingSettings);
            var camera = m_CameraObject.GetComponent<Camera>();
            SetExposureReadout(true);

            // The message boxes read the status when asked, so each state is checked right after its render.
            camera.allowHDR = false;
            Render(1);
            var warning = GetVisibleMessageBox(status);
            Assert.That(warning.style, Is.EqualTo(DebugUI.MessageBox.Style.Warning));
            Assert.That(warning.message, Does.Contain("HDR"));

            camera.allowHDR = true;
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);
            Render(1);
            var information = GetVisibleMessageBox(status);
            Assert.That(information.style, Is.EqualTo(DebugUI.MessageBox.Style.Info));
            Assert.That(information.message, Does.Contain("Fixed mode"));
        }

        [Description("With the readout on, an overlay camera over a base camera without automatic exposure uses the fixed exposure of its own volumes.")]
        [Test]
        public void Render_ExposureReadoutWithFixedOverlayCamera_UsesOverlayExposure()
        {
            const int overlayLayer = 1;
            const int overlayVolumeLayer = 2;
            const float overlayFixedEV100 = 5f;
            m_Exposure.mode.Override(ExposureVolume.Mode.Fixed);
            m_Exposure.fixedExposure.Override(2f);
            var baseCamera = UseReadoutTarget();
            baseCamera.cullingMask = ~(1 << overlayLayer);

            var overlayExposure = AddExposureVolume(overlayVolumeLayer);
            overlayExposure.mode.Override(ExposureVolume.Mode.Fixed);
            overlayExposure.fixedExposure.Override(overlayFixedEV100);

            m_OverlayMaterial = new Material(m_Material);
            m_OverlayQuadObject = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_OverlayQuadObject.layer = overlayLayer;
            m_OverlayQuadObject.GetComponent<MeshRenderer>().sharedMaterial = m_OverlayMaterial;
            m_OverlayQuadObject.transform.position = new Vector3(0f, 0f, 1f);

            var overlayCameraObject = new GameObject("Exposure Readout Overlay Camera");
            m_OverlayCameraObjects.Add(overlayCameraObject);
            var overlayCamera = overlayCameraObject.AddComponent<Camera>();
            overlayCamera.orthographic = true;
            overlayCamera.orthographicSize = 1f;
            overlayCamera.cullingMask = 1 << overlayLayer;
            var overlayCameraData = overlayCameraObject.AddComponent<UniversalAdditionalCameraData>();
            overlayCameraData.renderType = CameraRenderType.Overlay;
            overlayCameraData.volumeLayerMask = 1 << overlayVolumeLayer;
            m_CameraObject.GetComponent<UniversalAdditionalCameraData>().cameraStack.Add(overlayCamera);
            SetExposureReadout(true);

            baseCamera.Render();

            Assert.That(ReadCenterLuminance(m_ReadoutTarget), Is.EqualTo(k_Luminance * Mathf.Pow(2f, -overlayFixedEV100)).Within(1).Percent);
        }

        [Description("The exposure readout only draws over the image, so the scene renders with the same shader variants as without it.")]
        [Test]
        public void Render_ExposureReadout_KeepsSceneShaderVariants()
        {
            bool allowAsyncCompilation = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var shader = UnityEditor.ShaderUtil.CreateShaderAsset(k_DebugDisplayProbeShader);
                m_CreatedObjects.Add(shader);
                var material = new Material(shader);
                // Split graphics jobs can still draw the loading shader while the variant compiles.
                UnityEditor.ShaderUtil.CompilePass(material, 0, true);
                m_CreatedObjects.Add(material);
                m_QuadObject.GetComponent<MeshRenderer>().sharedMaterial = material;

                var scene = RenderReadoutTarget(false);
                var readout = RenderReadoutTarget(true);

                Assert.That(scene.bottomLeft, Is.EqualTo(Color.green).Using(new ColorEqualityComparer(0.01f)));
                Assert.That(readout.bottomLeft, Is.EqualTo(Color.green).Using(new ColorEqualityComparer(0.01f)));
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = allowAsyncCompilation;
            }
        }

        [Description("Reflection probes capture the scene for reflections, so the exposure readout is not drawn into them.")]
        [UnityTest]
        public IEnumerator RenderProbe_ExposureReadout_DoesNotDrawPanel()
        {
            const int maxFrames = 30;
            QualitySettings.realtimeReflectionProbes = true;
            var probeObject = new GameObject("Exposure Readout Probe");
            m_CreatedObjects.Add(probeObject);
            var probe = probeObject.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.NoTimeSlicing;
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = Color.black;
            // Without objects every face stays black, so any lit pixel comes from the readout.
            probe.cullingMask = 0;
            var target = new RenderTexture(64, 64, 16, GraphicsFormat.R16G16B16A16_SFloat) { dimension = TextureDimension.Cube };
            m_CreatedObjects.Add(target);
            SetExposureReadout(true);

            int renderId = probe.RenderProbe(target);
            for (int i = 0; i < maxFrames && !probe.IsFinishedRendering(renderId); i++)
            {
                yield return null;
            }
            bool isFinished = probe.IsFinishedRendering(renderId);
            float max = ReadCubemapMax(target);

            // Culling keeps a probe destroyed by the teardown until the next frame, which breaks the renders of the next test.
            probeObject.SetActive(false);
            yield return null;

            Assert.That(isFinished, Is.True);
            Assert.That(max, Is.EqualTo(0f));
        }

        static void SetExposureReadout(bool enabled)
        {
            UniversalRenderPipelineDebugDisplaySettings.Instance.lightingSettings.showExposureReadout = enabled;
        }

        static DebugUI.MessageBox GetVisibleMessageBox(DebugUI.Widget widget)
        {
            var boxes = new List<DebugUI.MessageBox>();
            if (widget is DebugUI.MessageBox box)
                boxes.Add(box);
            if (widget is DebugUI.IContainer container)
            {
                foreach (var child in container.children)
                {
                    if (child is DebugUI.MessageBox childBox)
                        boxes.Add(childBox);
                }
            }

            var visible = boxes.FindAll(messageBox => !messageBox.isHidden);
            Assert.That(visible.Count, Is.EqualTo(1));
            return visible[0];
        }

        // Returns a pixel in the padding of the panel, which has its background but no text, and one below the panel.
        (Color topLeft, Color bottomLeft) RenderReadoutTarget(bool readout)
        {
            UseReadoutTarget();
            SetExposureReadout(readout);
            Render(k_RenderCount);
            return (ReadPixel(m_ReadoutTarget, 10, m_ReadoutTarget.height - 1 - 10), ReadPixel(m_ReadoutTarget, 10, 10));
        }

        // Large enough that the center and the bottom left corner are outside the panel.
        Camera UseReadoutTarget()
        {
            if (m_ReadoutTarget == null)
                m_ReadoutTarget = new RenderTexture(640, 360, 24, GraphicsFormat.R16G16B16A16_SFloat);
            var camera = m_CameraObject.GetComponent<Camera>();
            camera.targetTexture = m_ReadoutTarget;
            return camera;
        }

        ExposureVolume AddExposureVolume(int layer)
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            m_CreatedObjects.Add(profile);
            var exposure = profile.Add<ExposureVolume>();

            var volumeObject = new GameObject("Exposure Readout Volume") { layer = layer };
            m_CreatedObjects.Add(volumeObject);
            var volume = volumeObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            volume.sharedProfile = profile;
            return exposure;
        }

        // Red when DEBUG_DISPLAY is on, green otherwise.
        const string k_DebugDisplayProbeShader =
            "Shader \"Hidden/AutomaticExposureTests/DebugDisplayProbe\"\n" +
            "{\n" +
            "    SubShader\n" +
            "    {\n" +
            "        Tags { \"RenderPipeline\" = \"UniversalPipeline\" }\n" +
            "        Pass\n" +
            "        {\n" +
            "            Tags { \"LightMode\" = \"UniversalForward\" }\n" +
            "            HLSLPROGRAM\n" +
            "            #pragma vertex Vert\n" +
            "            #pragma fragment Frag\n" +
            "            #pragma multi_compile _ DEBUG_DISPLAY\n" +
            "            #include \"Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl\"\n" +
            "            float4 Vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }\n" +
            "            half4 Frag() : SV_Target\n" +
            "            {\n" +
            "            #if defined(DEBUG_DISPLAY)\n" +
            "                return half4(1.0, 0.0, 0.0, 1.0);\n" +
            "            #else\n" +
            "                return half4(0.0, 1.0, 0.0, 1.0);\n" +
            "            #endif\n" +
            "            }\n" +
            "            ENDHLSL\n" +
            "        }\n" +
            "    }\n" +
            "}\n";

        static float ReadCubemapMax(RenderTexture cubemap)
        {
            var face = new RenderTexture(cubemap.width, cubemap.height, 0, cubemap.graphicsFormat);
            face.Create();
            var readback = new Texture2D(cubemap.width, cubemap.height, TextureFormat.RGBAFloat, false, true);
            float max = 0f;
            for (int i = 0; i < 6; i++)
            {
                Graphics.CopyTexture(cubemap, i, 0, face, 0, 0);
                var previous = RenderTexture.active;
                RenderTexture.active = face;
                readback.ReadPixels(new Rect(0, 0, face.width, face.height), 0, 0, false);
                RenderTexture.active = previous;
                foreach (var color in readback.GetPixels())
                {
                    max = Mathf.Max(max, color.maxColorComponent);
                }
            }

            face.Release();
            UnityEngine.Object.DestroyImmediate(face);
            UnityEngine.Object.DestroyImmediate(readback);
            return max;
        }

        static Vector4 ReadDebugData(RenderTexture texture)
        {
            var color = ReadPixel(texture, 0, 0);
            return new Vector4(color.r, color.g, color.b, color.a);
        }

        static Color ReadPixel(RenderTexture texture, int x, int y)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            readback.ReadPixels(new Rect(x, y, 1, 1), 0, 0, false);
            RenderTexture.active = previous;

            var color = readback.GetPixel(0, 0);
            UnityEngine.Object.DestroyImmediate(readback);
            return color;
        }

        ExposureHistory Render(int count)
        {
            var camera = m_CameraObject.GetComponent<Camera>();
            for (int i = 0; i < count; i++)
                camera.Render();

            var history = m_CameraObject.GetComponent<UniversalAdditionalCameraData>().historyManager.GetHistoryForRead<ExposureHistory>();
            Assert.That(history, Is.Not.Null);
            return history;
        }

        static float ReadExposureMultiplier(RenderTexture texture)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var readback = new Texture2D(1, 1, TextureFormat.RGFloat, false, true);
            readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            RenderTexture.active = previous;

            float multiplier = readback.GetPixel(0, 0).r;
            UnityEngine.Object.DestroyImmediate(readback);
            return multiplier;
        }

        static float ReadCenterLuminance(RenderTexture texture)
        {
            return ReadCenterColor(texture).g;
        }

        // Mean of a band around the center, where the floor of UseScreenSpaceReflection reflects the quad.
        static float ReadFloorReflectionLuminance(RenderTexture texture)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var readback = new Texture2D(texture.width / 2, 8, TextureFormat.RGBAFloat, false, true);
            readback.ReadPixels(new Rect(texture.width / 4, texture.height / 2 - 4, readback.width, readback.height), 0, 0, false);
            RenderTexture.active = previous;

            float sum = 0f;
            var colors = readback.GetPixels();
            foreach (var color in colors)
            {
                sum += color.g;
            }
            UnityEngine.Object.DestroyImmediate(readback);
            return sum / colors.Length;
        }

        static Color ReadCenterColor(RenderTexture texture)
        {
            return ReadColor(texture, texture.width / 2, texture.height / 2);
        }

        static Color ReadColor(RenderTexture texture, int x, int y)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true);
            readback.ReadPixels(new Rect(x, y, 1, 1), 0, 0, false);
            RenderTexture.active = previous;

            var color = readback.GetPixel(0, 0);
            UnityEngine.Object.DestroyImmediate(readback);
            return color;
        }
    }
}
#endif
