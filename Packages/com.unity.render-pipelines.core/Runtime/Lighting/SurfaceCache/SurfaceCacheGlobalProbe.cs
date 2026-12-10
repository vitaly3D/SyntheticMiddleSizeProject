using System;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering
{
    internal class SurfaceCacheGlobalProbe : IDisposable
    {
        private class UpdatePassData
        {
            internal SurfaceCacheGlobalProbe Probe;
            internal SurfaceCacheWorld World;
        }

        private static class ShaderIDs
        {
            public static readonly int _GlobalProbe = Shader.PropertyToID("_GlobalProbe");
            public static readonly int _EnvironmentCubemap = Shader.PropertyToID("_EnvironmentCubemap");
            public static readonly int SurfaceCacheGlobalProbeConstants = Shader.PropertyToID("SurfaceCacheGlobalProbeConstants");
        }

        private readonly ComputeShader _shader;
        private readonly int _kernel;
        private readonly uint _probeCount;
        private readonly GraphicsBuffer _buffer;
        private readonly ConstantBuffer<SurfaceCacheGlobalProbeConstants> _constants = new();
        private int? _lastEnvCubemapHash;
        private float _lastEnvIntensityMultiplier;

        public GraphicsBuffer Buffer => _buffer;

        public SurfaceCacheGlobalProbe(ComputeShader shader, uint angularResolution)
        {
            _shader = shader;
            _kernel = shader.FindKernel("Update");
            _probeCount = angularResolution * angularResolution;

            // When the probe is turned off we theoretically do not need this buffer. However, even
            // in these cases Unity requires us to bind _something_ so we keep it allocated always
            // for this reason.
            const uint floatsPerProbe = 12; // Must match the HLSL side SphericalHarmonics::RGBL1.
            _buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, (int)_probeCount, (int)floatsPerProbe * sizeof(float));
            _buffer.SetData(new float[_probeCount * floatsPerProbe]);
        }

        // Must be recorded after the world commit: the environment cubemap hash only advances when the commit executes.
        public void RecordUpdate(RenderGraph renderGraph, SurfaceCacheWorld world)
        {
            using (var builder = renderGraph.AddUnsafePass("Surface Cache Global Probe Update", out UpdatePassData passData))
            {
                passData.Probe = this;
                passData.World = world;

                builder.AllowGlobalStateModification(true); // Set to ensure ordering.
                builder.SetRenderFunc((UpdatePassData data, UnsafeGraphContext graphCtx) => data.Probe.UpdateIfEnvironmentChanged(data.World, graphCtx));
            }
        }

        void UpdateIfEnvironmentChanged(SurfaceCacheWorld world, UnsafeGraphContext graphCtx)
        {
            int envCubemapHash = world.GetEnvironmentCubemapHash();
            float envIntensityMultiplier = world.GetEnvironmentIntensityMultiplier();
            if (_lastEnvCubemapHash == envCubemapHash && _lastEnvIntensityMultiplier == envIntensityMultiplier)
                return;
            _lastEnvCubemapHash = envCubemapHash;
            _lastEnvIntensityMultiplier = envIntensityMultiplier;

            var cmd = CommandBufferHelpers.GetNativeCommandBuffer(graphCtx.cmd);
            cmd.SetComputeBufferParam(_shader, _kernel, ShaderIDs._GlobalProbe, _buffer);
            cmd.SetComputeTextureParam(_shader, _kernel, ShaderIDs._EnvironmentCubemap, world.GetEnvironmentCubemap());
            var constants = new SurfaceCacheGlobalProbeConstants { _EnvironmentIntensityMultiplier = envIntensityMultiplier };
            _constants.UpdateData(cmd, constants);
            _constants.Set(cmd, _shader, ShaderIDs.SurfaceCacheGlobalProbeConstants);
            cmd.DispatchCompute(_shader, _kernel, (int)_probeCount, 1, 1);
        }

        public void Dispose()
        {
            _buffer.Dispose();
            _constants.Release();
        }
    }
}
