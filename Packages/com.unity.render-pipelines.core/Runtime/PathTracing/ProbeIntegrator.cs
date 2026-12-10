using System;
using UnityEngine.LightTransport;
using UnityEngine.PathTracing.Core;
using UnityEngine.Rendering;
using UnityEngine.Rendering.UnifiedRayTracing;
using UnityEngine.Rendering.Sampling;
using UnityEngine.PathTracing.Lightmapping;

namespace UnityEngine.PathTracing.Integration
{
    internal class ProbeIntegratorResources
    {
        internal RayQueryKernel IndirectShader;
        internal RayQueryKernel DirectStochasticLightShader;
        internal RayQueryKernel DirectDirectionalAndEnviromentShader;
        internal RayQueryKernel ValidityShader;
        internal RayQueryKernel OcclusionShader;
        internal SegmentedReduction GatherKernel;
    }

    internal class ProbeIntegrator : IDisposable
    {
        GraphicsBuffer _positionsBuffer;
        SamplingResources _samplingResources;
        ProbeIntegratorResources _resourceLibrary;
        GraphicsBuffer _traceScratchBuffer;
        GraphicsBuffer _nextSampleIndexBuffer;
        RTHandle _emptyExposureTexture;
        private BakeProgressState _progressState;

        // This is a magic number, chosen to be a decent balance between performance and memory usage.
        // This will use at maximum (1024 * 1024) * 27 * 4 bytes = 108 MB of VRAM for the expansion buffer when using SH.
        const uint maxTotalSamplesPerDispatch = 1024 * 1024;

        const uint k_PathRegenerationThreadCount = 256 * 1024;
        static readonly uint[] k_ZeroSampleIndex = { 0 };

        private static class ShaderProperties
        {
            public static readonly int Positions = Shader.PropertyToID("g_Positions");
            public static readonly int ExpansionOffset = Shader.PropertyToID("g_ExpansionOffset");
            public static readonly int PositionsOffset = Shader.PropertyToID("g_PositionsOffset");
            public static readonly int RadianceShl2 = Shader.PropertyToID("g_RadianceShl2");
            public static readonly int RadianceShl2Offset = Shader.PropertyToID("g_RadianceShl2Offset");
            public static readonly int Validity = Shader.PropertyToID("g_Validity");
            public static readonly int ValidityOffset = Shader.PropertyToID("g_ValidityOffset");
            public static readonly int SampleOffset = Shader.PropertyToID("g_SampleOffset");
            public static readonly int SampleCount = Shader.PropertyToID("g_SampleCount");
            public static readonly int ExpandedSampleCount = Shader.PropertyToID("g_ExpandedSampleCount");
            public static readonly int NextSampleIndex = Shader.PropertyToID("g_NextSampleIndex");
            public static readonly int Occlusion = Shader.PropertyToID("g_Occlusion");
            public static readonly int OcclusionOffset = Shader.PropertyToID("g_OcclusionOffset");
            public static readonly int PerProbeLightIndices = Shader.PropertyToID("g_PerProbeLightIndices");
            public static readonly int PerProbeLightIndicesOffset = Shader.PropertyToID("g_PerProbeLightIndicesOffset");
            public static readonly int MaxLightsPerProbe = Shader.PropertyToID("g_MaxLightsPerProbe");
            public static readonly int LightIndexInCell = Shader.PropertyToID("g_LightIndexInCell");
        }

        internal void Prepare(GraphicsBuffer positionsBuffer, ProbeIntegratorResources integrationResources, SamplingResources samplingResources)
        {
            // First release any previously allocated resources, prepare may be called multiple times
            ReleaseExistingAllocations();

            _positionsBuffer = positionsBuffer;
            _resourceLibrary = integrationResources;
            _samplingResources = samplingResources;
            _emptyExposureTexture = RTHandles.Alloc(1, 1, enableRandomWrite: true, name: "Empty EV100 Exposure");
            _nextSampleIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        }

        // We need 2 buffers for expansion and gathering: 1 buffer to store expanded samples, and 1 buffer to use as scratch space for the segmented reduction.
        public static void GetScratchBufferSizesInDwords(uint outputStride, uint positionCount, uint sampleCount, out uint expansionBufferSize, out uint reductionBufferSize)
        {
            uint maxProbesPerDispatch = maxTotalSamplesPerDispatch / sampleCount;
            expansionBufferSize = Math.Min(maxTotalSamplesPerDispatch, positionCount * sampleCount) * outputStride;
            reductionBufferSize = SegmentedReduction.GetScratchBufferSizeInDwords(sampleCount, outputStride, Math.Min(maxProbesPerDispatch, positionCount));
        }

