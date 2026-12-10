using UnityEngine.Rendering;
using UnityEngine.Rendering.UnifiedRayTracing;

namespace UnityEngine.PathTracing.Core
{
    internal sealed class RayQueryKernel
    {
        static readonly int k_DispatchThreadCountId = UnityEngine.Shader.PropertyToID("g_DispatchThreadCount");
        const uint k_MaxDispatchThreadGroupCount = 65535;

        public readonly ComputeShader Shader;
        public readonly int KernelIndex;
        public readonly uint ThreadGroupSizeX;
        readonly RayTracingBackend m_Backend;

        public RayQueryKernel(ComputeShader shader, string kernelName, RayTracingBackend backend)
        {
            Debug.Assert(shader != null);
            Shader = shader;
            m_Backend = backend;
            KernelIndex = shader.FindKernel(kernelName + (backend == RayTracingBackend.Hardware ? "Hardware" : "Compute"));
            shader.GetKernelThreadGroupSizes(KernelIndex, out ThreadGroupSizeX, out _, out _);
        }

        public ulong GetTraceScratchBufferRequiredSizeInBytes(uint threadCount)
        {
            if (m_Backend == RayTracingBackend.Hardware)
                return 0;
            return Rendering.RadeonRays.RadeonRaysAPI.GetTraceMemoryRequirements(threadCount) * sizeof(uint);
        }

        public void ResizeTraceScratchBuffer(uint threadCount, ref GraphicsBuffer traceScratchBuffer)
        {
            InlineRayTracing.ResizeScratchBufferForTrace(m_Backend, threadCount, 1, 1, ref traceScratchBuffer);
        }

        public void Dispatch(CommandBuffer cmd, GraphicsBuffer traceScratchBuffer, uint threadCount)
        {
            Debug.Assert(GetTraceScratchBufferRequiredSizeInBytes(threadCount) <= (traceScratchBuffer != null ? (ulong)traceScratchBuffer.count * (ulong)traceScratchBuffer.stride : 0), "The trace scratch buffer is too small.");
            uint threadGroupCount = GraphicsHelpers.DivUp(threadCount, ThreadGroupSizeX);
            Debug.Assert(threadGroupCount <= k_MaxDispatchThreadGroupCount, "Too many threads for a single dispatch.");

            InlineRayTracing.SetTraceScratchBuffer(cmd, Shader, KernelIndex, traceScratchBuffer);
            cmd.SetComputeIntParam(Shader, k_DispatchThreadCountId, (int)threadCount);
            cmd.DispatchCompute(Shader, KernelIndex, (int)threadGroupCount, 1, 1);
        }

        public void DispatchIndirect(CommandBuffer cmd, GraphicsBuffer traceScratchBuffer, GraphicsBuffer threadGroupCounts)
        {
            InlineRayTracing.SetTraceScratchBuffer(cmd, Shader, KernelIndex, traceScratchBuffer);
            cmd.DispatchCompute(Shader, KernelIndex, threadGroupCounts, 0);
        }
    }
}
