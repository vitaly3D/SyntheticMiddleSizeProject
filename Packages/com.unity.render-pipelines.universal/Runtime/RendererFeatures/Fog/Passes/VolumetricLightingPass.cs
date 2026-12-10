#if VOLUMETRIC_FOG

using System;
using Unity.Collections;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    internal class VolumetricLightingPass : ScriptableRenderPass, IDisposable
    {
        static class ShaderIDs
        {
            public static readonly int _PhaseIntegrals = Shader.PropertyToID("_PhaseIntegrals");
            public static readonly int _MainLightColorVolumetric = Shader.PropertyToID("_MainLightColorVolumetric");
            public static readonly int _MainLightDirection = Shader.PropertyToID("_MainLightDirection");
            public static readonly int _MainShadowMultiplier = Shader.PropertyToID("_MainShadowMultiplier");
            public static readonly int _MainShadowMoments = Shader.PropertyToID("_MainShadowMoments");
            public static readonly int _MomentsAtlasToSlice = Shader.PropertyToID("_MomentsAtlasToSlice");
            public static readonly int _NumCascades = Shader.PropertyToID("_NumCascades");
            public static readonly int _ShadowTapParams = Shader.PropertyToID("_ShadowTapParams");
            public static readonly int _LocalTaps = Shader.PropertyToID("_LocalTaps");
            public static readonly int _PhaseAmbientSH = Shader.PropertyToID("_PhaseAmbientSH");
            public static readonly int _FogAlbedo = Shader.PropertyToID("_FogAlbedo");
        }

        // Must match PHASE_INTEGRAL_TABLE_SIZE in VolumetricLighting.compute.
        const int kPhaseIntegralTableSize = 256;
        const int kPhaseIntegralSubsteps = 16;

        ComputeShader m_Shader;
        int m_Kernel;
        LocalKeyword m_DisableTexture2DXArrayKeyword;
        LocalKeyword m_SupportLocalLightsKeyword;
        LocalKeyword m_SupportLocalLightsShadowsKeyword;
        LocalKeyword m_LightFalloffQuadraticKeyword;
        RTHandle m_BlackTextureArrayRTHandle;
        Texture2DArray m_BlackTextureArray;
        GraphicsBuffer m_EmptyLocalTaps;

        readonly Vector4[] m_PhaseIntegralTable = new Vector4[kPhaseIntegralTableSize / 2];
        float m_PhaseIntegralTableAnisotropy = float.NaN;

        class VolumetricLightingPassData
        {
            // Shader
            public ComputeShader cs;
            public int kernel;

            // Keywords
            public LocalKeyword disableTexture2DXArrayKeyword;
            public LocalKeyword supportLocalLightsKeyword;
            public LocalKeyword supportLocalLightsShadowsKeyword;
            public LocalKeyword lightFalloffQuadraticKeyword;
            public bool depthIsArray;

            // Textures
            public TextureHandle maxZMaskTexture;
            public TextureHandle fogColumnDensity;
            public bool fogColumnDensityVoxelized;
            public bool globalFogVoxelized;
            public TextureHandle volumetricFogDensityTexture;
            public TextureHandle fogColumns;

            // Main light moment shadows (valid when mainShadowMomentsNumCascades > 0)
            public TextureHandle mainShadowMoments;
            public Vector4[] mainShadowMomentsAtlasToSlice;
            public int mainShadowMomentsNumCascades;
            public Vector4 mainLightShadowTapParams;

            // The local light shadow and cookie taps per column, from LocalLightTapsPass (valid when numLocalTaps > 0)
            public BufferHandle localTaps;
            public int numLocalTaps;
            public int localTapMaxLights;
            public int localTapMaxTaps;
            public GraphicsBuffer emptyLocalTaps;

            // Camera
            public Vector4 cameraPositionWS;
            public float cameraNearPlane;
            public Matrix4x4 coordToViewDirWS;

            // Fog column geometry
            public int numColumnsX, numColumnsY;
            public int numKnots;
            public int numDensitySamples;
            public Vector4 fogColumnViewportSize;
            public Vector4 decodingParams;
            public Vector4 encodingParams;

            // Fog
            public float fogAnisotropy;
            public Vector4[] phaseIntegralTable;
            public Vector4 volumetricFogAlbedo;
            public float volumetricFogDensity;
            public float volumetricFogAmbientMultiplier;
            public VolumetricFogDensityMode densityMode;
            public float baseHeight;
            public Vector2 exponents;
            public readonly Vector4[] phaseAmbientSH = new Vector4[7];

            // Lights
            public NativeArray<VisibleLight> visibleLights;
            public int mainLightIndex;
            public ForwardLights forwardLights;

            public bool applyLocalLights;
            public bool useQuadraticFalloff;
            public UniversalShadowData shadowData;
            public bool sampleLocalShadows;
            public GraphicsBuffer additionalLightsCB;
            public int additionalLightsCBSizeBytes;
            public GraphicsBuffer tileMasksBuffer;
            public BufferHandle sliceZBins;
        }

        public VolumetricLightingPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);

            m_Shader = resources.volumetricLightingCS;
            if (m_Shader == null)
                return;

            m_Kernel = m_Shader.FindKernel("VolumetricLighting");
            m_DisableTexture2DXArrayKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.DisableTexture2DXArray);
            m_SupportLocalLightsKeyword = new LocalKeyword(m_Shader, "SUPPORT_LOCAL_LIGHTS");
            m_SupportLocalLightsShadowsKeyword = new LocalKeyword(m_Shader, "SUPPORT_LOCAL_LIGHTS_SHADOWS");
            m_LightFalloffQuadraticKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.LightFalloffQuadratic);
            m_EmptyLocalTaps = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        }

        public void Dispose()
        {
            m_BlackTextureArrayRTHandle?.Release();
            m_BlackTextureArrayRTHandle = null;
            CoreUtils.Destroy(m_BlackTextureArray);
            m_BlackTextureArray = null;
            m_EmptyLocalTaps?.Dispose();
            m_EmptyLocalTaps = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogColumnDensity.IsValid())
                return;

            var maxZMaskTexture = fogData.maxZMaskTexture;
            if (!maxZMaskTexture.IsValid())
                return;

            ref readonly var fogColumnParams = ref fogData.fogColumnParams;

            Camera camera = cameraData.camera;
            bool depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;

            using (var builder = renderGraph.AddComputePass<VolumetricLightingPassData>("Volumetric Lighting", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;

                passData.disableTexture2DXArrayKeyword = m_DisableTexture2DXArrayKeyword;
                passData.supportLocalLightsKeyword = m_SupportLocalLightsKeyword;
                passData.supportLocalLightsShadowsKeyword = m_SupportLocalLightsShadowsKeyword;
                passData.lightFalloffQuadraticKeyword = m_LightFalloffQuadraticKeyword;
                passData.depthIsArray = depthIsArray;

                // Main light shadow taps
                {
                    Vector4 decoding = fogColumnParams.decodingParams;
                    float nearDepth = decoding.z + decoding.x;
                    float tapsEnd = Mathf.Clamp(cameraData.maxShadowDistance, nearDepth + 1e-3f, fogColumnParams.farDepth);
                    float tapScale = Mathf.Log((tapsEnd - nearDepth) / decoding.x + 1.0f, 2) / Mathf.Max(1, fogData.numMainShadowSamples);
                    passData.mainLightShadowTapParams = new Vector4(tapScale, 1.0f / tapScale, Mathf.Pow(2.0f, tapScale), tapsEnd);
                }

                passData.numColumnsX = fogColumnParams.numColumnsX;
                passData.numColumnsY = fogColumnParams.numColumnsY;
                passData.numKnots = fogColumnParams.numKnots;
                passData.numDensitySamples = fogColumnParams.numDensitySamples;
                passData.coordToViewDirWS = fogColumnParams.coordToViewDirWS;
                passData.decodingParams = fogColumnParams.decodingParams;
                passData.encodingParams = fogColumnParams.encodingParams;
                passData.fogColumnViewportSize = fogColumnParams.viewportSize;

                passData.visibleLights = lightData.visibleLights;
                passData.mainLightIndex = lightData.mainLightIndex;

                var forwardLights = ((UniversalRenderer)cameraData.renderer).forwardLights;
                passData.forwardLights = forwardLights;

                passData.applyLocalLights = fogData.applyLocalLights;
                passData.useQuadraticFalloff = fogData.applyLocalLights && UniversalRenderPipeline.IsQuadraticFalloffEnabled();
                passData.shadowData = frameData.Get<UniversalShadowData>();
                passData.sampleLocalShadows = fogData.sampleLocalShadows;
                passData.additionalLightsCB = forwardLights.additionalLightsConstantBuffer;
                passData.additionalLightsCBSizeBytes = forwardLights.additionalLightsConstantBufferSizeBytes;
                passData.tileMasksBuffer = forwardLights.tileMasksBuffer;
                passData.sliceZBins = fogData.sliceZBins;
                if (passData.sliceZBins.IsValid())
                    builder.UseBuffer(passData.sliceZBins, AccessFlags.Read);

                passData.localTaps = fogData.localTaps;
                passData.numLocalTaps = fogData.numLocalTaps;
                passData.localTapMaxLights = fogData.localTapMaxLights;
                passData.localTapMaxTaps = fogData.localTapMaxTaps;
                if (passData.localTaps.IsValid())
                    builder.UseBuffer(passData.localTaps, AccessFlags.Read);
                passData.emptyLocalTaps = m_EmptyLocalTaps;

                passData.fogAnisotropy = fogData.fogAnisotropy;
                passData.volumetricFogAlbedo = fogData.volumetricFogAlbedo;
                passData.volumetricFogDensity = fogData.volumetricFogDensity;
                passData.volumetricFogAmbientMultiplier = fogData.volumetricFogAmbientMultiplier;
                passData.densityMode = fogData.volumetricFogDensityMode;
                passData.baseHeight = fogData.volumetricFogBaseHeight;
                passData.exponents = fogData.volumetricFogExponents;

                // Integral look-up table of the Cornette-Shanks phase function
                {
                    float g = fogData.fogAnisotropy;
                    if (g != m_PhaseIntegralTableAnisotropy)
                    {
                        m_PhaseIntegralTableAnisotropy = g;
                        double phaseConstant = 3.0 / (8.0 * Math.PI) * (1.0 - g * g) / (2.0 + g * g);
                        double entrySpacing = Math.PI / (kPhaseIntegralTableSize - 1);
                        double substep = entrySpacing / kPhaseIntegralSubsteps;
                        double phaseIntegral = 0.0;
                        for (int i = 0; i < kPhaseIntegralTableSize - 1; ++i)
                        {
                            // Simpson's rule between entries i and i + 1
                            double phaseSum = 0.0;
                            for (int j = 0; j <= kPhaseIntegralSubsteps; ++j)
                            {
                                double theta = -0.5 * Math.PI + i * entrySpacing + j * substep;
                                double cosScattering = -Math.Sin(theta);
                                double phase = phaseConstant * (1.0 + cosScattering * cosScattering)
                                    / Math.Pow(Math.Max(1.0 + g * g - 2.0 * g * cosScattering, 1e-12), 1.5);
                                double weight = (j == 0 || j == kPhaseIntegralSubsteps) ? 1.0 : (j % 2 == 1 ? 4.0 : 2.0);
                                phaseSum += weight * phase;
                            }

                            // Two segments per vector, each as the integral at its start and its increase to its end
                            double segmentIntegral = phaseSum * substep / 3.0;
                            m_PhaseIntegralTable[i / 2][2 * (i % 2)] = (float)phaseIntegral;
                            m_PhaseIntegralTable[i / 2][2 * (i % 2) + 1] = (float)segmentIntegral;
                            phaseIntegral += segmentIntegral;
                        }
                    }
                    passData.phaseIntegralTable = m_PhaseIntegralTable;
                }

                // Convolve the sky ambient probe with the Cornette-Shanks phase
                {
                    var sh = RenderSettings.ambientProbe;

                    // Undo the cosine rescaling
                    // -------------------------
                    // RenderSettings.ambientProbe  stores each coefficient pre-multiplied by
                    // SphericalHarmonicsL2::kNormalizationConstants, which fold the SH basis
                    // constants and the clamped-cosine (irradiance) kernel into the coefficients.
                    // Undo this before convolving with the phase function.
                    float fC0 = 0.2820947918f, fC1 = 0.3257350079f;
                    float fC2 = 0.2731371076f, fC3 = 0.0788478913f, fC4 = 0.1365685538f;
                    sh *= SupportedRenderingFeatures.active.divideBakedOutputByPI ? 1.0f : 1.0f / Mathf.PI;
                    for (int c = 0; c < 3; c++)
                    {
                        sh[c, 0] /= fC0;
                        sh[c, 1] /= -fC1; sh[c, 2] /= fC1; sh[c, 3] /= -fC1;
                        sh[c, 4] /= fC2; sh[c, 5] /= -fC2; sh[c, 6] /= fC3; sh[c, 7] /= -fC2; sh[c, 8] /= fC4;
                    }

                    // Cornette-Shanks zonal harmonics
                    // -------------------------------
                    // A zonal harmonic is just an SH function that is rotationally symmetric about
                    // an axis. A phase function only depends on the angle between two directions,
                    // e.g. an incoming light direction and the view direction, i.e. p(cosθ). So it
                    // is rotationally symmetric, and thus a good fit for zonal harmonics.
                    float g = fogData.fogAnisotropy;
                    float g2 = g * g;
                    float zh0 = 0.282095f;
                    float zh1 = 0.293162f * g * (4.0f + g2) / (2.0f + g2);
                    float zh2 = (0.126157f + 1.44179f * g2 + 0.324403f * g2 * g2) / (2.0f + g2);

                    // Convolution of the ambient SH and the phase ZH
                    // ----------------------------------------------
                    // According to Peter-Pike Sloan's "Stupid Spherical Harmonics Tricks" (page 6),
                    // an SH can be convolved with a circularly symmetric function like a ZH using
                    // the formula:
                    // convolved_sh_{m, l} = sqrt(4π/(2l + 1)) * zh_l * sh_{m, l}
                    float p0 = Mathf.Sqrt(4.0f * Mathf.PI) * zh0;        // When l = 0
                    float p1 = Mathf.Sqrt(4.0f * Mathf.PI / 3.0f) * zh1; // When l = 1
                    float p2 = Mathf.Sqrt(4.0f * Mathf.PI / 5.0f) * zh2; // When l = 2
                    // Convolve across R, G, B channels, given by c = 0, c = 1, c = 2 respectively.
                    for (int c = 0; c < 3; c++)
                    {
                        // m = 0 band
                        sh[c, 0] *= p0;
                        // m = 1 band
                        sh[c, 1] *= p1; sh[c, 2] *= p1; sh[c, 3] *= p1;
                        // m = 2 band
                        sh[c, 4] *= p2; sh[c, 5] *= p2; sh[c, 6] *= p2; sh[c, 7] *= p2; sh[c, 8] *= p2;
                    }

                    // Premultiply by the SH basis constants
                    // --------------------------------------
                    // Evaluating an SH means summing coefficient_{l,m} * basisFunction_{l,m}(dir) over
                    // the 9 terms (band l = 0..2, order m = -l..l). Each basis function is a
                    // polynomial in the direction scaled by a fixed normalization constant. To keep
                    // per-pixel evaluation cheap, SampleSH9 drops those constants and evaluates the
                    // bare polynomials, so we have to fold the constants into the coefficients here
                    // instead. The signs come from the canonical SH convention that
                    // RenderSettings.ambientProbe uses; without them SampleSH9 reads back a probe that
                    // is both wrongly scaled and has some directional terms flipped.
                    float k0 = 0.2820947918f, k1 = 0.4886025119f;
                    float k2 = 1.0925484306f, k3 = 0.3153915653f, k4 = 0.5462742153f;
                    for (int c = 0; c < 3; c++)
                    {
                        sh[c, 0] *= k0;
                        sh[c, 1] *= -k1; sh[c, 2] *= k1; sh[c, 3] *= -k1;
                        sh[c, 4] *= k2; sh[c, 5] *= -k2; sh[c, 6] *= k3; sh[c, 7] *= -k2; sh[c, 8] *= k4;
                    }

                    // Pack into { x, y, z, DC } order for SampleSH9
                    // ---------------------------------------------
                    for (int c = 0; c < 3; c++)
                    {
                        passData.phaseAmbientSH[c] = new Vector4(sh[c, 3], sh[c, 1], sh[c, 2], sh[c, 0] - sh[c, 6]);
                        passData.phaseAmbientSH[3 + c] = new Vector4(sh[c, 4], sh[c, 5], sh[c, 6] * 3.0f, sh[c, 7]);
                    }
                    passData.phaseAmbientSH[6] = new Vector4(sh[0, 8], sh[1, 8], sh[2, 8], 1.0f);
                }

                passData.cameraNearPlane = camera.nearClipPlane;

                passData.cameraPositionWS = camera.transform.position;

                // Input textures
                passData.maxZMaskTexture = maxZMaskTexture;
                builder.UseTexture(passData.maxZMaskTexture, AccessFlags.Read);

                passData.mainShadowMomentsAtlasToSlice = fogData.mainShadowMomentsAtlasToSlice;
                passData.mainShadowMomentsNumCascades = fogData.mainShadowMomentsNumCascades;
                passData.mainShadowMoments = fogData.mainShadowMoments;
                if (!passData.mainShadowMoments.IsValid())
                {
                    if (m_BlackTextureArrayRTHandle == null)
                    {
                        m_BlackTextureArray = new Texture2DArray(1, 1, 1, TextureFormat.RGBA32, false)
                        {
                            name = "Volumetric Fog Black Texture2DArray",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        m_BlackTextureArray.SetPixels32(new[] { new Color32(0, 0, 0, 0) }, 0);
                        m_BlackTextureArray.Apply(false, true);
                        m_BlackTextureArrayRTHandle = RTHandles.Alloc(m_BlackTextureArray);
                    }
                    passData.mainShadowMoments = renderGraph.ImportTexture(m_BlackTextureArrayRTHandle);
                }
                builder.UseTexture(passData.mainShadowMoments, AccessFlags.Read);

                passData.fogColumnDensity = fogData.fogColumnDensity;
                builder.UseTexture(passData.fogColumnDensity, AccessFlags.Read);
                passData.fogColumnDensityVoxelized = fogData.fogColumnDensityVoxelized;
                passData.globalFogVoxelized = fogData.globalFogVoxelized;
                passData.volumetricFogDensityTexture = fogData.volumetricFogDensityTextureHandle;
                builder.UseTexture(passData.volumetricFogDensityTexture, AccessFlags.Read);

                // Output fog columns
                passData.fogColumns = renderGraph.CreateTexture(new TextureDesc(fogColumnParams.numColumnsX, fogColumnParams.numColumnsY)
                {
                    format = GraphicsFormat.R16G16B16A16_SFloat,
                    dimension = TextureDimension.Tex3D,
                    slices = fogColumnParams.numKnots,
                    enableRandomWrite = true,
                    name = "Fog Column Lighting"
                });
                builder.UseTexture(passData.fogColumns, AccessFlags.ReadWrite);
                // Bind the fog columns globally for the apply pass and transparent surfaces.
                builder.SetGlobalTextureAfterPass(passData.fogColumns, SharedIDs._FogColumns);

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (VolumetricLightingPassData data, ComputeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    // The shadow caster pass decides the keyword when it executes
                    bool sampleLocalShadows = data.sampleLocalShadows && data.shadowData.isKeywordAdditionalLightShadowsEnabled;
                    cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !data.depthIsArray);
                    cmd.SetKeyword(cs, data.supportLocalLightsKeyword, data.applyLocalLights && !sampleLocalShadows);
                    cmd.SetKeyword(cs, data.supportLocalLightsShadowsKeyword, sampleLocalShadows);
                    cmd.SetKeyword(cs, data.lightFalloffQuadraticKeyword, data.useQuadraticFalloff);

                    if (data.applyLocalLights)
                    {
                        cmd.SetComputeConstantBufferParam(cs, SharedIDs.AdditionalLights, data.additionalLightsCB, 0, data.additionalLightsCBSizeBytes);
                        // ForwardLights' setup pass fills the per-light volumetric params when it executes, ahead of this pass
                        cmd.SetComputeVectorArrayParam(cs, SharedIDs._LocalLightParams, data.forwardLights.additionalLightsVolumetricParams);
                        if (RenderingUtils.useStructuredBuffer)
                            cmd.SetComputeBufferParam(cs, kernel, SharedIDs.urp_Tiles, data.tileMasksBuffer);
                        else
                            cmd.SetComputeConstantBufferParam(cs, SharedIDs.urp_TileBuffer, data.tileMasksBuffer, 0, UniversalRenderPipeline.maxTileWords * 4);
                        // The Forward+ params come from URP's global shader variables.
                        cmd.SetComputeBufferParam(cs, kernel, SharedIDs._SliceZBins, data.sliceZBins);
                        cmd.SetComputeIntParam(cs, SharedIDs._NumLocalTaps, data.numLocalTaps);
                        cmd.SetComputeIntParam(cs, SharedIDs._LocalTapMaxLights, data.localTapMaxLights);
                        cmd.SetComputeIntParam(cs, SharedIDs._LocalTapMaxTaps, data.localTapMaxTaps);
                    }
                    if (data.localTaps.IsValid())
                        cmd.SetComputeBufferParam(cs, kernel, ShaderIDs._LocalTaps, data.localTaps);
                    else
                        cmd.SetComputeBufferParam(cs, kernel, ShaderIDs._LocalTaps, data.emptyLocalTaps);

                    cmd.SetComputeMatrixParam(cs, SharedIDs._FogColumnCoordToViewDirWS, data.coordToViewDirWS);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthEncodingParams, data.encodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogColumnGridSize, data.fogColumnViewportSize);
                    UniversalRenderPipeline.InitializeLightConstants_Common(data.visibleLights, data.mainLightIndex,
                        out var mainLightPos, out var mainLightCol, out _, out _, out _);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._MainLightDirection, new Vector4(mainLightPos.x, mainLightPos.y, mainLightPos.z, 0f));
                    // The per-light volumetric params are filled by ForwardLights' setup pass, which executes before
                    // this one; they must be read here at render time, not when this pass is recorded.
                    Vector4 mainLightVolumetricParams = data.forwardLights.mainLightVolumetricParams;
                    cmd.SetComputeVectorParam(cs, ShaderIDs._MainLightColorVolumetric,
                        new Vector4(mainLightCol.x, mainLightCol.y, mainLightCol.z, 0f) * mainLightVolumetricParams.x);
                    float shadowDimmer = data.mainShadowMomentsNumCascades == 0 ? 0f : mainLightVolumetricParams.y;
                    cmd.SetComputeVectorParam(cs, ShaderIDs._MainShadowMultiplier,
                        new Vector4(shadowDimmer, 1f - shadowDimmer, 0f, 0f));
                    cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._MainShadowMoments, data.mainShadowMoments);
                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._MomentsAtlasToSlice, data.mainShadowMomentsAtlasToSlice);
                    cmd.SetComputeIntParam(cs, ShaderIDs._NumCascades, data.mainShadowMomentsNumCascades);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._ShadowTapParams, data.mainLightShadowTapParams);
                    cmd.SetComputeFloatParam(cs, SharedIDs._Anisotropy, data.fogAnisotropy);
                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._PhaseIntegrals, data.phaseIntegralTable);
                    cmd.SetComputeVectorArrayParam(cs, ShaderIDs._PhaseAmbientSH, data.phaseAmbientSH);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._FogAlbedo, data.volumetricFogAlbedo);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogDensity, data.volumetricFogDensity);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogAmbientMultiplier, data.volumetricFogAmbientMultiplier);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogDensityMode, (int)data.densityMode);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogVoxelized, data.globalFogVoxelized ? 1 : 0);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogBaseHeight, data.baseHeight);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogExponents, data.exponents);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);
                    cmd.SetComputeIntParam(cs, SharedIDs._NumDensitySamples, data.numDensitySamples);
                    cmd.SetComputeIntParam(cs, SharedIDs._DensityVoxelized, data.fogColumnDensityVoxelized ? 1 : 0);
                    cmd.SetComputeFloatParam(cs, SharedIDs._CameraNearPlane, data.cameraNearPlane);
                    cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);

                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._MaxZMaskTexture, data.maxZMaskTexture);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._DensitySamples, data.fogColumnDensity);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._FogDensityTexture, data.volumetricFogDensityTexture);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._FogColumns, data.fogColumns);

                    int dispatchX = CoreUtils.DivRoundUp(data.numColumnsX, 8);
                    int dispatchY = CoreUtils.DivRoundUp(data.numColumnsY, 8);
                    cmd.DispatchCompute(cs, kernel, dispatchX, dispatchY, 1);
                });

                fogData.fogColumns = passData.fogColumns;
            }
        }
    }
}

#endif
