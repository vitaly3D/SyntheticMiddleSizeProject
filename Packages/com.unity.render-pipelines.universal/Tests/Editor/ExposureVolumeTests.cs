using NUnit.Framework;

namespace UnityEngine.Rendering.Universal.Tests
{
    class ExposureVolumeTests
    {
        ExposureVolume m_Volume;

        [SetUp]
        public void SetUp()
        {
            m_Volume = ScriptableObject.CreateInstance<ExposureVolume>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(m_Volume);
        }

        [Test]
        public void GetClampedFixedExposure_WithNaN_ReturnsDefault()
        {
            m_Volume.fixedExposure.value = float.NaN;

            Assert.AreEqual(0f, m_Volume.GetClampedFixedExposure());
        }

        [Test]
        public void SanitizeFixedExposure_WithNaN_ReturnsFallback()
        {
            Assert.AreEqual(3f, ExposureVolume.SanitizeFixedExposure(float.NaN, 3f));
        }

        [Test]
        public void SanitizeFixedExposure_OutOfRange_IsClamped()
        {
            Assert.AreEqual(ExposureVolume.k_MaxFixedExposure, ExposureVolume.SanitizeFixedExposure(float.PositiveInfinity, 0f));
            Assert.AreEqual(ExposureVolume.k_MinFixedExposure, ExposureVolume.SanitizeFixedExposure(float.NegativeInfinity, 0f));
            Assert.AreEqual(5f, ExposureVolume.SanitizeFixedExposure(5f, 0f));
        }
    }
}
