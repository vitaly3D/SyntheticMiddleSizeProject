#if VOLUMETRIC_FOG

using UnityEngine.Rendering.RenderGraphModule;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    // Populates the per-frame VolumetricFogFrameData consumed by the other fog passes.
    internal class VolumetricFogGlobalsPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _FogColumnKnotParams = Shader.PropertyToID("_FogColumnKnotParams");
        }

        static readonly ProfilingSampler s_ProfilingSampler = new ProfilingSampler("Volumetric Fog Globals");

        class PassData
        {
            public bool volumetricFogKeyword;

            public Vector4 encodingParams;
            public Vector4 decodingParams;
            public Vector4 viewportSize;
            public Vector4 knotParams;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var fog = VolumeManager.instance.stack.GetComponent<FogVolumeComponent>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (fog != null && fog.volumetricFogEnabled.value)
            {
                // The volumetric fog's height band. Density falls off exponentially with height as
                // exp(-(h - baseHeight) / H), where H is the scale height. We want the density to
                // have dropped to 0.1% of its base value at the top of the layer, so
                // exp(-layerDepth / H) = 0.001, which gives H = layerDepth / ln(1000). 0.144765 = 1 / ln(1000).
                float volumetricLayerDepth = Mathf.Max(0.01f, fog.volumetricFogMaximumHeight.value - fog.volumetricFogBaseHeight.value);
                float volumetricH = volumetricLayerDepth * 0.144765f;
                // Pass both 1/H and H so the shader can evaluate the falloff and its integral
                // without recomputing the reciprocal per sample.
                Vector2 volumetricExponents = new Vector2(1.0f / volumetricH, volumetricH);

                Color volumetricFogAlbedo = fog.volumetricFogAlbedo.value;
                fogData.fogParamsValid = true;
                fogData.volumetricFogDensity = fog.volumetricFogDensity.value;
                fogData.volumetricFogAmbientMultiplier = fog.ambientMultiplier.value;
                fogData.globalScattering = new Vector4(volumetricFogAlbedo.r * fog.volumetricFogDensity.value, volumetricFogAlbedo.g * fog.volumetricFogDensity.value, volumetricFogAlbedo.b * fog.volumetricFogDensity.value, 0.0f);
                fogData.volumetricFogAlbedo = new Vector4(volumetricFogAlbedo.r, volumetricFogAlbedo.g, volumetricFogAlbedo.b, 0.0f);
                fogData.fogAnisotropy = fog.anisotropy.value;
                fogData.screenFraction = fog.screenResolutionPercentage.value * 0.01f;
                fogData.numKnots = fog.numKnots.value;
                fogData.numDensitySamples = fog.numDensitySamples.value;
                fogData.numMainShadowSamples = fog.numMainShadowSamples.value;
                fogData.numLocalShadowSamples = Mathf.ClosestPowerOfTwo(fog.numLocalShadowSamples.value);
                fogData.numLocalCookieSamples = Mathf.ClosestPowerOfTwo(fog.numLocalCookieSamples.value);
                fogData.lightFilter = fog.lightFilter.value;
                fogData.multipleScatteringIntensity = fog.multipleScatteringIntensity.value;
                fogData.volumetricFogEnabled = fog.volumetricFogEnabled.value;
                // Texture mode with no texture assigned falls back to height fog
                fogData.volumetricFogDensityMode = fog.volumetricFogDensityMode.value;
                if (fogData.volumetricFogDensityMode == VolumetricFogDensityMode.Texture && fog.volumetricFogDensityTexture.value == null)
                    fogData.volumetricFogDensityMode = VolumetricFogDensityMode.Height;
                fogData.volumetricFogBaseHeight = fog.volumetricFogBaseHeight.value;
                fogData.volumetricFogExponents = volumetricExponents;
                fogData.volumetricFogDensityTexture = fog.volumetricFogDensityTexture.value;
                fogData.volumetricFogDensityTextureTiling = fog.volumetricFogDensityTextureTiling.value;

                if (fogData.volumetricFogEnabled)
                {
                    var cameraData = frameData.Get<UniversalCameraData>();
                    Camera camera = cameraData.camera;

                    var fogVolumeManager = ((UniversalRenderer)cameraData.renderer).fogVolumeManager;

                    // Constant density fog is opaque past 0.1% transmittance, so the fog volume can end there,
                    // unless a non-additive Fog Volume can lower the density along the ray
                    float farDepth = camera.farClipPlane;
                    if (fogData.volumetricFogDensityMode == VolumetricFogDensityMode.Constant && fogData.volumetricFogDensity > 0.0f &&
                        !fogVolumeManager.HasNonAdditiveFogVolume())
                    {
                        const float k_RangeTransmittance = 0.001f;
                        float saturationDepth = -Mathf.Log(k_RangeTransmittance) / fogData.volumetricFogDensity;
                        farDepth = Mathf.Clamp(saturationDepth, camera.nearClipPlane + 1.0f, farDepth);
                    }

                    fogData.fogColumnParams = new FogColumnParams(cameraData, fogData.screenFraction, fogData.numKnots, fogData.numDensitySamples, farDepth);

                    fogVolumeManager.ScheduleCulling(cameraData, fogData.fogColumnParams);
                }
            }
            else
            {
                fogData.fogParamsValid = false;
            }

            using (var builder = renderGraph.AddUnsafePass<PassData>(s_ProfilingSampler.name, out var passData, s_ProfilingSampler))
            {
                passData.volumetricFogKeyword = fogData.fogParamsValid && fogData.volumetricFogEnabled;

                if (passData.volumetricFogKeyword)
                {
                    passData.encodingParams = fogData.fogColumnParams.encodingParams;
                    passData.decodingParams = fogData.fogColumnParams.decodingParams;
                    passData.viewportSize = fogData.fogColumnParams.viewportSize;
                    passData.knotParams = new Vector4(fogData.fogColumnParams.numKnots, 0.0f, 0.0f, 0.0f);
                }

                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext rgContext) =>
                {
                    var cmd = rgContext.cmd;
                    cmd.SetKeyword(ShaderGlobalKeywords.FogVolumetric, data.volumetricFogKeyword);

                    if (data.volumetricFogKeyword)
                    {
                        cmd.SetGlobalVector(SharedIDs._DepthEncodingParams, data.encodingParams);
                        cmd.SetGlobalVector(SharedIDs._DepthDecodingParams, data.decodingParams);
                        cmd.SetGlobalVector(SharedIDs._FogColumnGridSize, data.viewportSize);
                        cmd.SetGlobalVector(ShaderIDs._FogColumnKnotParams, data.knotParams);
                    }
                });
            }
        }
    }
}

#endif
