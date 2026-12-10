
using System;
using Unity.Collections;

namespace UnityEngine.Rendering.Universal
{
    internal struct URPLightShadowCullingInfos
    {
        public NativeArray<ShadowSliceData> slices;
        public uint slicesValidMask;

        public readonly bool IsSliceValid(int i) => (slicesValidMask & (1 << i)) != 0;
    }

    internal static class ShadowCulling
    {
        static readonly ProfilingSampler computeShadowCasterCullingInfosMarker = new ProfilingSampler($"{nameof(UniversalRenderPipeline)}.{nameof(ComputeShadowCasterCullingInfos)}");

        public static NativeArray<URPLightShadowCullingInfos> CullShadowCasters(ref ScriptableRenderContext context,
            UniversalShadowData shadowData,
            ref AdditionalLightsShadowAtlasLayout shadowAtlasLayout,
            ref CullingResults cullResults)
        {
            ShadowCastersCullingInfos shadowCullingInfos;
            NativeArray<URPLightShadowCullingInfos> urpVisibleLightsShadowCullingInfos;
            ComputeShadowCasterCullingInfos(shadowData, ref shadowAtlasLayout, ref cullResults, out shadowCullingInfos, out urpVisibleLightsShadowCullingInfos);

            context.CullShadowCasters(cullResults, shadowCullingInfos);

            return urpVisibleLightsShadowCullingInfos;
        }

