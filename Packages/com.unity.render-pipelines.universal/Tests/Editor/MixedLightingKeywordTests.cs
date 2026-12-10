using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEditor.Rendering.Universal.Tests
{
    class MixedLightingKeywordTests
    {
        static LightBakingOutput Baked(LightmapBakeType bakeType, MixedLightingMode mode) => new LightBakingOutput
        {
            isBaked = true,
            lightmapBakeType = bakeType,
            mixedLightingMode = mode,
        };

        [TestCase(MixedLightingMode.Shadowmask, MixedLightingSetup.ShadowMask)]
        [TestCase(MixedLightingMode.Subtractive, MixedLightingSetup.Subtractive)]
        [TestCase(MixedLightingMode.IndirectOnly, MixedLightingSetup.None)]
        public void AMixedShadowCastingLight_SelectsItsMixedLightingMode(MixedLightingMode mode, MixedLightingSetup expected)
        {
            var setup = ForwardLights.ResolveMixedLightingSetup(MixedLightingSetup.None, Baked(LightmapBakeType.Mixed, mode), LightShadows.Soft);
            Assert.AreEqual(expected, setup);
        }

        [TestCase(LightmapBakeType.Baked, LightShadows.Soft)]
        [TestCase(LightmapBakeType.Realtime, LightShadows.Soft)]
        [TestCase(LightmapBakeType.Mixed, LightShadows.None)]
        public void ALightThatIsNotMixedOrCastsNoShadows_LeavesMixedLightingOff(LightmapBakeType bakeType, LightShadows shadows)
        {
            var setup = ForwardLights.ResolveMixedLightingSetup(MixedLightingSetup.None, Baked(bakeType, MixedLightingMode.Shadowmask), shadows);
            Assert.AreEqual(MixedLightingSetup.None, setup);
        }

        [Test]
        public void TheFirstMixedLight_DecidesTheMode()
        {
            var setup = ForwardLights.ResolveMixedLightingSetup(MixedLightingSetup.Subtractive, Baked(LightmapBakeType.Mixed, MixedLightingMode.Shadowmask), LightShadows.Soft);
            Assert.AreEqual(MixedLightingSetup.Subtractive, setup);
        }

        // Shadowmask always mixes realtime and baked shadows; Distance Shadowmask switches to baked past the shadow distance.
        [TestCase(MixedLightingSetup.None, ShadowmaskMode.Shadowmask, false, false, false)]
        [TestCase(MixedLightingSetup.ShadowMask, ShadowmaskMode.Shadowmask, true, true, false)]
        [TestCase(MixedLightingSetup.ShadowMask, ShadowmaskMode.DistanceShadowmask, false, true, false)]
        [TestCase(MixedLightingSetup.Subtractive, ShadowmaskMode.Shadowmask, true, false, true)]
        [TestCase(MixedLightingSetup.Subtractive, ShadowmaskMode.DistanceShadowmask, true, false, true)]
        public void EachMixedLightingMode_EnablesItsShaderKeywords(MixedLightingSetup setup, ShadowmaskMode shadowmaskMode,
            bool lightmapShadowMixing, bool shadowsShadowMask, bool mixedLightingSubtractive)
        {
            var keywords = ForwardLights.GetMixedLightingKeywords(true, setup, shadowmaskMode);
            Assert.AreEqual(lightmapShadowMixing, keywords.lightmapShadowMixing, "LIGHTMAP_SHADOW_MIXING");
            Assert.AreEqual(shadowsShadowMask, keywords.shadowsShadowMask, "SHADOWS_SHADOWMASK");
            Assert.AreEqual(mixedLightingSubtractive, keywords.mixedLightingSubtractive, "_MIXED_LIGHTING_SUBTRACTIVE");
        }

        [TestCase(MixedLightingSetup.ShadowMask)]
        [TestCase(MixedLightingSetup.Subtractive)]
        public void AnAssetWithoutMixedLighting_EnablesNoMixedLightingKeywords(MixedLightingSetup setup)
        {
            var keywords = ForwardLights.GetMixedLightingKeywords(false, setup, ShadowmaskMode.Shadowmask);
            Assert.IsFalse(keywords.lightmapShadowMixing || keywords.shadowsShadowMask || keywords.mixedLightingSubtractive);
        }
    }
}
