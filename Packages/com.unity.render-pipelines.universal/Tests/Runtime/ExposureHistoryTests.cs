using NUnit.Framework;

namespace UnityEngine.Rendering.Universal.Tests
{
    class ExposureHistoryTests
    {
        BufferedRTHandleSystem m_Storage;
        ExposureHistory m_History;

        [SetUp]
        public void SetUp()
        {
            m_Storage = new BufferedRTHandleSystem();
            m_History = new ExposureHistory();
            m_History.OnCreate(m_Storage, 0);
        }

        [TearDown]
        public void TearDown()
        {
            m_History.Reset();
            m_Storage.Dispose();
        }

        [Description("The first frame has no previous exposure, so the previous texture is the current one.")]
        [Test]
        public void Update_FirstFrame_PreviousTextureIsCurrentTexture()
        {
            m_History.Update(true);

            Assert.That(m_History.GetCurrentTexture(), Is.Not.Null);
            Assert.That(m_History.hasPreviousFrame, Is.False);
            Assert.That(m_History.GetPreviousTexture(), Is.SameAs(m_History.GetCurrentTexture()));
        }

        [Description("A new frame swaps the textures, so the previous texture is the one written by the last frame.")]
        [Test]
        public void Update_NewFrame_SwapsTextures()
        {
            m_History.Update(true);
            var firstFrameTexture = m_History.GetCurrentTexture();

            m_History.Update(true);

            Assert.That(m_History.hasPreviousFrame, Is.True);
            Assert.That(m_History.GetPreviousTexture(), Is.SameAs(firstFrameTexture));
            Assert.That(m_History.GetCurrentTexture(), Is.Not.SameAs(firstFrameTexture));
        }

        [Description("The second pass of XR multi-pass renders the same frame again, so it keeps the textures in place.")]
        [Test]
        public void Update_SameFrame_DoesNotSwapTextures()
        {
            m_History.Update(true);
            m_History.Update(true);
            var currentTexture = m_History.GetCurrentTexture();
            var previousTexture = m_History.GetPreviousTexture();

            m_History.Update(false);

            Assert.That(m_History.GetCurrentTexture(), Is.SameAs(currentTexture));
            Assert.That(m_History.GetPreviousTexture(), Is.SameAs(previousTexture));
        }

        [Description("The next texture is the other texture, so the measurement never writes the texture the frame is exposed with.")]
        [Test]
        public void GetNextTexture_FirstFrame_IsNotCurrentTexture()
        {
            m_History.Update(true);

            Assert.That(m_History.GetNextTexture(), Is.Not.Null);
            Assert.That(m_History.GetNextTexture(), Is.Not.SameAs(m_History.GetCurrentTexture()));
        }

        [Description("The next texture is not the previous texture either, so passes after the measurement, such as the second pass of XR multi-pass, still read the previous exposure.")]
        [Test]
        public void GetNextTexture_NewFrame_IsNotPreviousTexture()
        {
            m_History.Update(true);
            m_History.Update(true);

            Assert.That(m_History.GetNextTexture(), Is.Not.SameAs(m_History.GetPreviousTexture()));
            Assert.That(m_History.GetNextTexture(), Is.Not.SameAs(m_History.GetCurrentTexture()));
        }

        [Description("A measured next texture becomes the current texture of the next frame, and is measured only for that frame.")]
        [Test]
        public void MarkNextAsMeasured_NewFrame_CurrentIsMeasured()
        {
            m_History.Update(true);
            var nextTexture = m_History.GetNextTexture();
            m_History.MarkNextAsMeasured(1);

            m_History.Update(true);

            Assert.That(m_History.GetCurrentTexture(), Is.SameAs(nextTexture));
            Assert.That(m_History.isCurrentMeasured, Is.True);
            Assert.That(m_History.lastMeasuredFrame, Is.EqualTo(1));

            m_History.Update(true);

            Assert.That(m_History.isCurrentMeasured, Is.False);
        }

        [Description("The second pass of XR multi-pass keeps the measured state of the frame it repeats.")]
        [Test]
        public void MarkNextAsMeasured_SameFrame_KeepsCurrentMeasured()
        {
            m_History.Update(true);
            m_History.MarkNextAsMeasured(1);
            m_History.Update(true);

            m_History.Update(false);

            Assert.That(m_History.isCurrentMeasured, Is.True);
        }

        [Description("A copy of a measured current texture is measured too, and keeps the frame of the last measurement.")]
        [Test]
        public void MarkNextAsCopyOfCurrent_MeasuredCurrent_NextIsMeasured()
        {
            m_History.Update(true);
            m_History.MarkNextAsMeasured(1);
            m_History.Update(true);

            m_History.MarkNextAsCopyOfCurrent();
            m_History.Update(true);

            Assert.That(m_History.isCurrentMeasured, Is.True);
            Assert.That(m_History.lastMeasuredFrame, Is.EqualTo(1));
        }

        [Description("Once a camera cut applies the next exposure, the rest of the frame reads the next texture, and the current texture is left for the next frame's previous exposure.")]
        [Test]
        public void MarkNextAsApplied_SameFrame_AppliedTextureIsNext()
        {
            m_History.Update(true);
            var startTexture = m_History.GetCurrentTexture();
            Assert.That(m_History.GetAppliedTexture(), Is.SameAs(startTexture));

            m_History.MarkNextAsMeasured(1);
            m_History.MarkNextAsApplied();
            m_History.Update(false);

            Assert.That(m_History.GetAppliedTexture(), Is.SameAs(m_History.GetNextTexture()));
            Assert.That(m_History.GetCurrentTexture(), Is.SameAs(startTexture));
        }

        [Description("A new frame after a camera cut exposes with the applied texture and keeps the cut frame's starting exposure as its previous one.")]
        [Test]
        public void MarkNextAsApplied_NewFrame_PreviousIsStartTexture()
        {
            m_History.Update(true);
            var startTexture = m_History.GetCurrentTexture();
            var appliedTexture = m_History.GetNextTexture();
            m_History.MarkNextAsMeasured(1);
            m_History.MarkNextAsApplied();

            m_History.Update(true);

            Assert.That(m_History.isNextApplied, Is.False);
            Assert.That(m_History.GetCurrentTexture(), Is.SameAs(appliedTexture));
            Assert.That(m_History.GetAppliedTexture(), Is.SameAs(appliedTexture));
            Assert.That(m_History.GetPreviousTexture(), Is.SameAs(startTexture));
        }

        [Description("A reset releases the textures, and the next frame starts again without a previous or measured frame.")]
        [Test]
        public void Reset_ReleasesTexturesAndClearsPreviousFrame()
        {
            m_History.Update(true);
            m_History.MarkNextAsMeasured(1);
            m_History.Update(true);

            m_History.Reset();

            Assert.That(m_History.GetCurrentTexture(), Is.Null);

            m_History.Update(true);

            Assert.That(m_History.GetCurrentTexture(), Is.Not.Null);
            Assert.That(m_History.hasPreviousFrame, Is.False);
            Assert.That(m_History.isCurrentMeasured, Is.False);
            Assert.That(m_History.lastMeasuredFrame, Is.EqualTo(-1));
        }
    }
}
