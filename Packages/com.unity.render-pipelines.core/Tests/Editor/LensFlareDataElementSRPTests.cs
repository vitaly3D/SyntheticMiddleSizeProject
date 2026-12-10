using NUnit.Framework;

namespace UnityEngine.Rendering.Tests
{
    class LensFlareDataElementSRPTests
    {
        [TestCase(GradientMode.Fixed)]
        [TestCase(GradientMode.Blend)]
        [TestCase(GradientMode.PerceptualBlend)]
        public void Clone_TintGradient_PreservesMode(GradientMode mode)
        {
            var element = new LensFlareDataElementSRP();
            element.tintGradient.SetKeys(
                new[] { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.blue, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) },
                mode,
                ColorSpace.Uninitialized);

            var clone = element.Clone();

            try
            {
                Assert.AreEqual(mode, clone.tintGradient.mode);
                Assert.AreEqual(element.tintGradient.textureSize, clone.tintGradient.textureSize);
                for (int i = 0; i <= 4; ++i)
                {
                    float time = i / 4f;
                    Assert.AreEqual(element.tintGradient.Evaluate(time), clone.tintGradient.Evaluate(time),
                        $"Clone evaluates differently at {time}.");
                }
            }
            finally
            {
                element.tintGradient.Release();
                clone.tintGradient.Release();
            }
        }
    }
}
