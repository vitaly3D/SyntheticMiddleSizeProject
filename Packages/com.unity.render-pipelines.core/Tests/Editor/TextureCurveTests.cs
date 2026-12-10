using NUnit.Framework;

namespace UnityEngine.Rendering.Tests
{
    class TextureCurveTests
    {
        // Keys at 0.25 and 0.75; time 0.9 is only reachable through the looping curve.
        static TextureCurve CreateLoopingCurve(float valueAtQuarter, float valueAtThreeQuarters)
        {
            var keys = new[] { new Keyframe(0.25f, valueAtQuarter), new Keyframe(0.75f, valueAtThreeQuarters) };
            return new TextureCurve(keys, 0.5f, true, new Vector2(0f, 1f));
        }

        [Test]
        public void Evaluate_LoopingCurveCreatedByJsonUtility_ReturnsLoopedValue()
        {
            using var original = CreateLoopingCurve(1f, 0f);
            using var copy = JsonUtility.FromJson<TextureCurve>(JsonUtility.ToJson(original));

            Assert.AreEqual(0.216f, copy.Evaluate(0.9f), 1e-5f);
        }

        [Test]
        public void LoopingCurveOverwrittenByJsonUtility_ReturnsOverwrittenValues()
        {
            using var target = CreateLoopingCurve(1f, 0f);
            using var source = CreateLoopingCurve(0f, 1f);
            target.GetTexture();

            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(source), target);

            Assert.AreEqual(source.Evaluate(0.9f), target.Evaluate(0.9f), 1e-5f,
                "Evaluate returned the curve from before the overwrite.");
            CollectionAssert.AreEqual(source.GetTexture().GetPixels(), target.GetTexture().GetPixels(),
                "GetTexture returned the texture from before the overwrite.");
        }

        [Test]
        public void AddKey_UpdatesLength()
        {
            using var curve = CreateLoopingCurve(1f, 0f);

            curve.AddKey(0.5f, 0.5f);

            Assert.AreEqual(3, curve.length);
        }

        [Test]
        public void RemoveKey_UpdatesLength()
        {
            using var curve = CreateLoopingCurve(1f, 0f);

            curve.RemoveKey(0);

            Assert.AreEqual(1, curve.length);
        }

        [TestCase(0.5f, 1.5f)]
        [TestCase(1f, 2f)]
        [TestCase(0f, 1f)]
        [TestCase(-1f, 0f)]
        public void Evaluate_LoopingCurve_ReturnsSameValueAtBothBounds(float min, float max)
        {
            const float slope = 1f / 0.8f;
            var keys = new[] { new Keyframe(min + 0.1f, 0f, slope, slope), new Keyframe(max - 0.1f, 1f, slope, slope) };
            using var curve = new TextureCurve(keys, 0.5f, true, new Vector2(min, max));

            Assert.AreEqual(0.5f, curve.Evaluate(min), 1e-4f, "Value at the lower bound");
            Assert.AreEqual(0.5f, curve.Evaluate(max), 1e-4f, "Value at the upper bound");
        }
    }
}