        public static void GetRadianceScratchBufferSizesInDwords(uint positionCount, uint sampleCount, out uint expansionBufferSize, out uint reductionBufferSize)
            => GetScratchBufferSizesInDwords(27, positionCount, sampleCount, out expansionBufferSize, out reductionBufferSize);

        public static void GetValidityScratchBufferSizesInDwords(uint positionCount, uint sampleCount, out uint expansionBufferSize, out uint reductionBufferSize)
            => GetScratchBufferSizesInDwords(1, positionCount, sampleCount, out expansionBufferSize, out reductionBufferSize);

        public static void GetOcclusionScratchBufferSizesInDwords(uint maxLightsPerProbe, uint positionCount, uint sampleCount, out uint expansionBufferSize, out uint reductionBufferSize)
            => GetScratchBufferSizesInDwords(maxLightsPerProbe, positionCount, sampleCount, out expansionBufferSize, out reductionBufferSize);

        private void DispatchRadianceEstimationKernel(
            CommandBuffer cmd,
            RayQueryKernel shader,
            World world,
            uint positionOffset,
            uint positionCount,
            uint bounceCount,
            uint sampleOffset,
            uint sampleCount,
            LightSamplingMode lightSamplingMode,
            uint risCandidateCount,
            uint maxLightsInAnyCell,
            float environmentIntensityMultiplier,
            GraphicsBuffer radianceShl2,
            uint radianceOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            bool usePathRegeneration)
        {
            Debug.Assert(world.GetAccelerationStructure() != null);

            // General path tracing parameters
            Util.SetLightSamplingKeyword(cmd, shader, lightSamplingMode);
            bool preExpose = false;
            Util.BindPathTracingInputs(cmd, shader, risCandidateCount, preExpose, (int)bounceCount, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyExposureTexture);
            Util.BindWorld(cmd, shader, world);

            const uint floatsPerSH = 27;
            DispatchProbeKernel(cmd, shader, positionOffset, positionCount, sampleOffset, sampleCount, floatsPerSH, ShaderProperties.RadianceShl2, radianceShl2, radianceOffset, expansionBuffer, reductionBuffer,
                bounceCount, lightSamplingMode == LightSamplingMode.RoundRobin, maxLightsInAnyCell, usePathRegeneration);
        }

