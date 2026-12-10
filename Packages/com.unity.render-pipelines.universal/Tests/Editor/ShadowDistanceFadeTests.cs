using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    class ShadowDistanceFadeTests
    {
        const float k_MaxDistance = 56f;
        const float k_Tolerance = 0.001f;

        // The shader fades by saturate(d^2 * scale + bias), so the fade is linear in squared distance.
        static float Fade(float distance, float border)
        {
            ShadowUtils.GetScaleAndBiasForLinearDistanceFade(k_MaxDistance * k_MaxDistance, border, out float scale, out float bias);
            return Mathf.Clamp01(distance * distance * scale + bias);
        }

        // Border 0.1 starts the fade at 0.9 of the max distance, 50.4 m; halfway in squared distance is sqrt((50.4^2 + 56^2) / 2).
        [TestCase(40f, 0f)]
        [TestCase(50.4f, 0f)]
        [TestCase(53.27363f, 0.5f)]
        [TestCase(56f, 1f)]
        [TestCase(70f, 1f)]
        public void ShadowsFadeOverTheCascadeBorderBeforeTheMaxDistance(float distance, float expected)
        {
            Assert.That(Fade(distance, 0.1f), Is.EqualTo(expected).Within(k_Tolerance));
        }

        [TestCase(55.9f, 0f)]
        [TestCase(56.1f, 1f)]
        public void ShadowsEndAtTheMaxDistanceWithoutACascadeBorder(float distance, float expected)
        {
            Assert.That(Fade(distance, 0f), Is.EqualTo(expected).Within(k_Tolerance));
        }
    }
}