        static void ComputeShadowCasterCullingInfos(UniversalShadowData shadowData,
            ref AdditionalLightsShadowAtlasLayout shadowAtlasLayout,
            ref CullingResults cullingResults,
            out ShadowCastersCullingInfos shadowCullingInfos,
            out NativeArray<URPLightShadowCullingInfos> urpVisibleLightsShadowCullingInfos)
        {
            const int MaxShadowSplitCount = 6;
            using var profScope = new ProfilingScope(computeShadowCasterCullingInfosMarker);

            NativeArray<VisibleLight> visibleLights = cullingResults.visibleLights;
            NativeArray<ShadowSplitData> splitBuffer = new NativeArray<ShadowSplitData>(visibleLights.Length * MaxShadowSplitCount, Allocator.Temp);
            NativeArray<LightShadowCasterCullingInfo> perLightInfos = new NativeArray<LightShadowCasterCullingInfo>(visibleLights.Length, Allocator.Temp);
            urpVisibleLightsShadowCullingInfos = new NativeArray<URPLightShadowCullingInfos>(visibleLights.Length, Allocator.Temp);

            int totalSplitCount = 0;
            int splitBufferOffset = 0;
#if URP_SHADOW_CACHING
            AdditionalLightShadowMapCacheView cacheView = shadowData.additionalLightShadowMapCacheView;
#endif

            for (int lightIndex = 0; lightIndex < visibleLights.Length; ++lightIndex)
            {
                ref VisibleLight visibleLight = ref cullingResults.visibleLights.UnsafeElementAt(lightIndex);
                LightType lightType = visibleLight.lightType;

                NativeArray<ShadowSliceData> slices = default;
                uint slicesValidMask = 0;

                if (lightType == LightType.Directional)
                {
                    if (!shadowData.supportsMainLightShadows)
                        continue;

                    int splitCount = shadowData.mainLightShadowCascadesCount;
                    int renderTargetWidth = shadowData.mainLightRenderTargetWidth;
                    int renderTargetHeight = shadowData.mainLightRenderTargetHeight;
                    int shadowResolution = shadowData.mainLightShadowResolution;

                    slices = new NativeArray<ShadowSliceData>(splitCount, Allocator.Temp);
                    slicesValidMask = 0;
#if URP_SHADOW_CACHING
                    MainLightShadowMapCacheView mainCacheView = shadowData.mainLightShadowMapCacheView;
                    if (mainCacheView != null && (!mainCacheView.isActive || mainCacheView.visibleLightIndex != lightIndex))
                        mainCacheView = null;
                    int liveSplitCount = 0;
#endif

                    for (int i = 0; i < splitCount; ++i)
                    {
                        ShadowSliceData slice = default;
                        bool isValid = ShadowUtils.ExtractDirectionalLightMatrix(ref cullingResults, shadowData,
                            lightIndex, i, renderTargetWidth, renderTargetHeight, shadowResolution, visibleLight.light.shadowNearPlane,
                            out _, // Vector4 cascadeSplitDistance. This is basically just the culling sphere which is already present in ShadowSplitData
                            out slice);

                        if (isValid)
                            slicesValidMask |= 1u << i;

                        slices[i] = slice;
#if URP_SHADOW_CACHING
                        if (mainCacheView != null && mainCacheView.IsComposed(i) && !mainCacheView.drawsDynamicCastersLive)
                            continue;
                        splitBuffer[splitBufferOffset + liveSplitCount++] = slice.splitData;
#else
                        splitBuffer[splitBufferOffset + i] = slice.splitData;
#endif
                    }
#if URP_SHADOW_CACHING
                    if (mainCacheView != null)
                    {
                        mainCacheView.RecordCulledCascades(liveSplitCount);
                        urpVisibleLightsShadowCullingInfos[lightIndex] = new URPLightShadowCullingInfos { slices = slices, slicesValidMask = slicesValidMask };
                        perLightInfos[lightIndex] = new LightShadowCasterCullingInfo
                        {
                            splitRange = new RangeInt(splitBufferOffset, liveSplitCount),
                            projectionType = GetCullingProjectionType(lightType),
                        };
                        splitBufferOffset += liveSplitCount;
                        totalSplitCount += liveSplitCount;
                        continue;
                    }
#endif
                }
                else if (lightType == LightType.Point)
                {
                    if (!shadowData.supportsAdditionalLightShadows || !shadowAtlasLayout.HasSpaceForLight(lightIndex))
                        continue;
#if URP_SHADOW_CACHING
                    if (cacheView != null && cacheView.GetAction(lightIndex) == ShadowMapCacheSliceAction.Reuse && !cacheView.DrawsDynamicCastersLive(lightIndex))
                        continue;
#endif

                    int splitCount = ShadowUtils.GetPunctualLightShadowSlicesCount(lightType);
                    int sliceResolution = shadowAtlasLayout.GetSliceShadowResolutionRequest(lightIndex, 0).allocatedResolution;
#if URP_SHADOW_CACHING
                    if (cacheView != null)
                        sliceResolution = cacheView.GetPointLightSliceResolution(lightIndex, sliceResolution);
#endif
                    // Note: the same fovBias will also be used to compute ShadowUtils.GetShadowBias
                    float fovBias = ShadowUtils.GetPointLightShadowFrustumFovBias(visibleLight.light, sliceResolution, shadowData.bias[lightIndex].y, shadowData.normalBiasMode,
                        shadowData.supportsSoftShadows, shadowData.additionalLightsSoftShadowKernelRadiusPercent, UniversalRenderPipeline.asset);

                    slices = new NativeArray<ShadowSliceData>(splitCount, Allocator.Temp);
                    slicesValidMask = 0;

                    for (int i = 0; i < splitCount; ++i)
                    {
                        ShadowSliceData slice = default;
                        bool isValid = ShadowUtils.ExtractPointLightMatrix(ref cullingResults,
                            shadowData,
                            lightIndex,
                            (CubemapFace)i,
                            fovBias,
                            out slice.shadowTransform,
                            out slice.viewMatrix,
                            out slice.projectionMatrix,
                            out slice.splitData);

                        if (isValid)
                            slicesValidMask |= 1u << i;

                        slices[i] = slice;
                        splitBuffer[splitBufferOffset + i] = slice.splitData;
                    }
                }
                else if (lightType == LightType.Spot)
                {
                    if (!shadowData.supportsAdditionalLightShadows || !shadowAtlasLayout.HasSpaceForLight(lightIndex))
                        continue;
#if URP_SHADOW_CACHING
                    if (cacheView != null && cacheView.GetAction(lightIndex) == ShadowMapCacheSliceAction.Reuse && !cacheView.DrawsDynamicCastersLive(lightIndex))
                        continue;
#endif

                    int sliceResolution = shadowAtlasLayout.GetSliceShadowResolutionRequest(lightIndex, 0).allocatedResolution;
                    float softShadowKernelRadius = ShadowUtils.GetSoftShadowBiasKernelRadius(ref visibleLight, shadowData.supportsSoftShadows,
                        shadowData.additionalLightsSoftShadowKernelRadiusPercent, sliceResolution, UniversalRenderPipeline.asset);
                    float filterWideningTexels = ShadowUtils.GetSoftShadowKernelWideningTexels(ref visibleLight, shadowData.supportsSoftShadows, softShadowKernelRadius, UniversalRenderPipeline.asset);
                    float frustumScale = ShadowUtils.GetSpotLightShadowFrustumScale(sliceResolution, filterWideningTexels);

                    slices = new NativeArray<ShadowSliceData>(1, Allocator.Temp);
                    slicesValidMask = 0;

                    ShadowSliceData slice = default;
                    bool isValid = ShadowUtils.ExtractSpotLightMatrix(ref cullingResults,
                        shadowData,
                        lightIndex,
                        out slice.shadowTransform,
                        out slice.viewMatrix,
                        out slice.projectionMatrix,
                        out slice.splitData);

                    if (isValid && frustumScale < 1.0f)
                        ShadowUtils.ScaleSpotLightShadowFrustum(frustumScale, slice.viewMatrix, ref slice.projectionMatrix, out slice.shadowTransform, ref slice.splitData);

                    if (isValid)
                        slicesValidMask |= 1u << 0;

                    slices[0] = slice;
                    splitBuffer[splitBufferOffset + 0] = slice.splitData;
                }

                URPLightShadowCullingInfos infos = default;
                infos.slices = slices;
                infos.slicesValidMask = slicesValidMask;

                urpVisibleLightsShadowCullingInfos[lightIndex] = infos;
                perLightInfos[lightIndex] = new LightShadowCasterCullingInfo
                {
                    splitRange = new RangeInt(splitBufferOffset, slices.Length),
                    projectionType = GetCullingProjectionType(lightType),
                };
                splitBufferOffset += slices.Length;
                totalSplitCount += slices.Length;
#if URP_SHADOW_CACHING
                if (lightType != LightType.Directional)
                    cacheView?.RecordCulledSlices(slices.Length);
#endif
            }

            shadowCullingInfos = default;
            shadowCullingInfos.splitBuffer = splitBuffer.GetSubArray(0, totalSplitCount);
            shadowCullingInfos.perLightInfos = perLightInfos;
        }

        static BatchCullingProjectionType GetCullingProjectionType(LightType type)
        {
            switch (type)
            {
                case LightType.Point: return BatchCullingProjectionType.Perspective;
                case LightType.Spot: return BatchCullingProjectionType.Perspective;
                case LightType.Directional: return BatchCullingProjectionType.Orthographic;
            }

            return BatchCullingProjectionType.Unknown;
        }
    }
}