        private void DispatchProbeKernel(
            CommandBuffer cmd,
            RayQueryKernel shader,
            uint positionOffset,
            uint positionCount,
            uint sampleOffset,
            uint sampleCount,
            uint outputStride,
            int outputBufferPropertyID,
            GraphicsBuffer outputBuffer,
            uint outputOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            uint bounceCount,
            bool roundRobin,
            uint maxLightsInAnyCell,
            bool usePathRegeneration)
        {
            // Set constant kernel parameters
            cmd.SetComputeBufferParam(shader.Shader, shader.KernelIndex, ShaderProperties.Positions, _positionsBuffer);
            cmd.SetComputeIntParam(shader.Shader, ShaderProperties.SampleCount, (int)sampleCount);
            cmd.SetComputeBufferParam(shader.Shader, shader.KernelIndex, outputBufferPropertyID, expansionBuffer);
            if (usePathRegeneration)
                cmd.SetComputeBufferParam(shader.Shader, shader.KernelIndex, ShaderProperties.NextSampleIndex, _nextSampleIndexBuffer);

            uint totalSamples = positionCount * sampleCount;
            uint maxThreadsPerDispatch = Math.Min(maxTotalSamplesPerDispatch, totalSamples);
            if (usePathRegeneration)
                maxThreadsPerDispatch = Math.Min(maxThreadsPerDispatch, k_PathRegenerationThreadCount);
            shader.ResizeTraceScratchBuffer(maxThreadsPerDispatch, ref _traceScratchBuffer);

            uint maxProbesPerDispatch = Math.Max(maxTotalSamplesPerDispatch / sampleCount, 1);

            // This outer loop is only here to handle the case where sampleCount > maxTotalSamplesPerDispatch,
            // which is possible, but extremely unlikely. In this case, we just run the entire integation loop multiple times.
            for (uint sampleWindow = 0; sampleWindow < sampleCount; sampleWindow += maxTotalSamplesPerDispatch)
            {
                cmd.SetComputeIntParam(shader.Shader, ShaderProperties.SampleOffset, (int)sampleOffset + (int)sampleWindow);

                // Loop over chunks of probes, calculate all samples for each chunk.
                for (uint probeOffset = 0; probeOffset < positionCount; probeOffset += maxProbesPerDispatch)
                {
                    cmd.SetComputeIntParam(shader.Shader, ShaderProperties.ExpansionOffset, (int)probeOffset);
                    cmd.SetComputeIntParam(shader.Shader, ShaderProperties.PositionsOffset, (int)positionOffset + (int)probeOffset);

                    // Calculate as many samples as possible given the budget
                    uint probesToDispatch = Math.Min(maxProbesPerDispatch, positionCount - probeOffset);
                    uint samplesToDispatch = probesToDispatch * sampleCount;
                    uint threadsToDispatch = samplesToDispatch;
                    if (usePathRegeneration)
                    {
                        threadsToDispatch = Math.Min(samplesToDispatch, k_PathRegenerationThreadCount);
                        cmd.SetComputeIntParam(shader.Shader, ShaderProperties.ExpandedSampleCount, (int)samplesToDispatch);
                    }

                    uint loopCount = roundRobin ? maxLightsInAnyCell : 1;
                    for (int lightIndexInCell = 0; lightIndexInCell < loopCount; ++lightIndexInCell)
                    {
                        if (usePathRegeneration)
                            cmd.SetBufferData(_nextSampleIndexBuffer, k_ZeroSampleIndex);
                        cmd.SetComputeIntParam(shader.Shader, ShaderProperties.LightIndexInCell, lightIndexInCell);
                        shader.Dispatch(cmd, _traceScratchBuffer, threadsToDispatch);
                    }

                    // Perform reduction of each probes samples
                    _resourceLibrary.GatherKernel.TwoPassSegmentedReduction(
                        cmd,
                        sampleCount,
                        outputStride,
                        probesToDispatch,
                        0,
                        outputOffset + probeOffset,
                        expansionBuffer,
                        reductionBuffer,
                        outputBuffer,
                        false);

                    // Chip-off work steps based on the current request
                    ulong workStepsForThisRequest = CalculateWorkSteps(probesToDispatch, sampleCount, bounceCount);
                    // We need some resource in order to be able to get an async readback, outputBuffer is as good a candidate as any other
                    cmd.RequestAsyncReadback(outputBuffer, 1, 0, _ => { _progressState.IncrementCompletedWorkSteps(workStepsForThisRequest); });

                    GraphicsHelpers.Flush(cmd);
                }
            }
        }
        internal static ulong CalculateWorkSteps(ulong probesCount, ulong sampleCount, ulong bounceCount, ulong multiplier = 1) =>
            probesCount * sampleCount * (0 == bounceCount ? 1 : bounceCount) * multiplier;
        internal static ulong CalculateWorkStepsIndirectRadiance(ulong probesCount, ulong sampleCount, ulong bounceCount) => CalculateWorkSteps(probesCount, sampleCount, bounceCount, 1);
        internal static ulong CalculateWorkStepsDirectRadiance(ulong probesCount, ulong sampleCount) => CalculateWorkSteps(probesCount, sampleCount, 0, 2);
        internal static ulong CalculateWorkStepsOcclusion(ulong probesCount, ulong sampleCount) => CalculateWorkSteps(probesCount, sampleCount, 0, 1);
        internal static ulong CalculateWorkStepsValidity(ulong probesCount, ulong sampleCount) => CalculateWorkSteps(probesCount, sampleCount, 0, 1);

        internal void EstimateIndirectRadianceShl2(
            CommandBuffer cmd,
            World world,
            uint positionOffset,
            uint positionCount,
            uint bounceCount,
            uint sampleOffset,
            uint sampleCount,
            LightSamplingMode lightSamplingMode,
            uint risCandidateCount,
            uint maxLightsInAnyCell,
            EmissiveSamplingMode emissiveSamplingMode,
            bool ignoreEnvironment,
            GraphicsBuffer radianceShl2,
            uint radianceOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            bool hasTerrains)
        {
            // Zero initialize output buffer
            const uint floatsPerSH = 27;
            cmd.SetBufferData(radianceShl2, new float[positionCount * floatsPerSH]);

            float environmentIntensityMultiplier = ignoreEnvironment ? 0.0f : 1.0f;
            Util.SetEmissiveSamplingKeyword(cmd, _resourceLibrary.IndirectShader, emissiveSamplingMode);
            Util.SetTerrainRayMarchingKeyword(cmd, _resourceLibrary.IndirectShader, hasTerrains);
            Util.SetTransmissionKeyword(cmd, _resourceLibrary.IndirectShader, world.HasTransmissiveMaterials());
            DispatchRadianceEstimationKernel(cmd, _resourceLibrary.IndirectShader, world, positionOffset, positionCount, bounceCount, sampleOffset, sampleCount, lightSamplingMode, risCandidateCount, maxLightsInAnyCell, environmentIntensityMultiplier, radianceShl2, radianceOffset, expansionBuffer, reductionBuffer, true);
        }

