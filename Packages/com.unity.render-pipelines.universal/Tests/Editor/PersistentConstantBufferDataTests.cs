using System;
using NUnit.Framework;

namespace UnityEngine.Rendering.Universal.Tests
{
    [TestFixture]
    class PersistentConstantBufferDataTests
    {
        const int k_Length = 8;

        PersistentConstantBufferData m_Data;
        GraphicsBuffer m_Buffer;

        [SetUp]
        public void SetUp()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Creating the constant buffer needs a graphics device.");

            m_Data = new PersistentConstantBufferData(k_Length);
            m_Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant, k_Length, 16) { name = nameof(PersistentConstantBufferDataTests) };
        }

        [TearDown]
        public void TearDown()
        {
            m_Buffer?.Dispose();
            m_Buffer = null;
            m_Data.Dispose();
        }

        static float NextFloat(float value) => BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(value) + 1);

        [Test]
        public void NewData_IsUploadedOnce()
        {
            Assert.IsFalse(m_Data.isUploaded, "The values were never sent, so the first upload must send them.");

            m_Data.Upload(m_Buffer);

            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void InvalidateUpload_IsUploadedAgain()
        {
            m_Data.Upload(m_Buffer);

            m_Data.InvalidateUpload();
            Assert.IsFalse(m_Data.isUploaded, "The memory of a new buffer starts undefined, so the next upload must send the values.");

            m_Data.Upload(m_Buffer);
            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void Write_SameValue_IsNotUploadedAgain()
        {
            m_Data.Write(3, new Vector4(1f, 2f, 3f, 4f));
            m_Data.Upload(m_Buffer);

            m_Data.Write(3, new Vector4(1f, 2f, 3f, 4f));

            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void Write_NewValue_IsUploaded()
        {
            m_Data.Upload(m_Buffer);

            m_Data.Write(3, new Vector4(1f, 2f, 3f, 4f));
            Assert.IsFalse(m_Data.isUploaded);

            m_Data.Upload(m_Buffer);
            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void Write_ComparesBits()
        {
            m_Data.Write(1, new Vector4(1f, 0f, 0f, 0f));
            m_Data.Upload(m_Buffer);

            // Vector4 == treats these as equal, but they are different values for the shaders.
            m_Data.Write(1, new Vector4(NextFloat(1f), 0f, 0f, 0f));
            Assert.IsFalse(m_Data.isUploaded, "A change of one bit must be uploaded.");
            m_Data.Upload(m_Buffer);

            m_Data.Write(2, new Vector4(-0f, 0f, 0f, 0f));
            Assert.IsFalse(m_Data.isUploaded, "-0 and +0 have different bits, for example in channels that hold integers as float bits.");
            m_Data.Upload(m_Buffer);

            // Vector4 == treats NaN as different from itself, but the same bits need no upload.
            var nan = new Vector4(BitConverter.Int32BitsToSingle(0x7FC00001), 0f, 0f, 0f);
            m_Data.Write(4, nan);
            m_Data.Upload(m_Buffer);
            m_Data.Write(4, nan);
            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void WriteMatrix_WritesTheColumns()
        {
            var matrix = Matrix4x4.TRS(new Vector3(1f, 2f, 3f), Quaternion.Euler(10f, 20f, 30f), new Vector3(1f, 2f, 3f));
            m_Data.Write(2, matrix);
            m_Data.Upload(m_Buffer);

            for (int column = 0; column < 4; ++column)
                m_Data.Write(2 + column, matrix.GetColumn(column));

            Assert.IsTrue(m_Data.isUploaded, "A matrix must be written as its 4 columns, the float4x4 layout of the shaders.");
        }

        [Test]
        public void WriteMatrices_WritesEachMatrixAsItsColumns()
        {
            var matrices = new[] { Matrix4x4.Translate(new Vector3(1f, 2f, 3f)), Matrix4x4.Scale(new Vector3(2f, 3f, 4f)) };
            m_Data.Write(0, matrices, 2);
            m_Data.Upload(m_Buffer);

            for (int i = 0; i < matrices.Length; ++i)
            {
                for (int column = 0; column < 4; ++column)
                    m_Data.Write(i * 4 + column, matrices[i].GetColumn(column));
            }

            Assert.IsTrue(m_Data.isUploaded);
        }

        [Test]
        public void WriteArray_WritesOnlyTheFirstCount()
        {
            var values = new[] { new Vector4(1f, 1f, 1f, 1f), new Vector4(2f, 2f, 2f, 2f), new Vector4(3f, 3f, 3f, 3f) };
            m_Data.Write(4, values, 2);
            m_Data.Upload(m_Buffer);

            m_Data.Write(4, values[0]);
            m_Data.Write(5, values[1]);
            m_Data.Write(6, Vector4.zero);

            Assert.IsTrue(m_Data.isUploaded, "The first two elements were written, the third one still holds zero.");
        }

#if ENABLE_UNITY_COLLECTIONS_CHECKS
        [Test]
        public void Write_OutOfRange_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => m_Data.Write(k_Length, Vector4.one));
            Assert.Throws<ArgumentOutOfRangeException>(() => m_Data.Write(k_Length - 2, Matrix4x4.identity));
            Assert.Throws<ArgumentOutOfRangeException>(() => m_Data.Write(-1, new Vector4[1], 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => m_Data.Write(0, new Vector4[1], 2));
        }
#endif

        [Test]
        public void Dispose_ReleasesTheValues()
        {
            Assert.AreEqual(k_Length * 16, m_Data.sizeInBytes);

            m_Data.Dispose();

            Assert.AreEqual(0, m_Data.sizeInBytes);
        }
    }
}
