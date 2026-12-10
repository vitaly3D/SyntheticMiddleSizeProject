#if UNITY_2022_2_OR_NEWER
using System;
#endif
using UnityEditor.Build;
using UnityEngine;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    internal static class UtpMessageBuilder
    {
        internal static ScreenSettingsMessage BuildScreenSettings()
        {
#if UNITY_2022_2_OR_NEWER
            // casting to int and rounding to ensure backwards compatibility with older package versions
            var screenRefreshRate = (int)Math.Round(Screen.currentResolution.refreshRateRatio.value);
#else
            var screenRefreshRate = Screen.currentResolution.refreshRate;
#endif

            return new ScreenSettingsMessage
            {
                ScreenSettings = new ScreenSettings
                {
                    ScreenWidth = Screen.currentResolution.width,
                    ScreenHeight = Screen.currentResolution.height,
                    ScreenRefreshRate = screenRefreshRate,
                    Fullscreen = Screen.fullScreen,
                },
            };
        }

        public static QualitySettingsMessage BuildQualitySettings()
        {
            return new QualitySettingsMessage
            {
                QualitySettings = new QualitySettings
                {
                    Vsync = UnityEngine.QualitySettings.vSyncCount,
                    AntiAliasing = UnityEngine.QualitySettings.antiAliasing,
                    ColorSpace = UnityEngine.QualitySettings.activeColorSpace.ToString(),
                    AnisotropicFiltering = UnityEngine.QualitySettings.anisotropicFiltering.ToString(),
                    BlendWeights = UnityEngine.QualitySettings.skinWeights.ToString(),
                },
            };
        }

        internal static PlayerSystemInfoMessage BuildPlayerSystemInfo()
        {
            var xrDevice = string.Empty;
            var XrModel = string.Empty;
#if ENABLE_XR
            xrDevice = UnityEngine.XR.XRSettings.loadedDeviceName;
            XrModel = UnityEngine.XR.XRDevice.model;
#endif

            return new PlayerSystemInfoMessage
            {
                PlayerSystemInfo = new PlayerSystemInfo
                {
                    OperatingSystem = SystemInfo.operatingSystem,
                    DeviceModel = SystemInfo.deviceModel,
                    DeviceName = SystemInfo.deviceName,
                    ProcessorType = SystemInfo.processorType,
                    ProcessorCount = SystemInfo.processorCount,
                    GraphicsDeviceName = SystemInfo.graphicsDeviceName,
                    SystemMemorySize = SystemInfo.systemMemorySize,
                    XrModel = XrModel,
                    XrDevice = xrDevice,
                },
            };
        }

        internal static PlayerSettingsMessage BuildPlayerSettings()
        {
            var scriptingBackend = string.Empty;
#if UNITY_2021_2_OR_NEWER
            scriptingBackend =
                UnityEditor.PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup)).ToString();
#else
            scriptingBackend = UnityEditor.PlayerSettings.GetScriptingBackend(EditorUserBuildSettings.selectedBuildTargetGroup).ToString();
#endif

#if UNITY_2023_1_OR_NEWER
            var meshDeformation = UnityEditor.PlayerSettings.meshDeformation.ToString();
#else
            var meshDeformation = UnityEditor.PlayerSettings.gpuSkinning ? "GPU" : "CPU";
#endif

            return new PlayerSettingsMessage
            {
                PlayerSettings = new PlayerSettings
                {
                    ScriptingBackend = scriptingBackend,
                    MeshDeformation = meshDeformation,
                    GpuSkinning = meshDeformation != "CPU",
                    GraphicsApi = string.Empty,
                    Batchmode = UnityEditorInternal.InternalEditorUtility.inBatchMode.ToString(),
                    StereoRenderingPath = UnityEditor.PlayerSettings.stereoRenderingPath.ToString(),
                    RenderThreadingMode = UnityEditor.PlayerSettings.graphicsJobs ? "GraphicsJobs" : UnityEditor.PlayerSettings.MTRendering ? "MultiThreaded" : "SingleThreaded",
                    AndroidTargetSdkVersion = UnityEditor.PlayerSettings.Android.targetSdkVersion.ToString(),
                    AndroidMinimumSdkVersion = UnityEditor.PlayerSettings.Android.minSdkVersion.ToString(),
                    GraphicsJobs = UnityEditor.PlayerSettings.graphicsJobs,
                    MtRendering = UnityEditor.PlayerSettings.MTRendering,
                },
            };
        }

        internal static BuildSettingsMessage BuildBuildSettings()
        {
            return new BuildSettingsMessage
            {
                BuildSettings = new BuildSettings
                {
                    Platform = Application.platform.ToString(),
                    BuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                    DevelopmentPlayer = EditorUserBuildSettings.development,
                    AndroidBuildSystem = EditorUserBuildSettings.androidBuildSystem.ToString(),
                },
            };
        }
    }
}
