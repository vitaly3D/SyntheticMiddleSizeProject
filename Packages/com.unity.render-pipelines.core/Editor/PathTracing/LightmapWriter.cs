using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.PathTracing.Lightmapping;
using UnityEngine.Rendering;
using UnityEngine.Rendering.UnifiedRayTracing;

namespace UnityEditor.PathTracing.LightBakerBridge
{
    internal sealed class LightmapWriter : IDisposable
    {
        delegate NativeArray<byte> EncodeNativeArrayToR2D(NativeArray<byte> input, GraphicsFormat format, uint width, uint height, uint rowBytes);

        const GraphicsFormat ReadbackFormat = GraphicsFormat.R32G32B32A32_SFloat;

        readonly EncodeNativeArrayToR2D _encodeToR2D = FindR2DEncoder();
        readonly Thread _writerThread;
        readonly SemaphoreSlim _encodeRequested = new(0, 1);
        readonly ManualResetEventSlim _slotFree = new(true);

        RenderTexture _slot;
        NativeArray<byte> _slotPixels;
        uint _slotWidth;
        uint _slotHeight;
        string _slotPath;
        bool _slotInUse;
        bool _slotHandedToWriterThread;
        AsyncGPUReadbackRequest _readback;
        volatile string _writeFailure;
        bool _writeFailureLogged;
        volatile bool _disposing;

        public LightmapWriter()
        {
            _writerThread = new Thread(WriterThreadLoop) { Name = "Lightmap writer", IsBackground = true };
            _writerThread.Start();
        }

        public bool Write(CommandBuffer cmd, RenderTexture renderTex, IntegratedOutputType integratedOutputType, int lightmapIndex, string folderPath) =>
            Write(cmd, renderTex, LightmapIntegrationHelpers.IntegratedOutputTypeToComponentName(integratedOutputType), lightmapIndex, folderPath);

        public bool Write(CommandBuffer cmd, RenderTexture renderTex, string outputType, int lightmapIndex, string folderPath)
        {
            if (!WaitForPendingWrite())
                return false;

            try
            {
                Directory.CreateDirectory(folderPath);
            }
            catch (Exception e)
            {
                Debug.LogError($"Failed to create lightmap folder {folderPath}: {e.Message}");
                return false;
            }

            EnsureSlotMatches(renderTex);
            cmd.CopyTexture(renderTex, _slot);
            GraphicsHelpers.Flush(cmd);

            _slotInUse = true;
            _slotHandedToWriterThread = false;
            _slotPath = LightmapIntegrationHelpers.BuildLightmapComponentPath(outputType, lightmapIndex, folderPath);
            _slotFree.Reset();

            _readback = AsyncGPUReadback.RequestIntoNativeArray(ref _slotPixels, _slot, 0, ReadbackFormat, HandSlotToWriterThread);
            return true;
        }

        public void StartEncodingIfReadbackDone()
        {
            if (!_slotInUse || _slotHandedToWriterThread)
                return;

            _readback.Update();
            if (_readback.done)
                HandSlotToWriterThread(_readback);
        }

        public bool WaitForPendingWrite()
        {
            if (_slotInUse)
            {
                if (!_readback.done)
                    _readback.WaitForCompletion();
                HandSlotToWriterThread(_readback);
                _slotFree.Wait();
                _slotInUse = false;
            }

            if (_writeFailure == null)
                return true;

            if (!_writeFailureLogged)
            {
                Debug.LogError(_writeFailure);
                _writeFailureLogged = true;
            }
            return false;
        }

        void HandSlotToWriterThread(AsyncGPUReadbackRequest readback)
        {
            if (_slotHandedToWriterThread)
                return;
            _slotHandedToWriterThread = true;

            if (readback.hasError)
            {
                _writeFailure = $"Failed to read lightmap {_slotPath} back from the GPU.";
                _slotFree.Set();
                return;
            }
            _encodeRequested.Release();
        }

        void EnsureSlotMatches(RenderTexture renderTex)
        {
            bool slotMatches = _slot != null &&
                _slot.width == renderTex.width &&
                _slot.height == renderTex.height &&
                _slot.graphicsFormat == renderTex.graphicsFormat;
            if (slotMatches)
                return;

            ReleaseSlot();
            _slot = new RenderTexture(renderTex.width, renderTex.height, 0, renderTex.graphicsFormat)
            {
                name = "LightmapWriter slot",
                hideFlags = HideFlags.HideAndDontSave
            };
            _slot.Create();
            _slotWidth = (uint)renderTex.width;
            _slotHeight = (uint)renderTex.height;
            int byteCount = renderTex.width * renderTex.height * (int)GraphicsFormatUtility.GetBlockSize(ReadbackFormat);
            _slotPixels = new NativeArray<byte>(byteCount, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        void WriterThreadLoop()
        {
            while (true)
            {
                _encodeRequested.Wait();
                if (_disposing)
                    return;

                try
                {
                    EncodeAndWriteSlot();
                }
                catch (Exception e)
                {
                    _writeFailure = $"Failed to write lightmap {_slotPath}: {e.Message}";
                }
                _slotFree.Set();
            }
        }

        void EncodeAndWriteSlot()
        {
            NativeArray<byte> encoded = _encodeToR2D(_slotPixels, ReadbackFormat, _slotWidth, _slotHeight, 0);
            try
            {
                if (!encoded.IsCreated || encoded.Length == 0)
                {
                    _writeFailure = $"Failed to encode lightmap {_slotPath}.";
                    return;
                }

                using (var file = new FileStream(_slotPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    file.Write(encoded.AsReadOnlySpan());
                }
            }
            finally
            {
                if (encoded.IsCreated)
                    encoded.Dispose();
            }
        }

        static EncodeNativeArrayToR2D FindR2DEncoder()
        {
            EncodeNativeArrayToR2D encoder = null;
#if ENABLE_IMAGECONVERSION_MODULE
            MethodInfo encodeMethod = typeof(ImageConversion).GetMethod("EncodeNativeArrayToR2DInternal", BindingFlags.Static | BindingFlags.NonPublic);
            encoder = (EncodeNativeArrayToR2D)Delegate.CreateDelegate(typeof(EncodeNativeArrayToR2D), encodeMethod.MakeGenericMethod(typeof(byte)));
#endif
            Debug.Assert(encoder != null, "Lightmaps cannot be written without the Image Conversion module.");
            return encoder;
        }

        void ReleaseSlot()
        {
            if (_slot != null)
            {
                _slot.Release();
                CoreUtils.Destroy(_slot);
                _slot = null;
            }
            if (_slotPixels.IsCreated)
                _slotPixels.Dispose();
        }

        public void Dispose()
        {
            WaitForPendingWrite();
            _disposing = true;
            _encodeRequested.Release();
            _writerThread.Join();
            ReleaseSlot();
            _encodeRequested.Dispose();
            _slotFree.Dispose();
        }
    }
}
