#if VOLUMETRIC_FOG

using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    internal class VoxelizeGlobalFogPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _VolumetricFogScattering = Shader.PropertyToID("_VolumetricFogScattering");
            public static readonly int _VolumetricFogDensityTextureTiling = Shader.PropertyToID("_VolumetricFogDensityTextureTiling");
        }

        ComputeShader m_Shader;
        int m_Kernel;
        LocalKeyword m_DisableTexture2DXArrayKeyword;
        Texture3D m_BlackVolume;
        RTHandle m_BlackVolumeRTHandle;
        RTHandle m_EmptyDensityRTHandle;
        RTHandle m_DensityTextureRTHandle;
        Texture m_DensityTextureSrc;

        class PassData
        {
            public ComputeShader cs;
            public int kernel;
            public LocalKeyword disableTexture2DXArrayKeyword;
            public bool depthIsArray;

            public int numColumnsX, numColumnsY;
            public int numKnots;
            public int numDensitySamples;
            public Vector4 fogColumnViewportSize;
            public Matrix4x4 coordToViewDirWS;
            public Vector4 decodingParams;
            public Vector4 cameraPositionWS;

            public bool voxelizeGlobalFog;
            public VolumetricFogDensityMode densityMode;
            public Vector4 volumetricFogScattering;
            public float volumetricFogDensity;
            public float volumetricFogAmbientMultiplier;
            public float baseHeight;
            public Vector2 exponents;
            public TextureHandle densityTexture;
            public float densityTextureTiling;

            public TextureHandle maxZMaskTexture;
            public TextureHandle fogColumnDensity;
        }

        public VoxelizeGlobalFogPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            m_Shader = resources.volumeVoxelizationCS;
            if (m_Shader != null)
            {
                m_Kernel = m_Shader.FindKernel("VoxelizeGlobalFog");
                m_DisableTexture2DXArrayKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.DisableTexture2DXArray);
            }
        }

        public void Dispose()
        {
            m_BlackVolumeRTHandle?.Release();
            m_BlackVolumeRTHandle = null;
            CoreUtils.Destroy(m_BlackVolume);
            m_BlackVolume = null;
            m_EmptyDensityRTHandle?.Release();
            m_EmptyDensityRTHandle = null;
            m_DensityTextureRTHandle?.Release();
            m_DensityTextureRTHandle = null;
            m_DensityTextureSrc = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogParamsValid || !fogData.maxZMaskTexture.IsValid())
                return;

            ref readonly var fogColumnParams = ref fogData.fogColumnParams;

            if (m_BlackVolumeRTHandle == null)
            {
                m_BlackVolume = new Texture3D(1, 1, 1, TextureFormat.RGBA32, false)
                {
                    name = "Volumetric Fog Black Texture3D",
                    hideFlags = HideFlags.HideAndDontSave
                };
                m_BlackVolume.SetPixels32(new[] { new Color32(0, 0, 0, 255) });
                m_BlackVolume.Apply(false, true);
                m_BlackVolumeRTHandle = RTHandles.Alloc(m_BlackVolume);
            }
            var blackVolume = renderGraph.ImportTexture(m_BlackVolumeRTHandle);
            fogData.volumetricFogDensityTextureHandle = blackVolume;

            // The Constant and Height modes integrate the global fog in analytically in VolumetricLighting, so there are
            // no density samples, unless Fog Volumes are rendered into them.
            var fogVolumeManager = ((UniversalRenderer)cameraData.renderer).fogVolumeManager;
            bool voxelizeGlobalFog = fogData.volumetricFogDensityMode == VolumetricFogDensityMode.Texture ||
                fogVolumeManager.HasNonAdditiveFogVolume();
            if (!voxelizeGlobalFog && fogVolumeManager.numFogVolumes == 0)
            {
                // Bound but never read, as the density samples aren't voxelized
                if (m_EmptyDensityRTHandle == null)
                    m_EmptyDensityRTHandle = RTHandles.Alloc(1, 1, slices: 1, colorFormat: GraphicsFormat.R32_UInt, dimension: TextureDimension.Tex3D, name: "Empty Fog Column Density");
                fogData.fogColumnDensity = renderGraph.ImportTexture(m_EmptyDensityRTHandle);
                return;
            }

            if (fogData.volumetricFogDensityMode == VolumetricFogDensityMode.Texture)
            {
                if (m_DensityTextureRTHandle == null || m_DensityTextureSrc != fogData.volumetricFogDensityTexture)
                {
                    m_DensityTextureRTHandle?.Release();
                    m_DensityTextureRTHandle = RTHandles.Alloc(fogData.volumetricFogDensityTexture);
                    m_DensityTextureSrc = fogData.volumetricFogDensityTexture;
                }
                fogData.volumetricFogDensityTextureHandle = renderGraph.ImportTexture(m_DensityTextureRTHandle);
            }

            using (var builder = renderGraph.AddUnsafePass<PassData>("Voxelize Global Fog", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.disableTexture2DXArrayKeyword = m_DisableTexture2DXArrayKeyword;
                passData.depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;

                // Uniforms
                passData.numColumnsX = fogColumnParams.numColumnsX;
                passData.numColumnsY = fogColumnParams.numColumnsY;
                passData.numKnots = fogColumnParams.numKnots;
                passData.numDensitySamples = fogColumnParams.numDensitySamples;
                passData.fogColumnViewportSize = fogColumnParams.viewportSize;
                passData.coordToViewDirWS = fogColumnParams.coordToViewDirWS;
                passData.decodingParams = fogColumnParams.decodingParams;
                passData.cameraPositionWS = cameraData.camera.transform.position;
                passData.voxelizeGlobalFog = voxelizeGlobalFog;
                passData.densityMode = fogData.volumetricFogDensityMode;
                passData.volumetricFogScattering = fogData.globalScattering;
                passData.volumetricFogDensity = fogData.volumetricFogDensity;
                passData.volumetricFogAmbientMultiplier = fogData.volumetricFogAmbientMultiplier;
                passData.baseHeight = fogData.volumetricFogBaseHeight;
                passData.exponents = fogData.volumetricFogExponents;
                passData.densityTexture = fogData.volumetricFogDensityTextureHandle;
                builder.UseTexture(passData.densityTexture, AccessFlags.Read);
                passData.densityTextureTiling = fogData.volumetricFogDensityTextureTiling;
                passData.maxZMaskTexture = fogData.maxZMaskTexture;
                builder.UseTexture(passData.maxZMaskTexture, AccessFlags.Read);

                // Output texture
                passData.fogColumnDensity = renderGraph.CreateTexture(new TextureDesc(fogColumnParams.numColumnsX, fogColumnParams.numColumnsY)
                {
                    format = GraphicsFormat.R32_UInt,
                    dimension = TextureDimension.Tex3D,
                    slices = 2 * fogColumnParams.numDensitySamples,
                    enableRandomWrite = true,
                    name = "Fog Column Density"
                });
                builder.UseTexture(passData.fogColumnDensity, AccessFlags.Write);

                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext ctx) =>
                {
                    var cmd = ctx.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;

                    cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !data.depthIsArray);
                    cmd.SetComputeMatrixParam(cs, SharedIDs._FogColumnCoordToViewDirWS, data.coordToViewDirWS);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogColumnGridSize, data.fogColumnViewportSize);
                    cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogVoxelized, data.voxelizeGlobalFog ? 1 : 0);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogDensityMode, (int)data.densityMode);
                    cmd.SetComputeVectorParam(cs, ShaderIDs._VolumetricFogScattering, data.volumetricFogScattering);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogDensity, data.volumetricFogDensity);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogAmbientMultiplier, data.volumetricFogAmbientMultiplier);
                    cmd.SetComputeFloatParam(cs, SharedIDs._FogBaseHeight, data.baseHeight);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogExponents, data.exponents);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._VolumetricFogDensityTextureTiling, data.densityTextureTiling);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);
                    cmd.SetComputeIntParam(cs, SharedIDs._NumDensitySamples, data.numDensitySamples);

                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._FogDensityTexture, data.densityTexture);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._DensitySamples, data.fogColumnDensity);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._MaxZMaskTexture, data.maxZMaskTexture);

                    int dispatchX = CoreUtils.DivRoundUp(data.numColumnsX, 8);
                    int dispatchY = CoreUtils.DivRoundUp(data.numColumnsY, 8);
                    cmd.DispatchCompute(cs, kernel, dispatchX, dispatchY, 1);
                });

                fogData.fogColumnDensity = passData.fogColumnDensity;
                fogData.fogColumnDensityVoxelized = true;
                fogData.globalFogVoxelized = voxelizeGlobalFog;
            }
        }
    }
}

#endif
