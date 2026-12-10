using System;
using Unity.Mathematics;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using UnityEngine.PathTracing.Core;
using UnityEngine.PathTracing.Lightmapping;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Sampling;
using UnityEngine.Rendering.UnifiedRayTracing;

namespace UnityEngine.PathTracing.Integration
{
    internal enum AntiAliasingType { Stochastic, SuperSampling };

    internal static class LightmapIntegratorShaderIDs
    {
        /// <summary>
        /// Profiles a single ray-tracing accumulation pass over expanded (super-sampled) texel data,
        /// shared across all lightmap integrator types (direct, indirect, AO, validity, shadow mask).
        /// </summary>
        public static readonly ProfilerMarker k_AccumulationExpanded =
            new ProfilerMarker(ProfilerCategory.Render, "Accumulation (Expanded)",
                MarkerFlags.Default | MarkerFlags.SampleGPU);

        /// <summary>
        /// Profiles the GBuffer debug visualization pass that writes world-space hit data
        /// from the expanded GBuffer into a lightmap-sized output buffer.
        /// </summary>
        public static readonly ProfilerMarker k_GBufferDebug =
            new ProfilerMarker(ProfilerCategory.Render, "GBuffer Debug",
                MarkerFlags.Default | MarkerFlags.SampleGPU);