        internal void EstimateDirectRadianceShl2(
            CommandBuffer cmd,
            World world,
            uint positionOffset,
            uint positionCount,
            uint sampleOffset,
            uint sampleCount,
            LightSamplingMode lightSamplingMode,
            uint risCandidateCount,
            uint maxLightsInAnyCell,
            bool ignoreEnvironment,
            GraphicsBuffer radianceShl2,
            uint radianceOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            bool hasTerrains)
        {
            // Zero initialize output buffer
            const uint floatsPerSH = 27;
            cmd.SetBufferData(radianceShl2, new float[positionCount * floatsPerSH]);

            float environmentIntensityMultiplier = ignoreEnvironment ? 0.0f : 1.0f;
            Util.SetTerrainRayMarchingKeyword(cmd, _resourceLibrary.DirectStochasticLightShader, hasTerrains);
            DispatchRadianceEstimationKernel(cmd, _resourceLibrary.DirectStochasticLightShader, world, positionOffset, positionCount, 0, sampleOffset, sampleCount, lightSamplingMode, risCandidateCount, maxLightsInAnyCell, environmentIntensityMultiplier, radianceShl2, radianceOffset, expansionBuffer, reductionBuffer, false);
            Util.SetTerrainRayMarchingKeyword(cmd, _resourceLibrary.DirectDirectionalAndEnviromentShader, hasTerrains);
            DispatchRadianceEstimationKernel(cmd, _resourceLibrary.DirectDirectionalAndEnviromentShader, world, positionOffset, positionCount, 0, sampleOffset, sampleCount, LightSamplingMode.Uniform, risCandidateCount, maxLightsInAnyCell, environmentIntensityMultiplier, radianceShl2, radianceOffset, expansionBuffer, reductionBuffer, false);
        }

        internal void EstimateValidity(
            CommandBuffer cmd,
            World world,
            uint positionOffset,
            uint positionCount,
            uint sampleOffset,
            uint sampleCount,
            GraphicsBuffer validity,
            uint validityOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            bool hasTerrains)
        {
            var validityShader = _resourceLibrary.ValidityShader;

            // General path tracing parameters
            Util.BindAccelerationStructure(cmd, validityShader, world.GetAccelerationStructure());
            Util.BindMaterialsAndTextures(cmd, validityShader, world);
            world.GetAccelerationStructure().BindTerrainResources(cmd, validityShader.Shader, validityShader.KernelIndex);
            SamplingResources.Bind(cmd, _samplingResources);

            Util.SetTerrainRayMarchingKeyword(cmd, validityShader, hasTerrains);
            DispatchProbeKernel(cmd, validityShader, positionOffset, positionCount, sampleOffset, sampleCount, 1, ShaderProperties.Validity, validity, validityOffset, expansionBuffer, reductionBuffer,
                0, false, 0, false);
        }

        internal void EstimateLightOcclusion(
            CommandBuffer cmd,
            World world,
            uint positionOffset,
            uint positionCount,
            uint sampleOffset,
            uint sampleCount,
            uint maxLightsPerProbe,
            GraphicsBuffer perProbeLightIndices,
            uint perProbeLightIndicesOffset,
            GraphicsBuffer occlusion,
            uint occlusionOffset,
            GraphicsBuffer expansionBuffer,
            GraphicsBuffer reductionBuffer,
            bool hasTerrains)
        {
            var occlusionShader = _resourceLibrary.OcclusionShader;

            // General path tracing parameters
            Util.BindWorld(cmd, occlusionShader, world);
            SamplingResources.Bind(cmd, _samplingResources);

            cmd.SetComputeBufferParam(occlusionShader.Shader, occlusionShader.KernelIndex, ShaderProperties.PerProbeLightIndices, perProbeLightIndices);
            cmd.SetComputeIntParam(occlusionShader.Shader, ShaderProperties.PerProbeLightIndicesOffset, (int)perProbeLightIndicesOffset);
            cmd.SetComputeIntParam(occlusionShader.Shader, ShaderProperties.MaxLightsPerProbe, (int)maxLightsPerProbe);

            Util.SetTerrainRayMarchingKeyword(cmd, occlusionShader, hasTerrains);
            DispatchProbeKernel(cmd, occlusionShader, positionOffset, positionCount, sampleOffset, sampleCount, maxLightsPerProbe, ShaderProperties.Occlusion, occlusion, occlusionOffset, expansionBuffer, reductionBuffer,
                0, false, 0, false);
        }

        private void ReleaseExistingAllocations()
        {
            _emptyExposureTexture?.Release();
            _traceScratchBuffer?.Dispose();
            _traceScratchBuffer = null;
            _nextSampleIndexBuffer?.Dispose();
            _nextSampleIndexBuffer = null;
            _samplingResources = null;
        }

        public void Dispose()
        {
            ReleaseExistingAllocations();
        }

        public void SetProgressReporter(BakeProgressState progressState) => _progressState = progressState;
    }
}
