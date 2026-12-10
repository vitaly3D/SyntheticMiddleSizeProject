#if VOLUMETRIC_FOG

using System;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    // Lays out and fetches each fog column's local light shadow and cookie taps, which the volumetric lighting pass
    // averages over its steps. See LocalLightTaps.compute.
    internal class LocalLightTapsPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _LocalTapsRW = Shader.PropertyToID("_LocalTapsRW");
            public static readonly int _LocalShadowTapStride = Shader.PropertyToID("_LocalShadowTapStride");
            public static readonly int _LocalCookieTapStride = Shader.PropertyToID("_LocalCookieTapStride");
            public static readonly int _AdditionalShadowMoments = Shader.PropertyToID("_AdditionalShadowMoments");
            public static readonly int _LocalShadowSliceRects = Shader.PropertyToID("_LocalShadowSliceRects");
            public static readonly int _LocalShadowMomentsParams = Shader.PropertyToID("_LocalShadowMomentsParams");
            public static readonly int _AdditionalLightsCookieAtlasTexture = Shader.PropertyToID("_AdditionalLightsCookieAtlasTexture");
            public static readonly int _AdditionalLightsCookieAtlasTextureFormat = Shader.PropertyToID("_AdditionalLightsCookieAtlasTextureFormat");
            public static readonly int LightCookies = Shader.PropertyToID("LightCookies");
        }

        // Must match LOCAL_TAP_MAX_LIGHTS, LOCAL_TAP_MAX_TAPS and GROUP_SIZE in VolumetricLightingCommon.hlsl
        const int k_MaxTappedLights = 8;
        const int k_MaxTaps = 63;
        const int k_GroupSize = 8;
        const float k_LightCookieFormatNone = -1f;

        ComputeShader m_Shader;
        int m_Kernel;
        LocalKeyword m_DisableTexture2DXArrayKeyword;
        LocalKeyword m_SupportLocalLightsKeyword;
        LocalKeyword m_SupportLocalLightsShadowsKeyword;
        GraphicsBuffer m_ZeroLightCookiesCB;

        class LocalLightTapsPassData
        {
            public ComputeShader cs;
            public int kernel;
            public LocalKeyword disableTexture2DXArrayKeyword;
            public LocalKeyword supportLocalLightsKeyword;
            public LocalKeyword supportLocalLightsShadowsKeyword;
            public bool depthIsArray;

            // The Forward+ cluster and URP's AdditionalLights constant buffer
            public ForwardLights forwardLights;
            public GraphicsBuffer additionalLightsCB;
            public int additionalLightsCBSizeBytes;
            public GraphicsBuffer tileMasksBuffer;
            public Vector4 fpParams0, fpParams1, fpParams2;
            public BufferHandle sliceZBins;
            public Vector4 cameraPositionWS;

            // The strides are the taps per shadow or cookie sample, 0 when not sampled
            public int numLocalTaps;
            public int localTapMaxLights;
            public int localTapMaxTaps;
            public int localShadowTapStride;
            public int localCookieTapStride;

            // The additional lights' moment shadows (valid when sampleLocalShadows)
            public UniversalShadowData shadowData;
            public bool sampleLocalShadows;
            public TextureHandle additionalShadowMoments;
            public Vector4[] localShadowSliceRects;
            public Vector4 localShadowMomentsParams;

            public LightCookieManager cookieManager;
            public TextureHandle additionalCookieAtlas;
            public float additionalCookieFormat;
            public GraphicsBuffer zeroLightCookiesCB;

            public TextureHandle maxZMaskTexture;
            public BufferHandle localTaps;
            public Matrix4x4 coordToViewDirWS;
            public Vector4 decodingParams;
            public Vector4 fogColumnViewportSize;
            public int numKnots;
            public float cameraNearPlane;
            public float fogAnisotropy;
            public int dispatchX, dispatchY;
        }

        public LocalLightTapsPass(GraphicsBuffer zeroLightCookiesCB)
        {
            m_ZeroLightCookiesCB = zeroLightCookiesCB;

            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);

            m_Shader = resources.localLightTapsCS;
            if (m_Shader == null)
                return;

            m_Kernel = m_Shader.FindKernel("LocalLightTaps");
            m_DisableTexture2DXArrayKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.DisableTexture2DXArray);
            m_SupportLocalLightsKeyword = new LocalKeyword(m_Shader, "SUPPORT_LOCAL_LIGHTS");
            m_SupportLocalLightsShadowsKeyword = new LocalKeyword(m_Shader, "SUPPORT_LOCAL_LIGHTS_SHADOWS");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (!fogData.applyLocalLights || !fogData.fogColumnDensity.IsValid() || !fogData.maxZMaskTexture.IsValid())
                return;

            var forwardLights = ((UniversalRenderer)cameraData.renderer).forwardLights;
            var cookieManager = forwardLights.lightCookieManager;
            bool sampleShadows = fogData.numLocalShadowSamples > 0 && fogData.additionalShadowMoments.IsValid();
            if (!sampleShadows && !(fogData.numLocalCookieSamples > 0 && cookieManager != null))
                return;

            // Bound the lights a column can tap by the visible punctual lights the kernel would tap: those with a shadow or a cookie
            int localTapMaxLights = 0;
            {
                var lightData = frameData.Get<UniversalLightData>();
                var visibleLights = lightData.visibleLights;
                for (int i = 0; i < visibleLights.Length && localTapMaxLights < k_MaxTappedLights; ++i)
                {
                    var visibleLight = visibleLights[i];
                    if (i == lightData.mainLightIndex || (visibleLight.lightType != LightType.Point && visibleLight.lightType != LightType.Spot))
                        continue;
                    Light light = visibleLight.light;
                    if (light == null || light.cookie != null || (sampleShadows && light.shadows != LightShadows.None))
                        ++localTapMaxLights;
                }
            }
            if (localTapMaxLights == 0)
                return;

            ref readonly var fogColumnParams = ref fogData.fogColumnParams;

            using (var builder = renderGraph.AddComputePass<LocalLightTapsPassData>("Volumetric Fog Local Light Taps", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.disableTexture2DXArrayKeyword = m_DisableTexture2DXArrayKeyword;
                passData.supportLocalLightsKeyword = m_SupportLocalLightsKeyword;
                passData.supportLocalLightsShadowsKeyword = m_SupportLocalLightsShadowsKeyword;
                passData.depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;

                passData.forwardLights = forwardLights;
                passData.additionalLightsCB = forwardLights.additionalLightsConstantBuffer;
                passData.additionalLightsCBSizeBytes = forwardLights.additionalLightsConstantBufferSizeBytes;
                passData.tileMasksBuffer = forwardLights.tileMasksBuffer;
                passData.fpParams0 = fogData.fpParams0;
                passData.fpParams1 = fogData.fpParams1;
                passData.fpParams2 = fogData.fpParams2;
                passData.sliceZBins = fogData.sliceZBins;
                builder.UseBuffer(passData.sliceZBins, AccessFlags.Read);
                passData.cameraPositionWS = cameraData.camera.transform.position;

                // The taps are laid out at the finer of the two sample counts, and the coarser one is sampled every stride taps
                {
                    int shadowSamples = sampleShadows ? fogData.numLocalShadowSamples : 0;
                    int cookieSamples = fogData.numLocalCookieSamples;
                    passData.numLocalTaps = Math.Max(shadowSamples, cookieSamples);
                    passData.localShadowTapStride = shadowSamples > 0 ? passData.numLocalTaps / shadowSamples : 0;
                    passData.localCookieTapStride = cookieSamples > 0 ? passData.numLocalTaps / cookieSamples : 0;
                }

                // A light covers at most one tap per sample before coarsening, and one tap after full coarsening
                passData.localTapMaxLights = localTapMaxLights;
                passData.localTapMaxTaps = Math.Min(k_MaxTaps, localTapMaxLights * passData.numLocalTaps);

                passData.shadowData = frameData.Get<UniversalShadowData>();
                passData.sampleLocalShadows = sampleShadows;
                passData.additionalShadowMoments = fogData.additionalShadowMoments;
                passData.localShadowSliceRects = fogData.additionalShadowMomentsSliceRects;
                passData.localShadowMomentsParams = fogData.additionalShadowMomentsParams;
                if (sampleShadows)
                    builder.UseTexture(passData.additionalShadowMoments, AccessFlags.Read);

                passData.cookieManager = cookieManager;
                {
                    var cookieAtlas = cookieManager?.AdditionalLightsCookieAtlasTexture;
                    passData.additionalCookieAtlas = cookieAtlas != null ? renderGraph.ImportTexture(cookieAtlas) : renderGraph.defaultResources.whiteTexture;
                    passData.additionalCookieFormat = cookieManager?.additionalLightsCookieAtlasFormat ?? k_LightCookieFormatNone;
                    builder.UseTexture(passData.additionalCookieAtlas, AccessFlags.Read);
                }
                passData.zeroLightCookiesCB = m_ZeroLightCookiesCB;

                passData.maxZMaskTexture = fogData.maxZMaskTexture;
                builder.UseTexture(passData.maxZMaskTexture, AccessFlags.Read);

                passData.coordToViewDirWS = fogColumnParams.coordToViewDirWS;
                passData.decodingParams = fogColumnParams.decodingParams;
                passData.fogColumnViewportSize = fogColumnParams.viewportSize;
                passData.numKnots = fogColumnParams.numKnots;
                passData.cameraNearPlane = cameraData.camera.nearClipPlane;
                passData.fogAnisotropy = fogData.fogAnisotropy;

                // The kernel stores a thread group's columns together, so the buffer covers whole groups
                passData.dispatchX = CoreUtils.DivRoundUp(fogColumnParams.numColumnsX, k_GroupSize);
                passData.dispatchY = CoreUtils.DivRoundUp(fogColumnParams.numColumnsY, k_GroupSize);
                int wordsPerColumn = 1 + 2 * passData.localTapMaxLights + passData.localTapMaxTaps;
                passData.localTaps = renderGraph.CreateBuffer(new BufferDesc(
                    passData.dispatchX * passData.dispatchY * wordsPerColumn * k_GroupSize * k_GroupSize, sizeof(uint)) { name = "Volumetric Fog Local Light Taps" });
                builder.UseBuffer(passData.localTaps, AccessFlags.Write);

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (LocalLightTapsPassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    // The shadow caster pass decides the keyword when it executes
                    bool sampleLocalShadows = data.sampleLocalShadows && data.shadowData.isKeywordAdditionalLightShadowsEnabled;
                    cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !data.depthIsArray);
                    cmd.SetKeyword(cs, data.supportLocalLightsKeyword, !sampleLocalShadows);
                    cmd.SetKeyword(cs, data.supportLocalLightsShadowsKeyword, sampleLocalShadows);

                    // ForwardLights' setup pass fills the per-light volumetric params when it executes, ahead of this pass
                    cmd.SetComputeVectorArrayParam(cs, SharedIDs._LocalLightParams, data.forwardLights.additionalLightsVolumetricParams);
                    cmd.SetComputeConstantBufferParam(cs, SharedIDs.AdditionalLights, data.additionalLightsCB, 0, data.additionalLightsCBSizeBytes);
                    if (RenderingUtils.useStructuredBuffer)
                        cmd.SetComputeBufferParam(cs, kernel, SharedIDs.urp_Tiles, data.tileMasksBuffer);
                    else
                        cmd.SetComputeConstantBufferParam(cs, SharedIDs.urp_TileBuffer, data.tileMasksBuffer, 0, UniversalRenderPipeline.maxTileWords * 4);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams0, data.fpParams0);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams1, data.fpParams1);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FPParams2, data.fpParams2);
                    cmd.SetComputeBufferParam(cs, kernel, SharedIDs._SliceZBins, data.sliceZBins);

                    cmd.SetComputeIntParam(cs, SharedIDs._NumLocalTaps, data.numLocalTaps);
                    cmd.SetComputeIntParam(cs, SharedIDs._LocalTapMaxLights, data.localTapMaxLights);
                    cmd.SetComputeIntParam(cs, SharedIDs._LocalTapMaxTaps, data.localTapMaxTaps);
                    cmd.SetComputeIntParam(cs, ShaderIDs._LocalShadowTapStride, data.localShadowTapStride);
                    cmd.SetComputeIntParam(cs, ShaderIDs._LocalCookieTapStride, data.localCookieTapStride);
                    if (sampleLocalShadows)
                    {
                        cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._AdditionalShadowMoments, data.additionalShadowMoments);
                        cmd.SetComputeVectorArrayParam(cs, ShaderIDs._LocalShadowSliceRects, data.localShadowSliceRects);
                        cmd.SetComputeVectorParam(cs, ShaderIDs._LocalShadowMomentsParams, data.localShadowMomentsParams);
                    }

                    var cookieManager = data.cookieManager;
                    bool sampleCookies = data.localCookieTapStride > 0 && cookieManager != null && cookieManager.IsKeywordLightCookieEnabled;
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._AdditionalLightsCookieAtlasTexture, data.additionalCookieAtlas);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._AdditionalLightsCookieAtlasTextureFormat, sampleCookies ? data.additionalCookieFormat : k_LightCookieFormatNone);
                    if (sampleCookies && cookieManager.AdditionalLightsCookieConstantBuffer != null)
                        cmd.SetComputeConstantBufferParam(cs, ShaderIDs.LightCookies, cookieManager.AdditionalLightsCookieConstantBuffer, 0, cookieManager.AdditionalLightsCookieConstantBufferSizeBytes);
                    else
                        cmd.SetComputeConstantBufferParam(cs, ShaderIDs.LightCookies, data.zeroLightCookiesCB, 0, data.zeroLightCookiesCB.count * 16);

                    cmd.SetComputeMatrixParam(cs, SharedIDs._FogColumnCoordToViewDirWS, data.coordToViewDirWS);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogColumnGridSize, data.fogColumnViewportSize);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);
                    cmd.SetComputeFloatParam(cs, SharedIDs._CameraNearPlane, data.cameraNearPlane);
                    cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);
                    cmd.SetComputeFloatParam(cs, SharedIDs._Anisotropy, data.fogAnisotropy);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._MaxZMaskTexture, data.maxZMaskTexture);
                    cmd.SetComputeBufferParam(cs, kernel, ShaderIDs._LocalTapsRW, data.localTaps);

                    cmd.DispatchCompute(cs, kernel, data.dispatchX, data.dispatchY, 1);
                });

                fogData.localTaps = passData.localTaps;
                fogData.numLocalTaps = passData.numLocalTaps;
                fogData.localTapMaxLights = passData.localTapMaxLights;
                fogData.localTapMaxTaps = passData.localTapMaxTaps;
                fogData.sampleLocalShadows = sampleShadows;
            }
        }
    }
}

#endif
