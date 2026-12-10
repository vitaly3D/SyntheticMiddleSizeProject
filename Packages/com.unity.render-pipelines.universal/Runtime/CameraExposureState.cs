using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal
{
    // How a camera exposes this frame. The camera stack loop decides it once per camera, with the volume stack of the
    // camera, and the exposure passes, the renderer and the debug views only read it.
    internal readonly struct CameraExposureState
    {
        internal readonly bool useExposure;
        internal readonly ExposureVolume.Mode mode;
        internal readonly AutomaticExposurePass.InactiveReason inactiveReason;
        internal readonly bool usesFragmentPath;

        // The exposure history of a base camera that renders with exposure, or of the base camera whose automatic
        // exposure an overlay camera uses. Otherwise null.
        internal readonly ExposureHistory history;

        // True for an overlay camera that exposes with the state of its base camera.
        internal readonly bool usesBaseExposure;

        internal readonly float fixedExposure;
        internal readonly float compensation;
        internal readonly float limitMin;
        internal readonly float limitMax;
        internal readonly ExposureVolume.MeteringMode meteringMode;
        internal readonly float adaptationSpeedDarkToLight;
        internal readonly float adaptationSpeedLightToDark;
        internal readonly bool adaptProgressively;

        // True when a camera cut resets the histories of the camera this frame.
        internal readonly bool resetHistoryRequested;
        internal readonly float adaptationDeltaTime;
        internal readonly int frameIndex;

        internal bool isAutomatic => inactiveReason == AutomaticExposurePass.InactiveReason.None;

        // True when the camera measures its own exposure this frame.
        internal bool measuresExposure => isAutomatic && !usesBaseExposure;

        internal CameraExposureState(in CameraExposureState baseExposure)
        {
            this = baseExposure;
            usesBaseExposure = true;
        }

        internal CameraExposureState(UniversalCameraData cameraData, ExposureVolume exposureVolume, bool useExposure, ExposureHistory history)
        {
            this.useExposure = useExposure;
            mode = exposureVolume.mode.value;
            inactiveReason = AutomaticExposurePass.GetInactiveReason(cameraData, useExposure, mode);
            usesFragmentPath = cameraData.renderer is UniversalRenderer { automaticExposureUsesFragmentPath: true };
            this.history = history;
            usesBaseExposure = false;

            fixedExposure = exposureVolume.GetClampedFixedExposure();
            compensation = exposureVolume.compensation.value;
            limitMin = exposureVolume.GetClampedLimitMin();
            limitMax = exposureVolume.GetClampedLimitMax();
            meteringMode = exposureVolume.meteringMode.value;
            adaptationSpeedDarkToLight = exposureVolume.adaptationSpeedDarkToLight.value;
            adaptationSpeedLightToDark = exposureVolume.adaptationSpeedLightToDark.value;
            resetHistoryRequested = cameraData.resetHistoryRequested;

            // The exposure jumps to the measured value after a camera cut and where materials do not animate, such as
            // a Scene view without Always Refresh.
            adaptProgressively = exposureVolume.adaptationMode.value == ExposureVolume.AdaptationMode.Progressive &&
                !resetHistoryRequested && CoreUtils.AreAnimatedMaterialsEnabled(cameraData.camera);

            frameIndex = Time.frameCount;
            adaptationDeltaTime = history != null
                ? AutomaticExposurePass.GetAdaptationDeltaTime(Application.isPlaying, history.lastMeasuredFrame, frameIndex, Time.deltaTime)
                : 0f;
        }
    }
}
