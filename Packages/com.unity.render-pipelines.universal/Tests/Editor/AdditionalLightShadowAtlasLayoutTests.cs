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
    class AdditionalLightShadowAtlasLayoutTests
    {
        readonly List<Light> m_Lights = new List<Light>();
        readonly List<int> m_Resolutions = new List<int>();
        NativeArray<VisibleLight> m_VisibleLights;

        [TearDown]
        public void TearDown()
        {
            foreach (Light light in m_Lights)
                Object.DestroyImmediate(light.gameObject);
            m_Lights.Clear();
            m_Resolutions.Clear();
            if (m_VisibleLights.IsCreated)
                m_VisibleLights.Dispose();
        }

        int AddLight(LightType type, int resolution, float distanceFromCamera = 1f)
        {
            var light = new GameObject($"{type} {m_Lights.Count}") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Light>();
            light.type = type;
            light.shadows = LightShadows.Hard;
            light.shadowStrength = 1f;
            light.transform.position = new Vector3(0f, 0f, distanceFromCamera);
            m_Lights.Add(light);
            m_Resolutions.Add(resolution);
            return m_Lights.Count - 1;
        }

        AdditionalLightsShadowAtlasLayout Layout(int atlasSize)
        {
            m_VisibleLights = new NativeArray<VisibleLight>(m_Lights.Count, Allocator.Persistent);
            for (int i = 0; i < m_Lights.Count; ++i)
                m_VisibleLights[i] = VisibleLightFrom(m_Lights[i]);

            var lightData = new UniversalLightData { mainLightIndex = -1, visibleLights = m_VisibleLights };
            var shadowData = new UniversalShadowData
            {
                supportsAdditionalLightShadows = true,
                additionalLightsShadowmapWidth = atlasSize,
                additionalLightsShadowmapHeight = atlasSize,
                resolution = m_Resolutions,
            };
            var cameraData = new UniversalCameraData { worldSpaceCameraPos = Vector3.zero };
            return new AdditionalLightsShadowAtlasLayout(lightData, shadowData, cameraData);
        }

        static VisibleLight VisibleLightFrom(Light light)
        {
            FieldInfo entityIdField = typeof(VisibleLight).GetField("m_EntityId", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(entityIdField, Is.Not.Null, "VisibleLight has an m_EntityId field, so a test can build the visible light list that culling produces.");
            object boxed = new VisibleLight { lightType = light.type };
            entityIdField.SetValue(boxed, light.GetEntityId());
            return (VisibleLight)boxed;
        }

        static int Slices(LightType type) => type == LightType.Point ? 6 : 1;

        static void AssertAllocated(in AdditionalLightsShadowAtlasLayout layout, int lightIndex, LightType type, int resolution)
        {
            Assert.That(layout.HasSpaceForLight(lightIndex), Is.True, $"light {lightIndex} has space in the atlas");
            for (int slice = 0; slice < Slices(type); ++slice)
                Assert.That(layout.GetSliceShadowResolutionRequest(lightIndex, slice).allocatedResolution, Is.EqualTo(resolution), $"light {lightIndex} slice {slice}");
        }

        static void AssertNoOverlap(in AdditionalLightsShadowAtlasLayout layout, int atlasSize)
        {
            var tiles = new List<RectInt>();
            for (int i = 0; i < layout.GetTotalShadowSlicesCount(); ++i)
            {
                var request = layout.GetSortedShadowResolutionRequest(i);
                var tile = new RectInt(request.offsetX, request.offsetY, request.allocatedResolution, request.allocatedResolution);
                Assert.That(tile.xMax <= atlasSize && tile.yMax <= atlasSize, Is.True, $"slice {i} at {tile} lies inside the atlas");
                foreach (RectInt other in tiles)
                    Assert.That(tile.Overlaps(other), Is.False, $"slice {i} at {tile} overlaps {other}");
                tiles.Add(tile);
            }
        }

        [TestCase(-1, 128)]
        [TestCase(0, 512)]
        [TestCase(1, 1024)]
        [TestCase(2, 2048)]
        public void EachLight_RequestsItsCustomResolutionOrItsTierResolution(int tier, int expected)
        {
            var asset = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            try
            {
                asset.additionalLightsShadowResolutionTierLow = 512;
                asset.additionalLightsShadowResolutionTierMedium = 1024;
                asset.additionalLightsShadowResolutionTierHigh = 2048;
                int light = AddLight(LightType.Point, 0);
                var serializedLight = new SerializedObject(m_Lights[light]);
                serializedLight.FindProperty("m_Shadows.m_Resolution").intValue = 128;
                serializedLight.ApplyModifiedPropertiesWithoutUndo();
                var data = m_Lights[light].GetUniversalAdditionalLightData();
                var serializedData = new SerializedObject(data);
                serializedData.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue = tier;
                serializedData.ApplyModifiedPropertiesWithoutUndo();

                Assert.AreEqual(expected, UniversalRenderPipeline.GetAdditionalLightShadowResolution(m_Lights[light], data, asset));
            }
            finally
            {
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ShadowsThatFitTheAtlas_KeepTheirRequestedResolution()
        {
            const int atlasSize = 512;
            int spot256 = AddLight(LightType.Spot, 256);
            int spot128 = AddLight(LightType.Spot, 128);
            int point64 = AddLight(LightType.Point, 64);

            var layout = Layout(atlasSize);

            Assert.That(layout.GetShadowSlicesScaleFactor(), Is.EqualTo(1));
            AssertAllocated(layout, spot256, LightType.Spot, 256);
            AssertAllocated(layout, spot128, LightType.Spot, 128);
            AssertAllocated(layout, point64, LightType.Point, 64);
            AssertNoOverlap(layout, atlasSize);
        }

        [Test]
        public void ShadowsThatOverflowTheAtlas_AreAllScaledDownByTheSameFactor()
        {
            const int atlasSize = 512;
            int spot512 = AddLight(LightType.Spot, 512);
            int spot256 = AddLight(LightType.Spot, 256);
            int point128 = AddLight(LightType.Point, 128);

            var layout = Layout(atlasSize);

            Assert.That(layout.GetShadowSlicesScaleFactor(), Is.EqualTo(2));
            AssertAllocated(layout, spot512, LightType.Spot, 256);
            AssertAllocated(layout, spot256, LightType.Spot, 128);
            AssertAllocated(layout, point128, LightType.Point, 64);
            AssertNoOverlap(layout, atlasSize);
        }

        // 511^2 + 30^2 leaves room for one 8x8 slice, not six, so only dropping the whole point light makes the rest fit.
        [Test]
        public void APointLightThatWouldBeScaledBelowTheMinimum_IsDroppedWithAllItsSlices()
        {
            const int atlasSize = 512;
            int spot511 = AddLight(LightType.Spot, 511);
            int spot30 = AddLight(LightType.Spot, 30);
            int tinyPoint = AddLight(LightType.Point, ShadowUtils.kMinimumPunctualLightHardShadowResolution);

            var layout = Layout(atlasSize);

            Assert.That(layout.HasSpaceForLight(tinyPoint), Is.False, "the low-resolution point light is dropped");
            Assert.That(layout.HasSpaceForLight(spot511) && layout.HasSpaceForLight(spot30), Is.True, "the spot lights keep their shadows");
            Assert.That(layout.HasTooManyShadowMaps(), Is.False);
        }

        [Test]
        public void PastTheSliceCap_TheLightsFarthestFromTheCameraAreDropped()
        {
            int cap = UniversalRenderPipeline.maxVisibleAdditionalLights;
            const int atlasSize = 4096;
            var spots = new List<int>();
            for (int i = 0; i <= cap; ++i)
                spots.Add(AddLight(LightType.Spot, 64, distanceFromCamera: cap + 1f - i));

            var layout = Layout(atlasSize);

            Assert.That(layout.HasSpaceForLight(spots[cap]), Is.True, "the nearest light");
            Assert.That(layout.HasSpaceForLight(spots[0]), Is.False, "the farthest light");
        }

        [Test]
        public void TheSliceCap_NeverSplitsAPointLight()
        {
            int cap = UniversalRenderPipeline.maxVisibleAdditionalLights;
            const int atlasSize = 4096;
            int pointCount = cap / 6 + 1;
            Assume.That(pointCount * 6 - cap, Is.LessThan(6), "the cap falls inside the slices of the last point light");
            var points = new List<int>();
            for (int i = 0; i < pointCount; ++i)
                points.Add(AddLight(LightType.Point, 64, distanceFromCamera: 1f + i));

            var layout = Layout(atlasSize);

            foreach (int point in points)
            {
                if (layout.HasSpaceForLight(point))
                    AssertAllocated(layout, point, LightType.Point, 64);
            }
            Assert.That(layout.GetTotalShadowSlicesCount() % 6, Is.EqualTo(0), "every allocated slice belongs to a whole point light");
        }
    }
}
