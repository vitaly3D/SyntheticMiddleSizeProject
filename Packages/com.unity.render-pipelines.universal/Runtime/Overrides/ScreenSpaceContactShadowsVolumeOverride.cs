#if SCREEN_SPACE_CONTACT_SHADOWS
using System;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// A volume component that holds settings for screen space contact shadows, which the Screen Space Shadows renderer
    /// feature adds to the main light's shadows.
    /// </summary>
    /// <remarks>
    /// Contact shadows march the depth buffer toward the main light to add short, sharp shadows that the shadow map
    /// cannot resolve.
    /// </remarks>
    [Serializable, VolumeComponentMenu("Lighting/Screen Space Contact Shadows")]
    [DisplayInfo(name = "Screen Space Contact Shadows")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [VolumeRequiresRendererFeatures(typeof(ScreenSpaceShadows))]
    [URPHelpURL("urp/renderer-feature-screen-space-shadows")]
    public sealed class ScreenSpaceContactShadowsVolumeOverride : VolumeComponent, IPostProcessComponent
    {
        /// <summary>
        /// Whether contact shadows render for the cameras this volume affects.
        /// </summary>
        [InspectorName("State")]
        [Tooltip("Turns contact shadows on or off in the area this Volume affects.")]
        public BoolParameter enabled = new BoolParameter(false, BoolParameter.DisplayType.EnumPopup);

        /// <summary>
        /// The opacity of the contact shadows, scaled by the main light's Shadow Strength. A value of 0 disables
        /// contact shadows.
        /// </summary>
        [Tooltip("Controls how dark contact shadows are. Lower values make them lighter.")]
        public ClampedFloatParameter opacity = new ClampedFloatParameter(1f, 0f, 1f);

        /// <summary>
        /// The assumed thickness of occluders, as a fraction of the receiving pixel's remaining depth range.
        /// </summary>
        /// <remarks>
        /// Larger values let thin occluders seen from above cast contact shadows and ignore small depth differences
        /// between neighboring faces of curved surfaces.
        /// They also smear shadows from foreground objects onto surfaces far behind them.
        /// </remarks>
        [Header("Shadow Shape")]
        [Tooltip("Sets how thick surfaces are treated when they block light. Increase it to fill gaps in shadows from thin objects such as leaves.")]
        public ClampedFloatParameter thickness = new ClampedFloatParameter(0.005f, 0.001f, 0.05f);

        /// <summary>
        /// The sharpness of the contact shadow edges. Higher values produce sharper edges.
        /// </summary>
        [Tooltip("Controls how sharp the edges of contact shadows are. Higher values give sharper edges.")]
        public ClampedFloatParameter edgeSharpness = new ClampedFloatParameter(4f, 1f, 8f);

        /// <summary>
        /// The depth difference between neighboring pixels, as a fraction of the sampled pixel's remaining depth range,
        /// below which a surface is treated as continuous, so it does not shadow itself.
        /// The Volume inspector does not show this setting, since the default suits most content. Set it from script if
        /// a scene needs it, and turn on its override state.
        /// </summary>
        [HideInInspector]
        public ClampedFloatParameter selfShadowingTolerance = new ClampedFloatParameter(0.02f, 0.001f, 0.1f);

        /// <summary>
        /// Whether to skip the contact shadow calculation for receivers that the shadow map already darkens at least as
        /// much as a contact shadow could.
        /// Skipping never changes the rendered image. Turn it off only to measure the full cost of contact shadows
        /// while profiling.
        /// The Volume inspector does not show this setting. Set it from script, and turn on its override state.
        /// </summary>
        [HideInInspector]
        public BoolParameter skipShadowedReceivers = new BoolParameter(true);

        /// <summary>
        /// The depth from the camera below which receivers get no contact shadows.
        /// </summary>
        [Header("Range")]
        [Tooltip("Surfaces closer to the camera than this distance don't get contact shadows.")]
        public MinFloatParameter minDistance = new MinFloatParameter(0f, 0f);

        /// <summary>
        /// The distance over which contact shadows fade in after <see cref="minDistance"/>.
        /// </summary>
        [Tooltip("Sets the distance over which contact shadows fade in after Min Distance.")]
        public MinFloatParameter fadeInDistance = new MinFloatParameter(0f, 0f);

        /// <summary>
        /// The depth from the camera above which receivers get no contact shadows.
        /// </summary>
        [Tooltip("Contact shadows finish fading out at this distance from the camera. If Beyond Shadow Distance is off, they also stop at the shadow distance.")]
        public MinFloatParameter maxDistance = new MinFloatParameter(50f, 0f);

        /// <summary>
        /// The distance over which contact shadows fade out before <see cref="maxDistance"/>.
        /// </summary>
        [Tooltip("Sets the distance over which contact shadows fade out before Max Distance.")]
        public MinFloatParameter fadeOutDistance = new MinFloatParameter(5f, 0f);

        /// <summary>
        /// Whether contact shadows continue on opaque surfaces beyond the shadow distance (<see
        /// cref="ShadowsVolumeOverride.maxShadowDistance"/>), up to <see cref="maxDistance"/>.
        /// </summary>
        /// <remarks>
        /// The shadow map still fades out at the shadow distance.
        /// In Distance Shadowmask mode, baked shadows beyond the shadow distance are not blended in for these surfaces.
        /// </remarks>
        [Tooltip("Keeps contact shadows beyond the shadow distance, up to Max Distance.")]
        public BoolParameter beyondShadowDistance = new BoolParameter(false);

        /// <summary>
        /// The limit on the Contact Shadow Offset of materials set to Small Scale.
        /// </summary>
        [Header("Offset Limits")]
        [AdditionalProperty]
        [Tooltip("Limits how far fine surface detail can offset contact shadows. Adjust it for games with a very small or very large world scale.")]
        public ClampedFloatParameter maxSmallScaleOffset = new ClampedFloatParameter(0.08f, 0f, 0.12f);

        /// <summary>
        /// The limit on the Contact Shadow Offset of materials set to Large Scale.
        /// </summary>
        [AdditionalProperty]
        [Tooltip("Limits how far large shapes can offset contact shadows. Adjust it for games with a very small or very large world scale.")]
        public ClampedFloatParameter maxLargeScaleOffset = new ClampedFloatParameter(4f, 0f, 6f);

        /// <summary>
        /// Checks whether contact shadows are enabled and their Opacity is above 0.
        /// </summary>
        /// <returns><c>true</c> if the effect should be rendered, <c>false</c> otherwise.</returns>
        public bool IsActive()
        {
            return enabled.value && opacity.value > 0f;
        }
    }
}
#endif
