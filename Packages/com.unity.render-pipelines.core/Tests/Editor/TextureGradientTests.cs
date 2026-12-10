using NUnit.Framework;

namespace UnityEngine.Rendering.Tests
{
    class TextureGradientTests
    {
        static readonly GradientColorKey[] k_ColorKeys = { new GradientColorKey(Color.red, 0f), new GradientColorKey(Color.blue, 1f) };
        static readonly GradientAlphaKey[] k_AlphaKeys = { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };

        [TestCase(GradientMode.Fixed, ColorSpace.Linear)]
        [TestCase(GradientMode.Blend, ColorSpace.Gamma)]
        [TestCase(GradientMode.PerceptualBlend, ColorSpace.Uninitialized)]
        public void SetKeys_UpdatesModeAndColorSpace(GradientMode mode, ColorSpace colorSpace)
        {
            var gradient = new TextureGradient(k_ColorKeys, k_AlphaKeys);

            gradient.SetKeys(k_ColorKeys, k_AlphaKeys, mode, colorSpace);

            Assert.AreEqual(mode, gradient.mode);
            Assert.AreEqual(colorSpace, gradient.colorSpace);
        }

        [Test]
        public void Deserialize_StaleModeAndColorSpace_MatchesGradient()
        {
            var original = new TextureGradient(k_ColorKeys, k_AlphaKeys, GradientMode.Fixed, ColorSpace.Linear);
            original.mode = GradientMode.PerceptualBlend;
            original.colorSpace = ColorSpace.Uninitialized;

            var copy = JsonUtility.FromJson<TextureGradient>(JsonUtility.ToJson(original));

            Assert.AreEqual(GradientMode.Fixed, copy.mode);
            Assert.AreEqual(ColorSpace.Linear, copy.colorSpace);
            Assert.AreEqual(original.Evaluate(0.25f), copy.Evaluate(0.25f));
        }
    }
}
