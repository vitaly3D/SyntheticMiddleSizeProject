#if VOLUMETRIC_FOG

using System;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// A volume component that holds settings for volumetric fog.
    /// </summary>
    [Serializable, VolumeComponentMenu("Fog")]
    [DisplayInfo(name = "Fog")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    public sealed class FogVolumeComponent : VolumeComponent
    {
        /// <summary>
        /// The albedo of the volumetric fog.
        /// </summary>
        [Tooltip("The albedo of the volumetric fog.")]
        public ColorParameter volumetricFogAlbedo = new ColorParameter(Color.white, hdr: true, showAlpha: false, showEyeDropper: true);

        /// <summary>
        /// Controls the angular distribution of scattered light via the Cornette-Shanks phase function. 0 means that
        /// light is equally scattered forwards and backwards, positive values favor forward scattering, negative values
        /// favor backward scattering.
        /// </summary>
        // The default 0.65 is chosen because it makes "godrays" visible out of the box.
        [Tooltip("Controls the angular distribution of scattered light via the Cornette-Shanks phase function. 0 means that light is equally scattered forwards and backwards, positive values favor forward scattering, negative values favor backward scattering.")]
        public ClampedFloatParameter anisotropy = new ClampedFloatParameter(0.65f, -1.0f, 1.0f);

        /// <summary>
        /// Controls which lights contribute to the fog lighting.
        /// <see cref="VolumetricFogLightFilter.DirectionalOnly"/> strips the additional-lights (point + spot) from
        /// the lighting compute via a shader keyword, making fog cheaper to compute.
        /// </summary>
        [Tooltip("Controls which lights contribute to the fog lighting. Directional Only strips the additional-lights (point + spot) from the lighting compute via a shader keyword, making fog cheaper to compute.")]
        public VolumetricFogLightFilterParameter lightFilter = new VolumetricFogLightFilterParameter(VolumetricFogLightFilter.AllLights);

        /// <summary>
        /// Scales the ambient light that the volumetric fog scatters. 0 removes ambient light from the fog.
        /// </summary>
        [Tooltip("Scales the ambient light that the volumetric fog scatters. 0 removes ambient light from the fog.")]
        public MinFloatParameter ambientMultiplier = new MinFloatParameter(1.0f, 0.0f);

        /// <summary>
        /// Screen-space approximation of multiple scattering: where fog opacity is high, the post-fog scene color is
        /// sampled from a Gaussian color pyramid at a mip level proportional to opacity × intensity. Gives a soft
        /// "scattered" look on objects seen through dense fog. 0 disables the pass entirely.
        /// </summary>
        [Tooltip("Screen-space approximation of multiple scattering: where fog opacity is high, the post-fog scene color is sampled from a Gaussian color pyramid at a mip level proportional to opacity × intensity. Gives a soft \"scattered\" look on objects seen through dense fog. 0 disables the pass entirely.")]
        public ClampedFloatParameter multipleScatteringIntensity = new ClampedFloatParameter(0.0f, 0.0f, 2.0f);

        /// <summary>
        /// Fog column resolution as a percentage of the screen. Lower values are cheaper but produce blockier fog.
        /// </summary>
        [Tooltip("Fog column resolution as a percentage of the screen. Lower values are cheaper but produce blockier fog.")]
        public ClampedFloatParameter screenResolutionPercentage = new ClampedFloatParameter(12.5f, 3.125f, 50.0f);

        /// <summary>
        /// Number of knots stored along depth. More knots make the fog more accurate on transparents and overlapping
        /// geometry, at the at the cost of memory and compute.
        /// </summary>
        [Tooltip("Number of knots stored along depth. More knots make the fog more accurate on transparents and overlapping geometry, at the cost of memory and compute.")]
        public ClampedIntParameter numKnots = new ClampedIntParameter(16, 2, 256);

        /// <summary>
        /// Number of density samples along each fog column, spread evenly over the knots, with at least
        /// one per knot. More samples make the fog more accurate when density varies along depth, at the cost of
        /// memory and compute.
        /// </summary>
        [Tooltip("Number of density samples along each fog column, with at least one per knot. More samples make the fog more accurate when density varies along depth, at the cost of memory and compute.")]
        public ClampedIntParameter numDensitySamples = new ClampedIntParameter(16, 2, 64);

        /// <summary>
        /// Number of main light shadow samples along each fog column.
        /// Higher values resolve thinner light shafts, lower values are cheaper. Zero turns main light shadows off in
        /// the fog.
        /// </summary>
        [Tooltip("Number of main light shadow samples along each fog column. Higher values resolve thinner light shafts, lower values are cheaper. Zero turns main light shadows off in the fog.")]
        public ClampedIntParameter numMainShadowSamples = new ClampedIntParameter(16, 0, 64);

        /// <summary>
        /// Number of shadow samples per local light along each fog column. Higher values resolve
        /// thinner light shafts, lower values are cheaper. Off turns local light shadows off in the fog.
        /// </summary>
        [Tooltip("Number of shadow samples per local light along each fog column. Higher values resolve thinner light shafts, lower values are cheaper. Off turns local light shadows off in the fog.")]
        public NoInterpClampedIntParameter numLocalShadowSamples = new NoInterpClampedIntParameter(4, 0, 16);

        /// <summary>
        /// Number of cookie samples per local light along each fog column. Higher values resolve finer
        /// cookie detail, lower values are cheaper. Off turns local light cookies off in the fog.
        /// </summary>
        [Tooltip("Number of cookie samples per local light along each fog column. Higher values resolve finer cookie detail, lower values are cheaper. Off turns local light cookies off in the fog.")]
        public NoInterpClampedIntParameter numLocalCookieSamples = new NoInterpClampedIntParameter(4, 0, 16);

        /// <summary>
        /// Whether volumetric fog is rendered.
        /// </summary>
        [Tooltip("Whether volumetric fog is rendered.")]
        public BoolParameter volumetricFogEnabled = new BoolParameter(false);

        /// <summary>
        /// How the volumetric fog density is distributed. <see cref="VolumetricFogDensityMode.Constant"/> applies a
        /// uniform density everywhere; <see cref="VolumetricFogDensityMode.Height"/> fades the density out with
        /// height between <see cref="volumetricFogBaseHeight"/> and <see cref="volumetricFogMaximumHeight"/>;
        /// <see cref="VolumetricFogDensityMode.Texture"/> applies the same height falloff and additionally
        /// modulates the density by a repeating 3D texture.
        /// </summary>
        [Tooltip("How the volumetric fog density is distributed. Constant applies a uniform density everywhere; Height additionally fades the density out with height between Base Height and Max Height; Texture applies the same height falloff and additionally modulates the density by a repeating 3D texture.")]
        public VolumetricFogDensityModeParameter volumetricFogDensityMode = new VolumetricFogDensityModeParameter(VolumetricFogDensityMode.Constant);

        /// <summary>
        /// How thick the volumetric fog is. Higher values make it denser and harder to see through.
        /// </summary>
        [Tooltip("How thick the volumetric fog is. Higher values make it denser and harder to see through.")]
        public MinFloatParameter volumetricFogDensity = new MinFloatParameter(0.01f, 0.0f);

        /// <summary>
        /// A 3D texture whose red channel modulates the height-based volumetric fog density when
        /// <see cref="volumetricFogDensityMode"/> is <see cref="VolumetricFogDensityMode.Texture"/>. The texture
        /// tiles and repeats across world space, so a small tiling noise texture can drive large-scale fog variation.
        /// </summary>
        [Tooltip("A 3D texture whose red channel modulates the volumetric fog density. The texture tiles and repeats across world space, so a small noise texture can drive large-scale fog variation.")]
        public Texture3DParameter volumetricFogDensityTexture = new Texture3DParameter(null);

        /// <summary>
        /// How many times <see cref="volumetricFogDensityTexture"/> repeats per world-space meter. Higher values
        /// repeat the texture more often, producing higher-frequency density variation.
        /// </summary>
        [Tooltip("How many times the density texture repeats per world-space meter. Higher values repeat the texture more often, producing higher-frequency density variation.")]
        public MinFloatParameter volumetricFogDensityTextureTiling = new MinFloatParameter(1.0f, 0.001f);

        /// <summary>
        /// The height (in meters) up to which the volumetric fog stays at full density. Above it, the fog
        /// gradually thins out, fading away by <see cref="volumetricFogMaximumHeight"/>.
        /// </summary>
        [Tooltip("The height (in meters) up to which the volumetric fog stays at full density. Above it, the fog gradually thins out, fading away by Max Height.")]
        public FloatParameter volumetricFogBaseHeight = new FloatParameter(0.0f);

        /// <summary>
        /// The height (in meters) at which the volumetric fog has essentially faded to nothing. Together with
        /// <see cref="volumetricFogBaseHeight"/> it sets how quickly the fog thins with height.
        /// </summary>
        [Tooltip("The height (in meters) at which the volumetric fog has essentially faded to nothing. Together with Base Height it sets how quickly the fog thins with height.")]
        public FloatParameter volumetricFogMaximumHeight = new FloatParameter(50.0f);

        /// <inheritdoc/>
        public override void Override(VolumeComponent state, float interpFactor)
        {
            // When blending between fog off -> on, interpolate the density too. Otherwise the fog
            // just snaps on suddenly.
            //
            // Volumes blend into the stack one at a time in priority order, so when several volumes
            // toggle the same enable flag, each fade starts from whatever density lower-priority
            // volumes already wrote — the same sequential composition as standard parameter blending.
            var stack = (FogVolumeComponent)state;
            bool volumetricWasEnabled = stack.volumetricFogEnabled.value;
            float volumetricStackDensity = stack.volumetricFogDensity.value;

            base.Override(state, interpFactor);

            if (volumetricFogEnabled.overrideState && volumetricFogEnabled.value != volumetricWasEnabled)
            {
                float targetDensity = volumetricFogDensity.overrideState ? volumetricFogDensity.value : volumetricStackDensity;
                float fromDensity = volumetricWasEnabled ? volumetricStackDensity : 0.0f;
                float toDensity = volumetricFogEnabled.value ? targetDensity : 0.0f;
                stack.volumetricFogDensity.value = Mathf.Lerp(fromDensity, toDensity, interpFactor);
                stack.volumetricFogDensity.overrideState = true;
                stack.volumetricFogEnabled.value = interpFactor < 1.0f || volumetricFogEnabled.value;
            }
        }
    }

    /// <summary>
    /// How the volumetric fog density is distributed in space.
    /// </summary>
    public enum VolumetricFogDensityMode
    {
        /// <summary>Uniform density everywhere.</summary>
        Constant,
        /// <summary>Density fades out with height between the base and maximum heights.</summary>
        Height,
        /// <summary>Density fades out with height and is additionally modulated by a 3D texture that tiles and repeats across world space.</summary>
        Texture,
    }

    /// <summary>
    /// A <see cref="VolumeParameter"/> wrapper for <see cref="VolumetricFogDensityMode"/>.
    /// </summary>
    [Serializable]
    public sealed class VolumetricFogDensityModeParameter : VolumeParameter<VolumetricFogDensityMode>
    {
        /// <summary>
        /// Creates a new <see cref="VolumetricFogDensityModeParameter"/>.
        /// </summary>
        /// <param name="value">The initial density mode.</param>
        /// <param name="overrideState">Whether the parameter is overridden in the volume profile.</param>
        public VolumetricFogDensityModeParameter(VolumetricFogDensityMode value, bool overrideState = false)
            : base(value, overrideState) { }
    }

    /// <summary>
    /// Which lights contribute to volumetric fog lighting evaluation.
    /// </summary>
    public enum VolumetricFogLightFilter
    {
        /// <summary>Evaluate the main directional light plus all additional punctual lights in the fog.</summary>
        AllLights = 0,
        /// <summary>Evaluate only the main directional light in the fog; skip point and spot lights entirely.</summary>
        DirectionalOnly = 1,
    }

    /// <summary>
    /// A <see cref="VolumeParameter"/> wrapper for <see cref="VolumetricFogLightFilter"/>.
    /// </summary>
    [Serializable]
    public sealed class VolumetricFogLightFilterParameter : VolumeParameter<VolumetricFogLightFilter>
    {
        /// <summary>
        /// Creates a new <see cref="VolumetricFogLightFilterParameter"/>.
        /// </summary>
        /// <param name="value">The initial light filter.</param>
        /// <param name="overrideState">Whether the parameter is overridden in the volume profile.</param>
        public VolumetricFogLightFilterParameter(VolumetricFogLightFilter value, bool overrideState = false)
            : base(value, overrideState) { }
    }
}

#endif