        public static readonly int LightmapInOut = Shader.PropertyToID("g_LightmapInOut");
        public static readonly int DirectionalInOut = Shader.PropertyToID("g_DirectionalInOut");
        public static readonly int AdaptiveInOut = Shader.PropertyToID("g_AdaptiveInOut");
        public static readonly int AdaptiveSampling = Shader.PropertyToID("g_AdaptiveSampling");
        public static readonly int AdaptiveStopSamples = Shader.PropertyToID("g_AdaptiveStopSamples");
        public static readonly int AdaptiveCheckIfFullyConverged = Shader.PropertyToID("g_AdaptiveCheckIfFullyConverged");
        public static readonly int AdaptiveThreshold = Shader.PropertyToID("g_AdaptiveThreshold");
        public static readonly int AccumulateDirectional = Shader.PropertyToID("g_AccumulateDirectional");
        public static readonly int SampleCountInOut = Shader.PropertyToID("g_SampleCountInOut");
        public static readonly int SampleCountIn = Shader.PropertyToID("g_SampleCountIn");
        public static readonly int ShaderLocalToWorld = Shader.PropertyToID("g_ShaderLocalToWorld");
        public static readonly int ShaderLocalToWorldNormals = Shader.PropertyToID("g_ShaderLocalToWorldNormals");
        public static readonly int InstanceGeometryIndex = Shader.PropertyToID("g_InstanceGeometryIndex");
        public static readonly int TerrainIndex = Shader.PropertyToID("g_TerrainIndex");
        public static readonly int GISampleCount = Shader.PropertyToID("g_GISampleCount");
        public static readonly int AOMaxDistance = Shader.PropertyToID("g_AOMaxDistance");
        public static readonly int InputSampleCountInW = Shader.PropertyToID("g_InputSampleCountInW");
        public static readonly int Normals = Shader.PropertyToID("g_Normals");
        public static readonly int TextureWidth = Shader.PropertyToID("g_TextureWidth");
        public static readonly int TextureHeight = Shader.PropertyToID("g_TextureHeight");
        public static readonly int ReceiveShadows = Shader.PropertyToID("g_ReceiveShadows");
        public static readonly int PushOff = Shader.PropertyToID("g_PushOff");
        public static readonly int IndirectDispatchDimensions = Shader.PropertyToID("g_IndirectDispatchDimensions");
        public static readonly int IndirectDispatchoriginalDimensions = Shader.PropertyToID("g_IndirectDispatchOriginalDimensions");
        public static readonly int InputBufferSelector = Shader.PropertyToID("g_InputBufferSelector");
        public static readonly int InputBufferLength = Shader.PropertyToID("g_InputBufferLength");
        public static readonly int InputBuffer0 = Shader.PropertyToID("g_InputBuffer0");
        public static readonly int InputBuffer1 = Shader.PropertyToID("g_InputBuffer1");
        public static readonly int SelectionOutput = Shader.PropertyToID("g_SelectionOutput");
        public static readonly int GBuffer = Shader.PropertyToID("g_GBuffer");
        public static readonly int SampleOffset = Shader.PropertyToID("g_SampleOffset");
        public static readonly int StochasticAntialiasing = Shader.PropertyToID("g_StochasticAntialiasing");
        public static readonly int SuperSampleWidth = Shader.PropertyToID("g_SuperSampleWidth");
        public static readonly int Float3Buffer = Shader.PropertyToID("g_Float3Buffer");
        public static readonly int DestinationTexture = Shader.PropertyToID("g_DestinationTexture");
        public static readonly int SourceTexture = Shader.PropertyToID("g_SourceTexture");
        public static readonly int SourceX = Shader.PropertyToID("g_SourceX");
        public static readonly int SourceY = Shader.PropertyToID("g_SourceY");
        public static readonly int SourceWidth = Shader.PropertyToID("g_SourceWidth");
        public static readonly int SourceHeight = Shader.PropertyToID("g_SourceHeight");
        public static readonly int DestinationX = Shader.PropertyToID("g_DestinationX");
        public static readonly int DestinationY = Shader.PropertyToID("g_DestinationY");
        public static readonly int TextureInOut = Shader.PropertyToID("g_TextureInOut");
        public static readonly int ExpandedOutput = Shader.PropertyToID("g_ExpandedOutput");
        public static readonly int ExpandedOutputDirectional = Shader.PropertyToID("g_ExpandedOutputDirectional");
        public static readonly int ExpandedSampleCountInW = Shader.PropertyToID("g_ExpandedSampleCountInW");
        public static readonly int ExpandedTexelSampleWidth = Shader.PropertyToID("g_ExpandedTexelSampleWidth");
        public static readonly int MaxLocalSampleCount = Shader.PropertyToID("g_MaxLocalSampleCount");
        public static readonly int LightIndexInCell = Shader.PropertyToID("g_LightIndexInCell");
        public static readonly int SourceBuffer = Shader.PropertyToID("g_SourceBuffer");
        public static readonly int SourceLength = Shader.PropertyToID("g_SourceLength");
        public static readonly int SourceStride = Shader.PropertyToID("g_SourceStride");
        public static readonly int GBufferLength = Shader.PropertyToID("g_GBufferLength");
        public static readonly int CompactedGBuffer = Shader.PropertyToID("g_CompactedGBuffer");
        public static readonly int CompactedGBufferLength = Shader.PropertyToID("g_CompactedGBufferLength");
        public static readonly int InstanceWidth = Shader.PropertyToID("g_InstanceWidth");
        public static readonly int ChunkOffsetX = Shader.PropertyToID("g_ChunkOffsetX");
        public static readonly int ChunkOffsetY = Shader.PropertyToID("g_ChunkOffsetY");
        public static readonly int LightmapSamplesExpanded = Shader.PropertyToID("g_LightmapSamplesExpanded");
        public static readonly int NextSampleIndex = Shader.PropertyToID("g_NextSampleIndex");
    }

    internal class LightmapOccupancyIntegrator
    {
        private ComputeShader _occupancyShader;
        private int _occupancyKernel;

        public void Prepare(ComputeShader occupancyShader)
        {
            _occupancyShader = occupancyShader;
            Debug.Assert(_occupancyShader != null);
            _occupancyKernel = _occupancyShader.FindKernel("BlitOccupancy");
        }

        public void Accumulate(
            CommandBuffer cmd,
            Vector2Int instanceTexelSize,
            Vector2Int instanceTexelOffset,
            UVFallbackBuffer uvFallbackBuffer,
            RenderTexture output)
        {
            uvFallbackBuffer.Bind(cmd, _occupancyShader, _occupancyKernel, instanceTexelOffset);
            cmd.SetComputeTextureParam(_occupancyShader, _occupancyKernel, LightmapIntegratorShaderIDs.LightmapInOut, output);
            _occupancyShader.GetKernelThreadGroupSizes(_occupancyKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_occupancyShader, _occupancyKernel, GraphicsHelpers.DivUp(instanceTexelSize.x, x), GraphicsHelpers.DivUp(instanceTexelSize.y, y), 1);
        }
    }

