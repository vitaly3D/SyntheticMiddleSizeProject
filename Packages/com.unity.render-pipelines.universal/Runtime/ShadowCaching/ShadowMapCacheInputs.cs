#if URP_SHADOW_CACHING
namespace UnityEngine.Rendering.Universal
{
    internal static class ShadowMapCacheInputs
    {
        internal static bool CastsRealtimeShadows(Light light)
        {
            if (light == null || !light.isActiveAndEnabled)
                return false;
            if (light.shadows == LightShadows.None || light.shadowStrength <= 0.0f)
                return false;
            LightBakingOutput bakingOutput = light.bakingOutput;
            return !(bakingOutput.isBaked && bakingOutput.lightmapBakeType == LightmapBakeType.Baked);
        }

        internal static ShadowMapCacheView BuildView(UniversalCameraData cameraData, bool atlasCompatible)
        {
            Camera camera = cameraData.camera;
            return new ShadowMapCacheView
            {
                viewId = camera != null ? camera.GetEntityId() : default,
                cameraType = cameraData.cameraType,
                rendersToTexture = cameraData.targetTexture != null && (cameraData.xr == null || !cameraData.xr.enabled),
                atlasCompatible = atlasCompatible,
                cullingMask = camera != null ? camera.cullingMask : ~0,
                usesLayerCullDistances = camera != null && ShadowMapCacheLayerCulling.UsesLayerCullDistances(camera),
            };
        }

        internal static Hash128 ComputeShadowSettingsHash(Light light, UniversalAdditionalLightData lightData, UniversalRenderPipelineAsset asset, bool supportsSoftShadows)
        {
            Vector4 bias = UniversalRenderPipeline.GetAdditionalLightShadowBias(light, lightData, asset);
            GraphicsSettings.TryGetRenderPipelineSettings<URPShadowBiasSettings>(out var shadowBiasSettings);

            var hash = new Hash128();
            hash.Append(ref bias);
            hash.Append((int)light.shadows);
            hash.Append(supportsSoftShadows ? 1 : 0);
            SoftShadowQuality softShadowQuality = ShadowUtils.ResolveSoftShadowQuality(lightData.softShadowQuality, asset);
            hash.Append((int)softShadowQuality);
            hash.Append(ShadowUtils.IsPCSSEnabled(light.type, softShadowQuality, asset) ? 1 : 0);
            if (light.type == LightType.Directional)
                hash.Append(asset.softShadowKernelRadiusPercent);
            else
                hash.Append(asset.additionalLightsSoftShadowKernelRadiusPercent);
            hash.Append((int)(uint)light.renderingLayerMask);
            hash.Append(light.cullingMask);
            hash.Append(asset.useRenderingLayers ? 1 : 0);
            hash.Append((int)ShadowUtils.GetConfiguredDepthBiasMode(shadowBiasSettings));
            hash.Append((int)ShadowUtils.GetConfiguredNormalBiasMode(shadowBiasSettings));
            LightBakingOutput bakingOutput = light.bakingOutput;
            hash.Append(bakingOutput.isBaked ? 1 : 0);
            hash.Append((int)bakingOutput.lightmapBakeType);
            hash.Append((int)bakingOutput.mixedLightingMode);
            hash.Append(bakingOutput.occlusionMaskChannel);
            hash.Append((int)light.lightShadowCasterMode);
            hash.Append((int)QualitySettings.shadowmaskMode);
            hash.Append(lightData.cacheDynamicShadows ? 1 : 0);
            hash.Append(light.useShadowMatrixOverride ? 1 : 0);
            if (light.useShadowMatrixOverride)
            {
                Matrix4x4 shadowMatrixOverride = light.shadowMatrixOverride;
                hash.Append(ref shadowMatrixOverride);
            }
            return hash;
        }

        internal static Hash128 ComputePipelineSettingsKey(UniversalRenderPipelineAsset asset)
        {
            var hash = new Hash128();
            if (asset == null)
                return hash;

            GraphicsSettings.TryGetRenderPipelineSettings<URPShadowBiasSettings>(out var shadowBiasSettings);
            hash.Append(asset.supportsAdditionalLightShadows ? 1 : 0);
            hash.Append(asset.shadowDepthBias);
            hash.Append(asset.shadowNormalBias);
            hash.Append(asset.additionalLightsShadowResolutionTierLow);
            hash.Append(asset.additionalLightsShadowResolutionTierMedium);
            hash.Append(asset.additionalLightsShadowResolutionTierHigh);
            hash.Append(asset.additionalLightsShadowmapResolution);
            hash.Append(asset.supportsSoftShadows ? 1 : 0);
            hash.Append((int)asset.softShadowQuality);
            hash.Append(asset.mainLightShadowsPCSS ? 1 : 0);
            hash.Append(asset.additionalLightShadowsPCSS ? 1 : 0);
            hash.Append(asset.softShadowKernelRadiusPercent);
            hash.Append(asset.additionalLightsSoftShadowKernelRadiusPercent);
            hash.Append(asset.useRenderingLayers ? 1 : 0);
            hash.Append((int)ShadowUtils.GetConfiguredDepthBiasMode(shadowBiasSettings));
            hash.Append((int)ShadowUtils.GetConfiguredNormalBiasMode(shadowBiasSettings));
            hash.Append((int)QualitySettings.shadowmaskMode);
            hash.Append(PlatformAutoDetect.maxSupportedShadowAtlasResolution);
            return hash;
        }
    }
}
#endif
