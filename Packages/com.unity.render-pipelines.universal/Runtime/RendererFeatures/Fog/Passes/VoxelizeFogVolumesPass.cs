#if VOLUMETRIC_FOG

using Unity.Collections.LowLevel.Unsafe;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using SharedIDs = UnityEngine.Rendering.Universal.VolumetricFogRendererFeature.ShaderIDs;

namespace UnityEngine.Rendering.Universal
{
    internal class VoxelizeFogVolumesPass : ScriptableRenderPass
    {
        static class ShaderIDs
        {
            public static readonly int _FogVolumes = Shader.PropertyToID("_FogVolumes");
            public static readonly int _FogVolumeIndex = Shader.PropertyToID("_FogVolumeIndex");
            public static readonly int _FogVolumeColumnOffset = Shader.PropertyToID("_FogVolumeColumnOffset");
            public static readonly int _FogVolumeTime = Shader.PropertyToID("_FogVolumeTime");
            public static readonly int _FogVolumeDensityTexture = Shader.PropertyToID("_FogVolumeDensityTexture");
            public static readonly int _FogVolumeDensityTextureMode = Shader.PropertyToID("_FogVolumeDensityTextureMode");
        }

        // Must match k_DensityTextureMode* in VolumeVoxelization.compute.
        enum DensityTextureMode
        {
            None,
            Color,
            Alpha,
            Red,
        }

        ComputeShader m_Shader;
        int m_Kernel;
        LocalKeyword m_DisableTexture2DXArrayKeyword;

        class PassData
        {
            public ComputeShader cs;
            public int kernel;
            public LocalKeyword disableTexture2DXArrayKeyword;
            public bool depthIsArray;

            public FogVolumeManager fogVolumeManager;

            public int numColumnsX, numColumnsY;
            public int numKnots;
            public int numDensitySamples;
            public Vector4 fogColumnViewportSize;
            public Matrix4x4 coordToViewDirWS;
            public Vector4 encodingParams;
            public Vector4 decodingParams;
            public Vector4 cameraPositionWS;
            public float time;
            public readonly int[] columnOffset = new int[2];

            public BufferHandle fogVolumeBuffer;
            public TextureHandle maxZMaskTexture;
            public TextureHandle fogColumnDensity;
        }