    internal class LightmapDirectIntegrator : System.IDisposable
    {
        private RayQueryKernel _stochasticLightShader;
        private RayQueryKernel _directionalAndEnvironmentShader;
        private ComputeShader _normalizationShader;
        private int _normalizationKernel;
        private int _directionalNormalizationKernel;
        private SamplingResources _samplingResources;
        private RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public LightmapDirectIntegrator()
        {
        }

        public void SetupLightSamplingKeywords(CommandBuffer cmd, LightSamplingMode lightSamplingMode, EmissiveSamplingMode emissiveSamplingMode)
        {
            Util.SetLightSamplingKeyword(cmd, _stochasticLightShader, lightSamplingMode);
            Util.SetLightSamplingKeyword(cmd, _directionalAndEnvironmentShader, lightSamplingMode);
            Util.SetEmissiveSamplingKeyword(cmd, _stochasticLightShader, emissiveSamplingMode);
            Util.SetEmissiveSamplingKeyword(cmd, _directionalAndEnvironmentShader, emissiveSamplingMode);
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _stochasticLightShader, hasTerrains);
            Util.SetTerrainRayMarchingKeyword(cmd, _directionalAndEnvironmentShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel stochasticLightShader, RayQueryKernel directionalAndEnvironmentShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _stochasticLightShader = stochasticLightShader;
            Debug.Assert(_stochasticLightShader != null);

            _directionalAndEnvironmentShader = directionalAndEnvironmentShader;
            Debug.Assert(_directionalAndEnvironmentShader != null);
            Debug.Assert(_directionalAndEnvironmentShader.ThreadGroupSizeX == _stochasticLightShader.ThreadGroupSizeX, "Both kernels share one indirect dispatch buffer.");

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeRadiance");
            _directionalNormalizationKernel = _normalizationShader.FindKernel("NormalizeDirection");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer expandedDirectional,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            bool receiveShadows,
            float pushOff,
            uint risCandidateCount,
            LightSamplingMode lightSamplingMode,
            uint maxLightsInAnyCell,
            bool newChunkStarted)
        {
            bool doDirectional = expandedDirectional != null;
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            bool preExpose = false;
            float environmentIntensityMultiplier = 1.0f;
            Util.BindPathTracingInputs(cmd, _stochasticLightShader, risCandidateCount, preExpose, 0, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _stochasticLightShader, world);
            Util.BindPathTracingInputs(cmd, _directionalAndEnvironmentShader, risCandidateCount, preExpose, 0, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _directionalAndEnvironmentShader, world);

            var requiredSizeInBytesMain = _stochasticLightShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            var requiredSizeInBytesDirectionalAndEnvironment = _directionalAndEnvironmentShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            var requiredSizeInBytes = Math.Max(requiredSizeInBytesMain, requiredSizeInBytesDirectionalAndEnvironment);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            cmd.SetComputeMatrixParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ReceiveShadows, receiveShadows ? 1 : 0);
            cmd.SetComputeFloatParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.AccumulateDirectional, doDirectional ? 1 : 0);
            cmd.SetComputeBufferParam(_stochasticLightShader.Shader, _stochasticLightShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_stochasticLightShader.Shader, _stochasticLightShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_stochasticLightShader.Shader, _stochasticLightShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_stochasticLightShader.Shader, _stochasticLightShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            if (doDirectional)
                cmd.SetComputeBufferParam(_stochasticLightShader.Shader, _stochasticLightShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutputDirectional, expandedDirectional);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            cmd.SetComputeMatrixParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ReceiveShadows, receiveShadows ? 1 : 0);
            cmd.SetComputeFloatParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.AccumulateDirectional, doDirectional ? 1 : 0);
            cmd.SetComputeBufferParam(_directionalAndEnvironmentShader.Shader, _directionalAndEnvironmentShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_directionalAndEnvironmentShader.Shader, _directionalAndEnvironmentShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_directionalAndEnvironmentShader.Shader, _directionalAndEnvironmentShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_directionalAndEnvironmentShader.Shader, _directionalAndEnvironmentShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            if (doDirectional)
                cmd.SetComputeBufferParam(_directionalAndEnvironmentShader.Shader, _directionalAndEnvironmentShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutputDirectional, expandedDirectional);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _stochasticLightShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                // main pass
                cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);

                // run kernel at least once to ensure we write sample count in alpha channel
                uint loopCount = lightSamplingMode == LightSamplingMode.RoundRobin ? Math.Max(maxLightsInAnyCell, 1) : 1;
                for (int lightIndexInCell = 0; lightIndexInCell < loopCount; ++lightIndexInCell)
                {
                    cmd.SetComputeIntParam(_stochasticLightShader.Shader, LightmapIntegratorShaderIDs.LightIndexInCell, lightIndexInCell);
                    cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                    _stochasticLightShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                    cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                }

                // directional and environment pass
                cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_directionalAndEnvironmentShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);
                _directionalAndEnvironmentShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmapInOut)
        {
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmapInOut);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmapInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmapInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmapInOut.width, x), GraphicsHelpers.DivUp(lightmapInOut.height, y), 1);
        }

        public void NormalizeDirectional(CommandBuffer cmd, RenderTexture directionalInOut, RenderTexture sampleCountInW, RenderTexture normals)
        {
            Debug.Assert(directionalInOut.width == sampleCountInW.width && directionalInOut.height == sampleCountInW.height);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.DirectionalInOut, directionalInOut);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.InputSampleCountInW, sampleCountInW);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.Normals, normals);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, directionalInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, directionalInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_directionalNormalizationKernel, out uint x, out uint y, out uint _);
            cmd.DispatchCompute(_normalizationShader, _directionalNormalizationKernel, GraphicsHelpers.DivUp(directionalInOut.width, x), GraphicsHelpers.DivUp(directionalInOut.height, y), 1);
        }
    }

    internal class LightmapDirectBRDFIntegrator : System.IDisposable
    {
        private RayQueryKernel _accumulationShader;
        private ComputeShader _normalizationShader;
        private int _normalizationKernel;
        private SamplingResources _samplingResources;
        private RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public void SetupLightSamplingKeywords(CommandBuffer cmd, EmissiveSamplingMode emissiveSamplingMode)
        {
            Util.SetEmissiveSamplingKeyword(cmd, _accumulationShader, emissiveSamplingMode);
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeRadiance");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer expandedDirectional,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            bool receiveShadows,
            float pushOff,
            uint risCandidateCount,
            bool newChunkStarted)
        {
            bool doDirectional = expandedDirectional != null;
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            bool preExpose = false;
            float environmentIntensityMultiplier = 1.0f;
            Util.BindPathTracingInputs(cmd, _accumulationShader, risCandidateCount, preExpose, 0, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _accumulationShader, world);

            var requiredSizeInBytes = _accumulationShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            // inputs for main accumulation kernel
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ReceiveShadows, receiveShadows ? 1 : 0);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.AccumulateDirectional, doDirectional ? 1 : 0);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            if (doDirectional)
                cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutputDirectional, expandedDirectional);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);

                cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                _accumulationShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmapInOut)
        {
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmapInOut);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmapInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmapInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmapInOut.width, x), GraphicsHelpers.DivUp(lightmapInOut.height, y), 1);
        }
    }

    internal class LightmapIndirectIntegrator : System.IDisposable
    {
        private RayQueryKernel _accumulationShader;
        private ComputeShader _normalizationShader;
        private int _normalizationKernel;
        private int _directionalNormalizationKernel;
        private SamplingResources _samplingResources;
        private RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;
        private GraphicsBuffer _nextSampleIndexBuffer;

        const uint k_PathRegenerationThreadCount = 256 * 1024;
        static readonly uint[] k_ZeroSampleIndex = { 0 };

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
            _nextSampleIndexBuffer?.Dispose();
        }



        public void SetupLightSamplingKeywords(CommandBuffer cmd, LightSamplingMode lightSamplingMode, EmissiveSamplingMode emissiveSamplingMode)
        {
            Util.SetLightSamplingKeyword(cmd, _accumulationShader, lightSamplingMode);
            Util.SetEmissiveSamplingKeyword(cmd, _accumulationShader, emissiveSamplingMode);
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeRadiance");
            _directionalNormalizationKernel = _normalizationShader.FindKernel("NormalizeDirection");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatchClamped");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
            _nextSampleIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            uint bounceCount,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer expandedDirectional,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            float pushOff,
            uint risCandidateCount,
            bool newChunkStarted)
        {
            bool doDirectional = expandedDirectional != null;
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            bool preExpose = false;
            float environmentIntensityMultiplier = 1.0f;
            Util.BindPathTracingInputs(cmd, _accumulationShader, risCandidateCount, preExpose, (int)bounceCount, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _accumulationShader, world);
            Util.SetTransmissionKeyword(cmd, _accumulationShader, world.HasTransmissiveMaterials());

            var requiredSizeInBytes = _accumulationShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.AccumulateDirectional, doDirectional ? 1 : 0);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            if (doDirectional)
                cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutputDirectional, expandedDirectional);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.NextSampleIndex, _nextSampleIndexBuffer);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                uint maxThreadGroupCount = k_PathRegenerationThreadCount / _accumulationShader.ThreadGroupSizeX;
                ExpansionHelpers.PopulateAccumulationIndirectDispatchClamped(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, maxThreadGroupCount, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);
                cmd.SetBufferData(_nextSampleIndexBuffer, k_ZeroSampleIndex);
                cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                _accumulationShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmapInOut)
        {
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmapInOut);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmapInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmapInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmapInOut.width, x), GraphicsHelpers.DivUp(lightmapInOut.height, y), 1);
        }

        public void NormalizeDirectional(CommandBuffer cmd, RenderTexture directionalInOut, RenderTexture sampleCountInW, RenderTexture normals)
        {
            Debug.Assert(directionalInOut.width == sampleCountInW.width && directionalInOut.height == sampleCountInW.height);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.DirectionalInOut, directionalInOut);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.InputSampleCountInW, sampleCountInW);
            cmd.SetComputeTextureParam(_normalizationShader, _directionalNormalizationKernel, LightmapIntegratorShaderIDs.Normals, normals);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, directionalInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, directionalInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_directionalNormalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _directionalNormalizationKernel, GraphicsHelpers.DivUp(directionalInOut.width, x), GraphicsHelpers.DivUp(directionalInOut.height, y), 1);
        }
    }

    internal class LightmapAOIntegrator : System.IDisposable
    {
        private RayQueryKernel _accumulationShader;
        private ComputeShader _normalizationShader;
        private int _normalizationKernel;
        private SamplingResources _samplingResources;
        private RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeAO");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            float pushOff,
            float aoMaxDistance,
            bool newChunkStarted)
        {
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            uint lightEvaluationsPerBounce = 1;
            bool preExpose = false;
            float environmentIntensityMultipler = 1.0f;
            Util.BindPathTracingInputs(cmd, _accumulationShader, lightEvaluationsPerBounce, preExpose, 0, environmentIntensityMultipler, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _accumulationShader, world);

            var requiredSizeInBytes = _accumulationShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.AOMaxDistance, aoMaxDistance);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);
                cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                _accumulationShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmap)
        {
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmap);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmap.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmap.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmap.width, x), GraphicsHelpers.DivUp(lightmap.height, y), 1);
        }
    }

    internal class LightmapValidityIntegrator : System.IDisposable
    {
        RayQueryKernel _accumulationShader;
        ComputeShader _normalizationShader;
        int _normalizationKernel;
        SamplingResources _samplingResources;
        RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeValidity");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            float pushOff,
            bool newChunkStarted)
        {
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            uint lightEvaluationsPerBounce = 1;
            bool preExpose = false;
            float environmentIntensityMultiplier = 1.0f;
            Util.BindPathTracingInputs(cmd, _accumulationShader, lightEvaluationsPerBounce, preExpose, 0, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _accumulationShader, world);

            var requiredSizeInBytes = _accumulationShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);
                cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                _accumulationShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmapInOut)
        {
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmapInOut);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmapInOut.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmapInOut.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmapInOut.width, x), GraphicsHelpers.DivUp(lightmapInOut.height, y), 1);
        }
    }

    internal class LightmapShadowMaskIntegrator : System.IDisposable
    {
        RayQueryKernel _accumulationShader;
        ComputeShader _normalizationShader;
        int _normalizationKernel;
        SamplingResources _samplingResources;
        RTHandle _emptyTexture;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader normalizationShader, ComputeShader expansionHelpers, SamplingResources samplingResources, RTHandle emptyExposureTexture)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _normalizationShader = normalizationShader;
            Debug.Assert(_normalizationShader != null);
            _normalizationKernel = _normalizationShader.FindKernel("NormalizeShadowMask");

            _samplingResources = samplingResources;
            _emptyTexture = emptyExposureTexture;

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            uint sampleCountToTakePerTexel,
            uint currentSampleCountPerTexel,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            Vector2Int instanceTexelSize,
            uint2 chunkOffset,
            World world,
            GraphicsBuffer traceScratchBuffer,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer expandedOutput,
            GraphicsBuffer expandedSampleCountInW,
            GraphicsBuffer compactedTexelIndices,
            GraphicsBuffer compactedGbufferLength,
            bool receiveShadows,
            float pushOff,
            bool newChunkStarted)
        {
            int instanceWidth = instanceTexelSize.x;
            int instanceHeight = instanceTexelSize.y;
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(gBuffer.count == expandedOutput.count);
            Debug.Assert(sampleCountToTakePerTexel <= expandedSampleWidth);
            Debug.Assert(sampleCountToTakePerTexel > 0);

            // path tracing inputs
            bool preExpose = false;
            float environmentIntensityMultiplier = 1.0f;
            Util.BindPathTracingInputs(cmd, _accumulationShader, 1, preExpose, 0, environmentIntensityMultiplier, RenderedGameObjectsFilter.OnlyStatic, _samplingResources, _emptyTexture);
            Util.BindWorld(cmd, _accumulationShader, world);

            var requiredSizeInBytes = _accumulationShader.GetTraceScratchBufferRequiredSizeInBytes((uint)expandedOutput.count);
            if (requiredSizeInBytes > 0)
            {
                var actualScratchBufferSize = (ulong)(traceScratchBuffer.count * traceScratchBuffer.stride);
                Debug.Assert(traceScratchBuffer.stride == sizeof(uint));
                Debug.Assert(requiredSizeInBytes <= actualScratchBufferSize);
            }

            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ReceiveShadows, receiveShadows ? 1 : 0);
            cmd.SetComputeFloatParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.PushOff, pushOff);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceWidth, instanceWidth);

            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBuffer, compactedTexelIndices);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedOutput, expandedOutput);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.ExpandedSampleCountInW, expandedSampleCountInW);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetX, (int)chunkOffset.x);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ChunkOffsetY, (int)chunkOffset.y);

            if (newChunkStarted)
            {
                // Its time to repopulate the indirect dispatch buffers (as a new instance has started). Use the compacted size for this.
                ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            }

            // accumulate (expanded)
            {
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.SampleOffset, (int)currentSampleCountPerTexel);
                cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.MaxLocalSampleCount, (int)sampleCountToTakePerTexel);
                cmd.BeginSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
                _accumulationShader.DispatchIndirect(cmd, traceScratchBuffer, _accumulationDispatchBuffer);
                cmd.EndSample(LightmapIntegratorShaderIDs.k_AccumulationExpanded);
            }
        }

        public void Normalize(CommandBuffer cmd, RenderTexture lightmap, RenderTexture sampleCountInW)
        {
            Debug.Assert(lightmap.width == sampleCountInW.width && lightmap.height == sampleCountInW.height);
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.LightmapInOut, lightmap);
            cmd.SetComputeTextureParam(_normalizationShader, _normalizationKernel, LightmapIntegratorShaderIDs.InputSampleCountInW, sampleCountInW);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureWidth, lightmap.width);
            cmd.SetComputeIntParam(_normalizationShader, LightmapIntegratorShaderIDs.TextureHeight, lightmap.height);
            _normalizationShader.GetKernelThreadGroupSizes(_normalizationKernel, out uint x, out uint y, out _);
            cmd.DispatchCompute(_normalizationShader, _normalizationKernel, GraphicsHelpers.DivUp(lightmap.width, x), GraphicsHelpers.DivUp(lightmap.height, y), 1);
        }
    }

    internal class GBufferDebug : System.IDisposable
    {
        private RayQueryKernel _accumulationShader;
        private GraphicsBuffer _accumulationDispatchBuffer;
        private ComputeShader _expansionHelpers;
        private int _populateAccumulationDispatchKernel;

        public void Dispose()
        {
            _accumulationDispatchBuffer?.Dispose();
        }

        public GBufferDebug()
        {
        }

        public void SetTerrainKeyword(CommandBuffer cmd, bool hasTerrains)
        {
            Util.SetTerrainRayMarchingKeyword(cmd, _accumulationShader, hasTerrains);
        }

        public void Prepare(RayQueryKernel accumulationShader, ComputeShader expansionHelpers)
        {
            _accumulationShader = accumulationShader;
            Debug.Assert(_accumulationShader != null);

            _expansionHelpers = expansionHelpers;
            _populateAccumulationDispatchKernel = _expansionHelpers.FindKernel("PopulateAccumulationDispatch");
            _accumulationDispatchBuffer = RayTracingHelper.CreateDispatchIndirectBuffer();
        }

        public void Accumulate(
            CommandBuffer cmd,
            Matrix4x4 shaderLocalToWorld,
            Matrix4x4 shaderLocalToWorldNormals,
            int instanceGeometryIndex,
            int terrainIndex,
            World world,
            GraphicsBuffer gBuffer,
            uint expandedSampleWidth,
            GraphicsBuffer lightmapSamplesExpanded,
            GraphicsBuffer compactedGbufferLength)
        {
            Debug.Assert(math.ispow2(expandedSampleWidth));
            Debug.Assert(lightmapSamplesExpanded.count <= gBuffer.count);
            Debug.Assert(lightmapSamplesExpanded.count % expandedSampleWidth == 0);
            Util.BindWorld(cmd, _accumulationShader, world);

            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorld, shaderLocalToWorld);
            cmd.SetComputeMatrixParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ShaderLocalToWorldNormals, shaderLocalToWorldNormals);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.InstanceGeometryIndex, instanceGeometryIndex);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.TerrainIndex, terrainIndex);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.GBuffer, gBuffer);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.LightmapSamplesExpanded, lightmapSamplesExpanded);
            cmd.SetComputeIntParam(_accumulationShader.Shader, LightmapIntegratorShaderIDs.ExpandedTexelSampleWidth, (int)expandedSampleWidth);
            cmd.SetComputeBufferParam(_accumulationShader.Shader, _accumulationShader.KernelIndex, LightmapIntegratorShaderIDs.CompactedGBufferLength, compactedGbufferLength);

            // Its time to repopulate the indirect dispatch buffers. Use the compacted size for this.
            ExpansionHelpers.PopulateAccumulationIndirectDispatch(cmd, _expansionHelpers, _populateAccumulationDispatchKernel, _accumulationShader.ThreadGroupSizeX, expandedSampleWidth, compactedGbufferLength, _accumulationDispatchBuffer);
            cmd.BeginSample(LightmapIntegratorShaderIDs.k_GBufferDebug);
            _accumulationShader.DispatchIndirect(cmd, null, _accumulationDispatchBuffer);
            cmd.EndSample(LightmapIntegratorShaderIDs.k_GBufferDebug);
        }
    }
}
