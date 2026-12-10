#if VOLUMETRIC_FOG

using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal
{
    internal sealed class VolumetricFogFrameData : ContextItem
    {
        internal const int k_MaxShadowCascades = 4;

        internal static readonly GraphicsFormat k_ShadowMomentsFormat;

        static VolumetricFogFrameData()
        {
            static bool IsSupported(GraphicsFormat format) =>
                SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.LoadStore) &&
                SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Linear) &&
                SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render);

            if (IsSupported(GraphicsFormat.R16G16B16A16_UNorm))
                k_ShadowMomentsFormat = GraphicsFormat.R16G16B16A16_UNorm;
            else if (IsSupported(GraphicsFormat.R32G32B32A32_SFloat))
                k_ShadowMomentsFormat = GraphicsFormat.R32G32B32A32_SFloat;
            else
                k_ShadowMomentsFormat = GraphicsFormat.None;
        }

        public bool volumetricFogEnabled;
        public bool fogParamsValid;

        public float volumetricFogDensity;
        public float volumetricFogAmbientMultiplier;
        public Vector4 globalScattering;
        public Vector4 volumetricFogAlbedo;
        public float fogAnisotropy;
        public float multipleScatteringIntensity;

        public VolumetricFogDensityMode volumetricFogDensityMode;
        public float volumetricFogBaseHeight;
        public Vector2 volumetricFogExponents;
        public Texture volumetricFogDensityTexture;
        public float volumetricFogDensityTextureTiling;
        public TextureHandle volumetricFogDensityTextureHandle;

        public float screenFraction;
        public int numKnots;
        public int numDensitySamples;
        public int numMainShadowSamples;
        public int numLocalShadowSamples;
        public int numLocalCookieSamples;

        public FogColumnParams fogColumnParams;
        public TextureHandle maxZMaskTexture;
        public TextureHandle fogColumnDensity;
        public bool fogColumnDensityVoxelized;
        public bool globalFogVoxelized;
        public TextureHandle fogColumns;
        public TextureHandle opticalFogOpacity;

        public TextureHandle mainShadowMoments;
        public readonly Vector4[] mainShadowMomentsAtlasToSlice = new Vector4[k_MaxShadowCascades]; // xy = scale, zw = offset
        public int mainShadowMomentsNumCascades;

        public VolumetricFogLightFilter lightFilter;
        public bool applyLocalLights;
        public bool sampleLocalShadows;
        public Vector4 fpParams0, fpParams1, fpParams2;
        public BufferHandle sliceZBins;
        public BufferHandle localTaps;
        public int numLocalTaps;
        public int localTapMaxLights;
        public int localTapMaxTaps;

        public TextureHandle additionalShadowMoments;
        public Vector4[] additionalShadowMomentsSliceRects; // per shadow slice: xy = atlas uv offset, z = uv width, w = 1 / far plane
        public Vector4 additionalShadowMomentsParams; // x = atlas width / height, yz = moments texel size in uv

        public override void Reset()
        {
            volumetricFogEnabled = false;
            fogParamsValid = false;

            volumetricFogDensity = 0.0f;
            volumetricFogAmbientMultiplier = 0.0f;
            globalScattering = default;
            volumetricFogAlbedo = default;
            fogAnisotropy = 0.0f;
            multipleScatteringIntensity = 0.0f;

            volumetricFogDensityMode = VolumetricFogDensityMode.Constant;
            volumetricFogBaseHeight = 0.0f;
            volumetricFogExponents = default;
            volumetricFogDensityTexture = null;
            volumetricFogDensityTextureTiling = 0.0f;
            volumetricFogDensityTextureHandle = TextureHandle.nullHandle;

            screenFraction = 0.0f;
            numKnots = 0;
            numDensitySamples = 0;
            numMainShadowSamples = 0;
            numLocalShadowSamples = 0;
            numLocalCookieSamples = 0;

            fogColumnParams = default;
            maxZMaskTexture = TextureHandle.nullHandle;
            fogColumnDensity = TextureHandle.nullHandle;
            fogColumnDensityVoxelized = false;
            globalFogVoxelized = false;
            fogColumns = TextureHandle.nullHandle;
            opticalFogOpacity = TextureHandle.nullHandle;

            mainShadowMoments = TextureHandle.nullHandle;
            mainShadowMomentsNumCascades = 0;

            lightFilter = VolumetricFogLightFilter.AllLights;
            applyLocalLights = false;
            sampleLocalShadows = false;
            fpParams0 = default;
            fpParams1 = default;
            fpParams2 = default;
            sliceZBins = BufferHandle.nullHandle;
            localTaps = BufferHandle.nullHandle;
            numLocalTaps = 0;
            localTapMaxLights = 0;
            localTapMaxTaps = 0;

            additionalShadowMoments = TextureHandle.nullHandle;
            additionalShadowMomentsSliceRects = null;
            additionalShadowMomentsParams = default;
        }
    }
}

#endif
