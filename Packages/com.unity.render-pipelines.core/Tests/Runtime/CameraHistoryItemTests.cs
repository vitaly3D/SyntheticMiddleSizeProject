using NUnit.Framework;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.Tests
{
    class CameraHistoryItemTests
    {
        class TwoTextureHistory : CameraHistoryItem
        {
            int m_FirstId;
            int m_SecondId;

            public override void OnCreate(BufferedRTHandleSystem owner, uint typeId)
            {
                base.OnCreate(owner, typeId);
                m_FirstId = MakeId(0);
                m_SecondId = MakeId(1);
            }

            public override void Reset()
            {
                ReleaseHistoryFrameRT(m_FirstId);
                ReleaseHistoryFrameRT(m_SecondId);
            }

            public RTHandle AllocFirst(ref RenderTextureDescriptor desc) => AllocHistoryFrameRT(m_FirstId, 1, ref desc, "First");
            public RTHandle AllocSecond(ref RenderTextureDescriptor desc) => AllocHistoryFrameRT(m_SecondId, 1, ref desc, "Second");
            public RTHandle GetFirst() => GetCurrentFrameRT(m_FirstId);
            public RTHandle GetSecond() => GetCurrentFrameRT(m_SecondId);
        }

        BufferedRTHandleSystem m_Storage;
        TwoTextureHistory m_History;

        [SetUp]
        public void SetUp()
        {
            m_Storage = new BufferedRTHandleSystem();
            m_History = new TwoTextureHistory();
            m_History.OnCreate(m_Storage, 1);
        }

        [TearDown]
        public void TearDown()
        {
            m_History.Reset();
            m_Storage.Dispose();
        }

        [Description("AllocHistoryFrameRT returns the current frame of the id it allocates, for every id of the type.")]
        [Test]
        public void AllocHistoryFrameRT_ReturnsCurrentFrameOfAllocatedId()
        {
            var desc = new RenderTextureDescriptor(1, 1, GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.None);

            var first = m_History.AllocFirst(ref desc);
            var second = m_History.AllocSecond(ref desc);

            Assert.That(first, Is.Not.Null);
            Assert.That(first, Is.SameAs(m_History.GetFirst()));
            Assert.That(second, Is.SameAs(m_History.GetSecond()));
            Assert.That(second, Is.Not.SameAs(first));
        }
    }
}
