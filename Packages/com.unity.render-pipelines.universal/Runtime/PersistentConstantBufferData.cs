using System;
using System.Diagnostics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace UnityEngine.Rendering.Universal
{
    // The float4s of a constant buffer that its owner creates, binds and disposes. Writes compare bits with the values
    // (Vector4 == is approximate, and some channels hold integers), and Upload skips SetData when no write changed them
    // since the last upload. The owner calls InvalidateUpload when it creates a buffer, whose memory starts undefined.
    // The GPU content must persist: on WebGL and WebGPU, Unity never recovers from a context or device loss anyway.
    internal unsafe struct PersistentConstantBufferData : IDisposable
    {
        NativeArray<Vector4> m_Data;
        Vector4* m_DataPtr;
        bool m_IsUploaded;

        internal readonly int sizeInBytes => m_Data.Length * sizeof(Vector4);
        internal readonly bool isUploaded => m_IsUploaded;

        internal PersistentConstantBufferData(int length)
        {
            m_Data = new NativeArray<Vector4>(length, Allocator.Persistent);
            m_DataPtr = (Vector4*)m_Data.GetUnsafePtr();
            m_IsUploaded = false;
        }

        public void Dispose()
        {
            if (m_Data.IsCreated)
                m_Data.Dispose();
            this = default;
        }

        internal void Write(int index, Vector4 value)
        {
            CheckRange(index, 1);
            uint4* dst = (uint4*)(m_DataPtr + index);
            uint4 src = *(uint4*)&value;
            if (math.any(*dst != src))
            {
                *dst = src;
                m_IsUploaded = false;
            }
        }

        // As 4 float4s, its columns: the float4x4 layout of the shaders.
        internal void Write(int index, Matrix4x4 value) => Write(index, (Vector4*)&value, 4);

        internal void Write(int index, Vector4[] values, int count)
        {
            CheckSource(values.Length, count);
            fixed (Vector4* src = values)
                Write(index, src, count);
        }

        internal void Write(int index, Matrix4x4[] values, int count)
        {
            CheckSource(values.Length, count);
            fixed (Matrix4x4* src = values)
                Write(index, (Vector4*)src, count * 4);
        }

        void Write(int index, Vector4* values, int count)
        {
            CheckRange(index, count);
            int size = count * sizeof(Vector4);
            if (UnsafeUtility.MemCmp(m_DataPtr + index, values, size) != 0)
            {
                UnsafeUtility.MemCpy(m_DataPtr + index, values, size);
                m_IsUploaded = false;
            }
        }

        internal void Upload(GraphicsBuffer buffer)
        {
            if (m_IsUploaded)
                return;

            buffer.SetData(m_Data);
            m_IsUploaded = true;
        }

        internal void InvalidateUpload() => m_IsUploaded = false;

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
        readonly void CheckRange(int index, int count)
        {
            if (m_DataPtr == null)
                throw new ObjectDisposedException(nameof(PersistentConstantBufferData));
            if (index < 0 || count < 0 || index + count > m_Data.Length)
                throw new ArgumentOutOfRangeException(nameof(index), $"Writing {count} float4s at {index} exceeds the length {m_Data.Length}.");
        }

        [Conditional("ENABLE_UNITY_COLLECTIONS_CHECKS")]
        static void CheckSource(int sourceLength, int count)
        {
            if (count > sourceLength)
                throw new ArgumentOutOfRangeException(nameof(count), $"Reading {count} elements from an array of {sourceLength}.");
        }
    }
}
