using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEditor.Rendering.Universal.Tests
{
    // With realtime additional light shadows off, a mixed light's shadow strength still scales its baked shadow.
    [TestFixture]
    sealed class AdditionalLightBakedShadowStrengthTests
    {
        const float k_Tolerance = 0.002f;
        const float k_DirectionalStrength = 0.3f;
        const float k_SpotStrength = 0.9f;
        const float k_PointStrength = 0.5f;
        const int k_DirectionalOcclusionChannel = 0;
        const int k_PointOcclusionChannel = 1;

        // Visible light order: main directional, a second directional, a soft spot, a hard point.
        // Forward numbering skips only the main light, so the point light is additional light 2.
        const int k_DirectionalAdditionalLightIndex = 0;
        const int k_PointAdditionalLightIndex = 2;

        // One value per channel, so a wrong channel selects a different value.
        static readonly Vector4 k_ShadowMask = new Vector4(0.7f, 0.2f, 0.45f, 0.95f);

        GameObject[] m_LightObjects;
        NativeArray<VisibleLight> m_VisibleLights;

        [SetUp]
        public void SetUp()
        {
            m_LightObjects = new[]
            {
                CreateLight("Main", LightType.Directional, LightShadows.Soft, 1f, -1),
                CreateLight("SecondDirectional", LightType.Directional, LightShadows.Soft, k_DirectionalStrength, k_DirectionalOcclusionChannel),
                CreateLight("Spot", LightType.Spot, LightShadows.Soft, k_SpotStrength, 2),
                CreateLight("Point", LightType.Point, LightShadows.Hard, k_PointStrength, k_PointOcclusionChannel),
            };

            m_VisibleLights = new NativeArray<VisibleLight>(m_LightObjects.Length, Allocator.Persistent);
            for (int i = 0; i < m_LightObjects.Length; ++i)
                m_VisibleLights[i] = VisibleLightFrom(m_LightObjects[i].GetComponent<Light>());
        }

        [TearDown]
        public void TearDown()
        {
            if (m_VisibleLights.IsCreated)
                m_VisibleLights.Dispose();
            foreach (GameObject lightObject in m_LightObjects)
                Object.DestroyImmediate(lightObject);
        }

        static GameObject CreateLight(string name, LightType type, LightShadows shadows, float strength, int occlusionMaskChannel)
        {
            var lightObject = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            var light = lightObject.AddComponent<Light>();
            light.type = type;
            light.shadows = shadows;
            light.shadowStrength = strength;
            light.bakingOutput = new LightBakingOutput
            {
                isBaked = true,
                lightmapBakeType = LightmapBakeType.Mixed,
                mixedLightingMode = MixedLightingMode.Shadowmask,
                occlusionMaskChannel = occlusionMaskChannel,
            };
            return lightObject;
        }

        static VisibleLight VisibleLightFrom(Light light)
        {
            FieldInfo entityIdField = typeof(VisibleLight).GetField("m_EntityId", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(entityIdField, Is.Not.Null, "VisibleLight has an m_EntityId field, so a test can build the visible light list that culling produces.");

            object boxed = new VisibleLight
            {
                lightType = light.type,
                range = light.range,
                spotAngle = light.spotAngle,
                localToWorldMatrix = light.transform.localToWorldMatrix,
                finalColor = light.color * light.intensity,
            };
            entityIdField.SetValue(boxed, light.GetEntityId());
            return (VisibleLight)boxed;
        }

        [Test]
        public void EmptyModeShadowParams_CarryEachAdditionalLightsStrengthUnderTheForwardLightIndex()
        {
            var shadowParams = new Vector4[8];
            var visibleToAdditional = new short[m_VisibleLights.Length];
            var visibleIsCasting = new bool[m_VisibleLights.Length];

            AdditionalLightsShadowCasterPass.FillEmptyModeShadowParams(m_VisibleLights, 0, true, shadowParams, visibleToAdditional, visibleIsCasting);

            Assert.That(visibleToAdditional, Is.EqualTo(new short[] { -1, 0, 1, 2 }));
            Assert.That(visibleIsCasting, Is.EqualTo(new[] { false, true, true, true }), "Deferred finds a light's params only when it is marked as casting shadows.");
            Assert.That(shadowParams[k_DirectionalAdditionalLightIndex].x, Is.EqualTo(k_DirectionalStrength).Within(1e-6f), "A directional additional light keeps its strength for its baked shadow.");
            Assert.That(shadowParams[k_DirectionalAdditionalLightIndex].z, Is.EqualTo(-1f), "A directional light has no punctual light type identifier.");
            Assert.That(shadowParams[k_DirectionalAdditionalLightIndex].w, Is.EqualTo(-1f));
            Assert.That(shadowParams[1].x, Is.EqualTo(k_SpotStrength).Within(1e-6f));
            Assert.That(shadowParams[1].y, Is.GreaterThanOrEqualTo(1f), "A soft spot light keeps soft shadows.");
            Assert.That(shadowParams[1].w, Is.EqualTo(-1f), "No shadow slice is rendered, so no realtime shadow is sampled.");
            Assert.That(shadowParams[k_PointAdditionalLightIndex].x, Is.EqualTo(k_PointStrength).Within(1e-6f));
            Assert.That(shadowParams[k_PointAdditionalLightIndex].y, Is.EqualTo(0f), "A hard point light has no soft shadows.");
            Assert.That(shadowParams[k_PointAdditionalLightIndex].z, Is.EqualTo(1f), "The point light type identifier.");
            Assert.That(shadowParams[3], Is.EqualTo(new Vector4(0f, 0f, 0f, -1f)));
        }

        // The shader reads the params the pass binds, on this platform's constant buffer path.
        [TestCase(true, k_PointAdditionalLightIndex, k_PointStrength, k_PointOcclusionChannel, TestName = "AdditionalLightBakedShadow_IsScaledByShadowStrength_Point_WithShadowsOffVariantsStripped")]
        [TestCase(false, k_PointAdditionalLightIndex, k_PointStrength, k_PointOcclusionChannel, TestName = "AdditionalLightBakedShadow_IsScaledByShadowStrength_Point_WithShadowsOffVariantsKept")]
        [TestCase(true, k_DirectionalAdditionalLightIndex, k_DirectionalStrength, k_DirectionalOcclusionChannel, TestName = "AdditionalLightBakedShadow_IsScaledByShadowStrength_Directional_WithShadowsOffVariantsStripped")]
        [TestCase(false, k_DirectionalAdditionalLightIndex, k_DirectionalStrength, k_DirectionalOcclusionChannel, TestName = "AdditionalLightBakedShadow_IsScaledByShadowStrength_Directional_WithShadowsOffVariantsKept")]
        public void AdditionalLightBakedShadow_IsScaledByShadowStrength(bool stripShadowsOffVariants, int additionalLightIndex, float strength, int occlusionChannel)
        {
            var pass = new AdditionalLightsShadowCasterPass(RenderPassEvent.BeforeRenderingShadows);
            var cmd = new CommandBuffer();
            try
            {
                var lightData = new UniversalLightData { mainLightIndex = 0, visibleLights = m_VisibleLights };
                var shadowData = new UniversalShadowData { supportsSoftShadows = true };
                pass.SetupForEmptyRendering(stripShadowsOffVariants, false, lightData, shadowData);
                pass.ApplyEmptyShadowmapGlobals(CommandBufferHelpers.GetRasterCommandBuffer(cmd));

                float bakedShadow = DrawAdditionalLightBakedShadow(additionalLightIndex, k_ShadowMask, occlusionChannel, cmd);
                float expected = 1f + strength * (k_ShadowMask[occlusionChannel] - 1f);
                Assert.That(bakedShadow, Is.EqualTo(expected).Within(k_Tolerance));
            }
            finally
            {
                cmd.Release();
                pass.Dispose();
            }
        }

        internal static float DrawAdditionalLightBakedShadow(int additionalLightIndex, Vector4 shadowMask, int occlusionChannel, CommandBuffer cmd = null)
        {
            var shader = Shader.Find("Hidden/Test/AdditionalLightBakedShadow");
            Assert.That(shader, Is.Not.Null);
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGBFloat);
            bool ownsCommandBuffer = cmd == null;
            cmd ??= new CommandBuffer();
            try
            {
                var channels = Vector4.zero;
                channels[occlusionChannel] = 1f;
                cmd.SetGlobalVector("_TestShadowMask", shadowMask);
                cmd.SetGlobalVector("_TestOcclusionProbeChannels", channels);
                cmd.SetGlobalInteger("_TestLightIndex", additionalLightIndex);
                cmd.SetRenderTarget(target);
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3);
                Graphics.ExecuteCommandBuffer(cmd);
                return ReadPixel(target);
            }
            finally
            {
                if (ownsCommandBuffer)
                    cmd.Release();
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(material);
            }
        }

        static float ReadPixel(RenderTexture target)
        {
            var previous = RenderTexture.active;
            var readback = new Texture2D(1, 1, TextureFormat.RGBAFloat, false);
            try
            {
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                return readback.GetPixel(0, 0).r;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(readback);
            }
        }
    }

    // With realtime additional light shadows on, lights that get no slice in a full shadow atlas keep their strength.
    [TestFixture]
    sealed class AdditionalLightBakedShadowStrengthFullAtlasTests
    {
        const float k_Tolerance = 0.002f;
        const int k_OcclusionChannel = 0;
        static readonly Vector4 k_ShadowMask = new Vector4(0.2f, 1f, 1f, 1f);

        sealed class CaptureVisibleLightsFeature : ScriptableRendererFeature
        {
            public Camera targetCamera;
            public readonly List<Light> visibleLights = new List<Light>();
            public int mainLightIndex = -2;

            public override void Create() { }

            public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
            {
                if (renderingData.cameraData.camera != targetCamera)
                    return;

                var lightData = renderingData.frameData.Get<UniversalLightData>();
                mainLightIndex = lightData.mainLightIndex;
                visibleLights.Clear();
                foreach (VisibleLight visibleLight in lightData.visibleLights)
                    visibleLights.Add(visibleLight.light);
            }
        }

        readonly List<Object> m_Created = new List<Object>();
        CaptureVisibleLightsFeature m_CaptureFeature;
        RenderPipelineAsset m_PreviousQualityPipeline;
        bool m_PipelineOverridden;
        Camera m_Camera;
        readonly List<Light> m_Lights = new List<Light>();

        T Track<T>(T obj) where T : Object
        {
            m_Created.Add(obj);
            return obj;
        }

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsShadows)
                Assert.Ignore("Requires shadow support.");

            m_PreviousQualityPipeline = QualitySettings.renderPipeline;

            m_CaptureFeature = Track(ScriptableObject.CreateInstance<CaptureVisibleLightsFeature>());
            var rendererData = Track(ScriptableObject.CreateInstance<UniversalRendererData>());
            rendererData.renderingMode = RenderingMode.Forward;
            rendererData.rendererFeatures.Add(m_CaptureFeature);
            var pipelineAsset = Track(UniversalRenderPipelineAsset.Create(rendererData));
            pipelineAsset.supportsAdditionalLightShadows = true;
            pipelineAsset.additionalLightsRenderingMode = LightRenderingMode.PerPixel;
            QualitySettings.renderPipeline = pipelineAsset;
            m_PipelineOverridden = true;

            var target = Track(new RenderTexture(64, 64, 24));
            var cameraObject = Track(new GameObject("FullAtlasTestCamera") { hideFlags = HideFlags.HideAndDontSave });
            cameraObject.transform.position = new Vector3(0f, 0f, -10f);
            m_Camera = cameraObject.AddComponent<Camera>();
            m_Camera.targetTexture = target;
            cameraObject.AddComponent<UniversalAdditionalCameraData>();
            m_CaptureFeature.targetCamera = m_Camera;

            var caster = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            caster.hideFlags = HideFlags.HideAndDontSave;

            // Each point light asks for six slices, so these ask for more slices than the atlas can ever hold.
            int lightCount = UniversalRenderPipeline.maxVisibleAdditionalLights / ShadowUtils.GetPunctualLightShadowSlicesCount(LightType.Point) + 2;
            for (int i = 0; i < lightCount; ++i)
            {
                float angle = 2f * Mathf.PI * i / lightCount;
                var lightObject = Track(new GameObject($"Point{i}") { hideFlags = HideFlags.HideAndDontSave });
                lightObject.transform.position = new Vector3(2f * Mathf.Cos(angle), 2f * Mathf.Sin(angle), -1f);
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 5f;
                light.shadows = LightShadows.Hard;
                light.shadowStrength = StrengthOf(i);
                light.bakingOutput = new LightBakingOutput
                {
                    isBaked = true,
                    lightmapBakeType = LightmapBakeType.Mixed,
                    mixedLightingMode = MixedLightingMode.Shadowmask,
                    occlusionMaskChannel = k_OcclusionChannel,
                };
                m_Lights.Add(light);
            }
        }

        // Distinct per light, so params read for the wrong light give a different value.
        static float StrengthOf(int lightNumber) => 0.2f + 0.7f * lightNumber / 64f;

        [TearDown]
        public void TearDown()
        {
            // Restore first: teardown also runs when setup throws part way through.
            if (m_PipelineOverridden)
            {
                QualitySettings.renderPipeline = m_PreviousQualityPipeline;
                m_PipelineOverridden = false;
            }

            for (int i = m_Created.Count - 1; i >= 0; --i)
            {
                if (m_Created[i] is RenderTexture renderTexture)
                    renderTexture.Release();
                if (m_Created[i] != null)
                    Object.DestroyImmediate(m_Created[i]);
            }
            m_Created.Clear();
            m_Lights.Clear();
        }

        [Test]
        public void AdditionalLightBakedShadow_IsScaledByShadowStrength_ForLightsBeyondAFullShadowAtlas()
        {
            m_Camera.Render();

            int additionalLightIndex = -1;
            int checkedLights = 0;
            for (int visibleLightIndex = 0; visibleLightIndex < m_CaptureFeature.visibleLights.Count; ++visibleLightIndex)
            {
                if (visibleLightIndex == m_CaptureFeature.mainLightIndex)
                    continue;

                ++additionalLightIndex;
                Light light = m_CaptureFeature.visibleLights[visibleLightIndex];
                if (light == null || !m_Lights.Contains(light))
                    continue;

                float expected = 1f + light.shadowStrength * (k_ShadowMask[k_OcclusionChannel] - 1f);
                float bakedShadow = AdditionalLightBakedShadowStrengthTests.DrawAdditionalLightBakedShadow(additionalLightIndex, k_ShadowMask, k_OcclusionChannel);
                Assert.That(bakedShadow, Is.EqualTo(expected).Within(k_Tolerance), $"{light.name}, additional light {additionalLightIndex}");
                ++checkedLights;
            }

            Assume.That(checkedLights, Is.EqualTo(m_Lights.Count), "Every point light is visible, so they ask for more slices than the atlas holds.");
        }
    }
}
