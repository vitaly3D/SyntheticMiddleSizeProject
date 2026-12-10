using System;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// A volume component that holds settings for the Exposure.
    /// </summary>
    [Serializable, VolumeComponentMenu("Exposure")]
    [SupportedOnRenderPipeline(typeof(UniversalRenderPipelineAsset))]
    [DisplayInfo(name = "Exposure")]
    public sealed class ExposureVolume : VolumeComponent, ISerializationCallbackReceiver
    {
        /// <summary>
        /// Specifies the method that determines how to expose the frame.
        /// </summary>
        /// <seealso cref="ExposureVolume.mode"/>
        public enum Mode
        {
            /// <summary>
            /// Allows you to manually set the Scene exposure.
            /// </summary>
            /// <seealso cref="ExposureVolume.fixedExposure"/>
            Fixed,

            /// <summary>
            /// Sets the exposure from the luminance of the frame, weighted by the metering mode.
            /// The exposure measured in a frame is used in the next one.
            /// </summary>
            /// <seealso cref="ExposureVolume.meteringMode"/>
            /// <seealso cref="ExposureVolume.compensation"/>
            /// <seealso cref="ExposureVolume.limitMin"/>
            /// <seealso cref="ExposureVolume.limitMax"/>
            /// <seealso cref="ExposureVolume.adaptationMode"/>
            Automatic,
        }

        /// <summary>
        /// Specifies how automatic exposure weights the pixels of the frame when it measures the luminance.
        /// </summary>
        /// <seealso cref="ExposureVolume.meteringMode"/>
        public enum MeteringMode
        {
            /// <summary>
            /// Gives every pixel of the frame the same weight.
            /// </summary>
            Average,

            /// <summary>
            /// Gives the pixels in the center of the frame the highest weight, and lowers the weight toward the borders.
            /// </summary>
            CenterWeighted,
        }

        /// <summary>
        /// Specifies the method that automatic exposure uses to change the exposure when the Camera moves from dark to light and vice versa.
        /// </summary>
        /// <seealso cref="ExposureVolume.adaptationMode"/>
        public enum AdaptationMode
        {
            /// <summary>
            /// Changes the exposure immediately.
            /// </summary>
            Fixed,

            /// <summary>
            /// Changes the exposure over time.
            /// </summary>
            /// <seealso cref="ExposureVolume.adaptationSpeedDarkToLight"/>
            /// <seealso cref="ExposureVolume.adaptationSpeedLightToDark"/>
            Progressive,
        }

        /// <summary>
        /// Specifies the method that determines how to expose the frame.
        /// </summary>
        /// <seealso cref="Mode"/>
        [Tooltip("Specifies the method that is used to process exposure.")]
        public EnumParameter<Mode> mode = new(Mode.Fixed);
        // One EV inside the normal float range, because GPU exp2 can round 2^-126 down to a denormal
        internal const float k_MinFixedExposure = -125f;
        internal const float k_MaxFixedExposure = 125f;

        /// <summary>
        /// An exposure value for Cameras in this Volume, in EV units, clamped to the range [-125, 125].
        /// In <see cref="Mode.Automatic"/>, the exposure starts from this value, and reflection probes are captured with it.
        /// </summary>
        [Tooltip("An exposure value for Cameras in this Volume, in EV units.")]
        public FloatParameter fixedExposure = new(0f);

        /// <summary>
        /// Sets the compensation that automatic exposure applies to the exposure value it calculates, in EV units.
        /// Positive values make the image brighter.
        /// This parameter is used only when <see cref="Mode.Automatic"/> is set.
        /// </summary>
        [Tooltip("Sets the compensation that the Camera applies to the calculated exposure value.")]
        public FloatParameter compensation = new(0f);

        /// <summary>
        /// Sets the minimum value that automatic exposure can set the Scene exposure to, in EV units.
        /// This parameter is used only when <see cref="Mode.Automatic"/> is set.
        /// </summary>
        [Tooltip("Sets the minimum value that the Scene exposure can be set to.")]
        public FloatParameter limitMin = new(-1f);

        /// <summary>
        /// Sets the maximum value that automatic exposure can set the Scene exposure to, in EV units.
        /// This parameter is used only when <see cref="Mode.Automatic"/> is set.
        /// </summary>
        [Tooltip("Sets the maximum value that the Scene exposure can be set to.")]
        public FloatParameter limitMax = new(14f);

        /// <summary>
        /// Specifies how automatic exposure weights the pixels of the frame when it measures the luminance.
        /// This parameter is used only when <see cref="Mode.Automatic"/> is set.
        /// </summary>
        /// <seealso cref="MeteringMode"/>
        [Tooltip("Specifies how the Camera weights the pixels of the frame when it measures the luminance.")]
        public EnumParameter<MeteringMode> meteringMode = new(MeteringMode.CenterWeighted);

        /// <summary>
        /// Specifies the method that automatic exposure uses to change the exposure when the Camera moves from dark to light and vice versa.
        /// This parameter is used only when <see cref="Mode.Automatic"/> is set.
        /// </summary>
        /// <seealso cref="AdaptationMode"/>
        [Tooltip("Specifies the method that the Camera uses to change the exposure when it moves from dark to light and vice versa. Progressive adaptation in the Scene view requires Always Refresh.")]
        public EnumParameter<AdaptationMode> adaptationMode = new(AdaptationMode.Progressive);

        /// <summary>
        /// Sets the speed at which the exposure changes when the Camera moves from a dark area to a bright area.
        /// This parameter is used only when <see cref="AdaptationMode.Progressive"/> is set.
        /// </summary>
        [Tooltip("Sets the speed at which the exposure changes when the Camera moves from a dark area to a bright area.")]
        public MinFloatParameter adaptationSpeedDarkToLight = new(3f, 0.001f);

        /// <summary>
        /// Sets the speed at which the exposure changes when the Camera moves from a bright area to a dark area.
        /// This parameter is used only when <see cref="AdaptationMode.Progressive"/> is set.
        /// </summary>
        [Tooltip("Sets the speed at which the exposure changes when the Camera moves from a bright area to a dark area.")]
        public MinFloatParameter adaptationSpeedLightToDark = new(1f, 0.001f);

        // Off-by-pi migration.
        // Off-by-pi darkens by 1/PI, so we need a 2^(-EV) = PI brightening => EV = -log2(PI).
        internal static readonly float k_OffByPiCompensationEV = -Mathf.Log(Mathf.PI, 2f); // aprox -1.6515

        enum Version
        {
            Initial = 0,
            OffByPi = 1,

            Count
        }

        [SerializeField] Version m_Version = Version.Count;
        // This piece of code is needed because some objects could have been created before existence of Version enum
        /// <summary>OnBeforeSerialize needed to handle migration before the versioning system was in place.</summary>
        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
            if (m_Version == Version.Count) // serializing a newly created object
                m_Version = Version.Count - 1; // mark as up to date
        }

        /// <summary>OnAfterDeserialize needed to handle migration before the versioning system was in place.</summary>
        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            if (m_Version == Version.Count) // deserializing and object without version
                m_Version = Version.Initial; // reset to run the migration

            if (m_Version < Version.OffByPi)
            {
                fixedExposure.value += k_OffByPiCompensationEV;
                m_Version = Version.OffByPi;
            }
        }

        internal float GetClampedFixedExposure()
        {
            return SanitizeFixedExposure(fixedExposure.value, 0f);
        }

        // Mathf.Clamp lets NaN through, so it's replaced explicitly.
        internal static float SanitizeFixedExposure(float value, float fallback)
        {
            if (float.IsNaN(value))
                return fallback;
            return Mathf.Clamp(value, k_MinFixedExposure, k_MaxFixedExposure);
        }

        internal float GetClampedLimitMin()
        {
            return Mathf.Clamp(limitMin.value, k_MinFixedExposure, k_MaxFixedExposure);
        }

        internal float GetClampedLimitMax()
        {
            return Mathf.Clamp(limitMax.value, k_MinFixedExposure, k_MaxFixedExposure);
        }
    }
}
