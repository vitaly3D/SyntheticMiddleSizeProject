using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    /// <summary>
    /// UUM-164012: a 2D light with volumetric shadows on and regular shadows off must still get its
    /// volumetric shadow.
    ///
    /// DrawShadow2DPass draws shadows, volumetric ones included, only for lights listed in
    /// LayerBatch.shadowIndices, and only when lightStats.useShadows is true. Light2DCullResult.GetLightStatsByLayer
    /// used to fill both only when RendererLighting.CanCastShadows passed, and that needs light.shadowsEnabled.
    /// So a light with only volumetric shadows on cast no volumetric shadow. The graphics test
    /// 004_Shadows_Caster_Ortho_Volumetric_011_Casts_Self has two such lights, and its shadow cone was missing.
    /// </summary>
    [TestFixture]
    class Light2DVolumetricShadowCullingTests
    {
        GameObject m_LightObject;
        GameObject m_CasterObject;
        Renderer2DData m_RendererData;

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_LightObject);
            Object.DestroyImmediate(m_CasterObject);
            if (m_RendererData != null)
            {
                // CalculateBatches fills static batches that outlive the test. Empty every slot so none
                // holds a reference to the destroyed light or caster.
                m_RendererData.lightCullResult = new Light2DCullResult();
                foreach (var batch in LayerUtility.CalculateBatches(m_RendererData, out _))
                {
                    batch.lights.Clear();
                    batch.shadowIndices.Clear();
                    batch.shadowCasters.Clear();
                }
                Object.DestroyImmediate(m_RendererData);
                m_RendererData = null;
            }
        }

        // Builds the 011_Casts_Self setup: a point light above a ShadowCaster2D set to CastAndSelfShadow,
        // with volumetric lighting and volumetric shadows on.
        void Setup(bool regularShadowsEnabled, out Light2D light, out ShadowCaster2D caster)
        {
            m_LightObject = new GameObject("UUM-164012 Light");
            m_LightObject.transform.position = new Vector3(1.35f, 1.4f, 0);
            light = m_LightObject.AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Point;
            light.pointLightOuterRadius = 9.07f;
            light.volumetricEnabled = true;
            light.volumeIntensity = 1f;
            light.volumetricShadowsEnabled = true;
            light.shadowVolumeIntensity = 0.75f;
            light.shadowsEnabled = regularShadowsEnabled;
            light.shadowIntensity = 0.75f;
            light.UpdateBoundingSphere();

            m_CasterObject = new GameObject("UUM-164012 Caster");
            m_CasterObject.transform.position = new Vector3(0, -0.79f, 0);
            caster = m_CasterObject.AddComponent<ShadowCaster2D>();
            caster.castingOption = ShadowCaster2D.ShadowCastingOptions.CastAndSelfShadow;
            caster.Update();
        }

        static LayerBatch CullAndGetStats(Light2D light, ShadowCaster2D caster, out LightStats stats)
        {
            var cullResult = new Light2DCullResult();
            cullResult.visibleLights.Add(light);
            cullResult.visibleShadows.Add(caster.m_ShadowCasterGroup);

            var layerID = SortingLayer.NameToID("Default");
            var layer = new LayerBatch
            {
                startLayerID = layerID,
                endLayerValue = light.GetTopMostLitLayer(),
            };
            stats = cullResult.GetLightStatsByLayer(layerID, ref layer);
            return layer;
        }

        [Test]
        public void VolumetricShadowsOnly_LightIsListedForShadowPass()
        {
            Setup(regularShadowsEnabled: false, out var light, out var caster);
            var layer = CullAndGetStats(light, caster, out var stats);

            // Preconditions: the light wants a volumetric shadow, and the caster is in its range.
            Assert.That(caster.m_ShadowCasterGroup, Is.Not.Null, "The caster joined no shadow caster group.");
            Assert.That(caster.IsLit(light), Is.True, "The caster is outside the light's range.");
            Assert.That(RendererLighting.CanCastVolumetricShadows(light, layer.endLayerValue), Is.True,
                "The light does not ask for volumetric shadows.");
            Assert.That(stats.useVolumetricShadowLights, Is.True);

            // DrawShadow2DPass returns early without useShadows, and draws only lights in shadowIndices.
            Assert.That(stats.useShadows, Is.True,
                "lightStats.useShadows is false, so DrawShadow2DPass skips the volumetric shadow pass. " +
                "GetLightStatsByLayer counts casters only when CanCastShadows passes, which needs light.shadowsEnabled.");
            Assert.That(layer.shadowIndices, Does.Contain(0),
                "The light is not in LayerBatch.shadowIndices, so DrawShadow2DPass never draws its volumetric shadow.");
            Assert.That(layer.shadowCasters, Does.Contain(caster.m_ShadowCasterGroup),
                "The caster's group is not in LayerBatch.shadowCasters, so the volumetric shadow has no geometry.");
        }

        // Control: with regular shadows on, the same scene gets its shadow. This shows the setup is valid.
        [Test]
        public void RegularAndVolumetricShadows_LightIsListedForShadowPass()
        {
            Setup(regularShadowsEnabled: true, out var light, out var caster);
            var layer = CullAndGetStats(light, caster, out var stats);

            Assert.That(stats.useShadows, Is.True);
            Assert.That(stats.useVolumetricShadowLights, Is.True);
            Assert.That(layer.shadowIndices, Does.Contain(0));
            Assert.That(layer.shadowCasters, Does.Contain(caster.m_ShadowCasterGroup));
        }

        // CanCastShadows also fails when shadowIntensity is 0. The volumetric shadow must still be listed.
        [Test]
        public void VolumetricShadowsOnly_ZeroShadowIntensity_LightIsListedForShadowPass()
        {
            Setup(regularShadowsEnabled: true, out var light, out var caster);
            light.shadowIntensity = 0f;
            Assert.That(RendererLighting.CanCastShadows(light, SortingLayer.NameToID("Default")), Is.False);

            var layer = CullAndGetStats(light, caster, out var stats);

            Assert.That(stats.useShadows, Is.True);
            Assert.That(layer.shadowIndices, Does.Contain(0));
            Assert.That(layer.shadowCasters, Does.Contain(caster.m_ShadowCasterGroup));
        }

        // A volumetric shadow is drawn only in the batch that holds the light's top lit layer. In any other
        // batch, a light with only volumetric shadows needs no shadow map.
        [Test]
        public void VolumetricShadowsOnly_BatchBelowTopLitLayer_LightIsNotListed()
        {
            Setup(regularShadowsEnabled: false, out var light, out var caster);

            var cullResult = new Light2DCullResult();
            cullResult.visibleLights.Add(light);
            cullResult.visibleShadows.Add(caster.m_ShadowCasterGroup);

            var layerID = SortingLayer.NameToID("Default");
            var layer = new LayerBatch
            {
                startLayerID = layerID,
                endLayerValue = light.GetTopMostLitLayer() - 1,
            };
            var stats = cullResult.GetLightStatsByLayer(layerID, ref layer);

            Assert.That(stats.useShadows, Is.False);
            Assert.That(stats.useVolumetricShadowLights, Is.False);
            Assert.That(layer.shadowIndices, Is.Empty);
            Assert.That(layer.shadowCasters, Is.Empty);
        }

        // LayerUtility.CalculateBatches reuses its LayerBatch objects across cameras and frames. It must set
        // each batch's endLayerValue before GetLightStatsByLayer reads it, or the volumetric shadow checks
        // use the end layer from the last camera that filled that batch slot.
        [Test]
        public void CalculateBatches_StaleEndLayerValue_VolumetricShadowsOnlyLightIsListedForShadowPass()
        {
            Setup(regularShadowsEnabled: false, out var light, out var caster);

            var cullResult = new Light2DCullResult();
            cullResult.visibleLights.Add(light);
            cullResult.visibleShadows.Add(caster.m_ShadowCasterGroup);

            m_RendererData = ScriptableObject.CreateInstance<Renderer2DData>();
            m_RendererData.lightCullResult = cullResult;

            // First call allocates the shared batches. Then leave a wrong end layer in every slot.
            var batches = LayerUtility.CalculateBatches(m_RendererData, out _);
            var topLitLayer = light.GetTopMostLitLayer();
            foreach (var batch in batches)
                batch.endLayerValue = topLitLayer + 1;

            batches = LayerUtility.CalculateBatches(m_RendererData, out var batchCount);

            LayerBatch topBatch = null;
            for (var i = 0; i < batchCount; ++i)
            {
                if (batches[i].endLayerValue == topLitLayer)
                    topBatch = batches[i];
            }

            Assert.That(topBatch, Is.Not.Null, "No batch ends on the light's top lit layer.");
            var lightIndex = topBatch.lights.IndexOf(light);
            Assert.That(lightIndex, Is.Not.EqualTo(-1), "The light is not in the batch that ends on its top lit layer.");
            Assert.That(topBatch.lightStats.useVolumetricShadowLights, Is.True,
                "GetLightStatsByLayer read a stale endLayerValue, so it did not count the volumetric shadow.");
            Assert.That(topBatch.lightStats.useShadows, Is.True);
            Assert.That(topBatch.shadowIndices, Does.Contain(lightIndex),
                "GetLightStatsByLayer read a stale endLayerValue, so the light is not listed for the shadow pass.");
            Assert.That(topBatch.shadowCasters, Does.Contain(caster.m_ShadowCasterGroup));
        }
    }
}