        public VoxelizeFogVolumesPass()
        {
            GraphicsSettings.TryGetRenderPipelineSettings<VolumetricFogResources>(out var resources);
            m_Shader = resources?.volumeVoxelizationCS;
            if (m_Shader != null)
            {
                m_Kernel = m_Shader.FindKernel("VoxelizeFogVolumes");
                m_DisableTexture2DXArrayKeyword = new LocalKeyword(m_Shader, ShaderKeywordStrings.DisableTexture2DXArray);
            }
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (m_Shader == null)
                return;

            var cameraData = frameData.Get<UniversalCameraData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();
            if (!fogData.fogColumnDensity.IsValid() || !fogData.fogColumnDensityVoxelized || !fogData.maxZMaskTexture.IsValid())
                return;

            var fogVolumeManager = ((UniversalRenderer)cameraData.renderer).fogVolumeManager;

            // Culling completes at execution, so only the total count is known here.
            int maxFogVolumes = fogVolumeManager.numFogVolumes;
            if (maxFogVolumes == 0)
                return;

            ref readonly var fogColumnParams = ref fogData.fogColumnParams;

            using (var builder = renderGraph.AddUnsafePass<PassData>("Voxelize Fog Volumes", out var passData))
            {
                passData.cs = m_Shader;
                passData.kernel = m_Kernel;
                passData.disableTexture2DXArrayKeyword = m_DisableTexture2DXArrayKeyword;
                passData.depthIsArray = cameraData.cameraTargetDescriptor.dimension == TextureDimension.Tex2DArray;
                passData.fogVolumeManager = fogVolumeManager;
                passData.numColumnsX = fogColumnParams.numColumnsX;
                passData.numColumnsY = fogColumnParams.numColumnsY;
                passData.numKnots = fogColumnParams.numKnots;
                passData.numDensitySamples = fogColumnParams.numDensitySamples;
                passData.fogColumnViewportSize = fogColumnParams.viewportSize;
                passData.coordToViewDirWS = fogColumnParams.coordToViewDirWS;
                passData.encodingParams = fogColumnParams.encodingParams;
                passData.decodingParams = fogColumnParams.decodingParams;
                passData.cameraPositionWS = cameraData.camera.transform.position;
#if UNITY_EDITOR
                // Matches the time ScriptableRenderer gives shaders in _Time
                passData.time = Application.isPlaying ? Time.time : Time.realtimeSinceStartup;
#else
                passData.time = Time.time;
#endif

                var fogVolumeBufferDesc = new BufferDesc(
                    maxFogVolumes,
                    UnsafeUtility.SizeOf<FogVolumeData>(),
                    GraphicsBuffer.Target.Structured)
                {
                    name = "Fog Volume Data"
                };
                passData.fogVolumeBuffer = renderGraph.CreateBuffer(fogVolumeBufferDesc);
                builder.UseBuffer(passData.fogVolumeBuffer, AccessFlags.Write);

                passData.maxZMaskTexture = fogData.maxZMaskTexture;
                builder.UseTexture(passData.maxZMaskTexture, AccessFlags.Read);

                passData.fogColumnDensity = fogData.fogColumnDensity;
                builder.UseTexture(passData.fogColumnDensity, AccessFlags.ReadWrite);

                builder.SetRenderFunc(static (PassData data, UnsafeGraphContext context) =>
                {
                    var fogVolumeManager = data.fogVolumeManager;
                    int numFogVolumes = fogVolumeManager.CompleteCulling();
                    if (numFogVolumes == 0)
                        return;

                    var fogVolumeData = fogVolumeManager.visibleFogVolumeData;

                    var cmd = context.cmd;
                    var cs = data.cs;
                    int kernel = data.kernel;
                    GraphicsBuffer fogVolumeBuffer = data.fogVolumeBuffer;

                    cmd.SetBufferData(fogVolumeBuffer, fogVolumeData, 0, 0, numFogVolumes);

                    cmd.SetKeyword(cs, data.disableTexture2DXArrayKeyword, !data.depthIsArray);
                    cmd.SetComputeMatrixParam(cs, SharedIDs._FogColumnCoordToViewDirWS, data.coordToViewDirWS);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthEncodingParams, data.encodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._DepthDecodingParams, data.decodingParams);
                    cmd.SetComputeVectorParam(cs, SharedIDs._FogColumnGridSize, data.fogColumnViewportSize);
                    cmd.SetComputeVectorParam(cs, SharedIDs._CameraPositionWS, data.cameraPositionWS);
                    cmd.SetComputeIntParam(cs, SharedIDs._FogColumnNumKnots, data.numKnots);
                    cmd.SetComputeIntParam(cs, SharedIDs._NumDensitySamples, data.numDensitySamples);
                    cmd.SetComputeFloatParam(cs, ShaderIDs._FogVolumeTime, data.time);
                    cmd.SetComputeBufferParam(cs, kernel, ShaderIDs._FogVolumes, fogVolumeBuffer);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._MaxZMaskTexture, data.maxZMaskTexture);
                    cmd.SetComputeTextureParam(cs, kernel, SharedIDs._DensitySamples, data.fogColumnDensity);

                    for (int fogVolumeIndex = 0; fogVolumeIndex < numFogVolumes; ++fogVolumeIndex)
                    {
                        Texture densityTexture = (fogVolumeData[fogVolumeIndex].flags & (uint)FogVolumeFlags.DensityTexture) != 0
                            ? fogVolumeManager.GetVisibleFogVolume(fogVolumeIndex).densityTexture
                            : null;
                        var columnBounds = fogVolumeData[fogVolumeIndex].columnBounds;

                        var densityTextureMode = DensityTextureMode.None;
                        Texture boundDensityTexture = CoreUtils.blackVolumeTexture;

                        // Ignore density textures that aren't 3D.
                        if (densityTexture != null && densityTexture.dimension == TextureDimension.Tex3D)
                        {
                            var format = densityTexture.graphicsFormat;
                            if (GraphicsFormatUtility.IsAlphaOnlyFormat(format))
                                densityTextureMode = DensityTextureMode.Alpha;
                            else if (GraphicsFormatUtility.GetColorComponentCount(format) == 1)
                                densityTextureMode = DensityTextureMode.Red;
                            else
                                densityTextureMode = DensityTextureMode.Color;

                            boundDensityTexture = densityTexture;
                        }

                        int columnStartX = Mathf.Clamp(Mathf.FloorToInt(columnBounds.x), 0, data.numColumnsX);
                        int columnStartY = Mathf.Clamp(Mathf.FloorToInt(columnBounds.y), 0, data.numColumnsY);
                        int columnEndX = Mathf.Clamp(Mathf.CeilToInt(columnBounds.z), 0, data.numColumnsX);
                        int columnEndY = Mathf.Clamp(Mathf.CeilToInt(columnBounds.w), 0, data.numColumnsY);
                        if (columnEndX > columnStartX && columnEndY > columnStartY)
                        {
                            cmd.SetComputeTextureParam(cs, kernel, ShaderIDs._FogVolumeDensityTexture, boundDensityTexture);
                            cmd.SetComputeIntParam(cs, ShaderIDs._FogVolumeDensityTextureMode, (int)densityTextureMode);
                            cmd.SetComputeIntParam(cs, ShaderIDs._FogVolumeIndex, fogVolumeIndex);
                            data.columnOffset[0] = columnStartX;
                            data.columnOffset[1] = columnStartY;
                            cmd.SetComputeIntParams(cs, ShaderIDs._FogVolumeColumnOffset, data.columnOffset);
                            cmd.DispatchCompute(cs, kernel,
                                CoreUtils.DivRoundUp(columnEndX - columnStartX, 8),
                                CoreUtils.DivRoundUp(columnEndY - columnStartY, 8),
                                1);
                        }
                    }
                });
            }
        }
    }
}

#endif
