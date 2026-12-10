using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal.Internal;
using NameAndTooltip = UnityEngine.Rendering.DebugUI.Widget.NameAndTooltip;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Lighting-related Rendering Debugger settings.
    /// </summary>
    [Serializable]
    public class DebugDisplaySettingsLighting : IDebugDisplaySettingsData, ISerializedDebugDisplaySettings
    {
        /// <summary>
        /// Current debug lighting mode.
        /// </summary>
        public DebugLightingMode lightingDebugMode { get; set; }

        /// <summary>
        /// Current debug lighting feature flags mask that allows selective disabling individual lighting components.
        /// </summary>
        public DebugLightingFeatureFlags lightingFeatureFlags { get; set; }

        /// <summary>
        /// Current HDR debug mode.
        /// </summary>
        public HDRDebugMode hdrDebugMode { get; set; }

        // The Game view wins over the Scene view, so the status does not alternate between them.
        const float k_GameViewStatusPriorityTime = 0.5f;

        bool m_ShowExposureReadout;
        ExposureDebugInfo m_ExposureStatus;
        bool m_HasExposureStatus;
        float m_LastGameViewStatusTime = float.NegativeInfinity;

        internal bool showExposureReadout
        {
            get => m_ShowExposureReadout;
            set
            {
                m_ShowExposureReadout = value;
                m_HasExposureStatus = false;
                m_LastGameViewStatusTime = float.NegativeInfinity;
            }
        }

        // Keeps the exposure state of a render that draws the readout, for the status in the panel.
        internal void ReportExposureStatus(CameraType cameraType, in ExposureDebugInfo info)
        {
            float time = Time.realtimeSinceStartup;
            if (cameraType == CameraType.Game)
                m_LastGameViewStatusTime = time;
            else if (time - m_LastGameViewStatusTime < k_GameViewStatusPriorityTime)
                return;

            m_ExposureStatus = info;
            m_HasExposureStatus = true;
        }

        static internal class Strings
        {
            public static readonly NameAndTooltip LightingDebugMode = new() { name = "Lighting Debug Mode", tooltip = "Use the drop-down to select which lighting and shadow debug information to overlay on the screen." };
            public static readonly NameAndTooltip LightingFeatures = new() { name = "Lighting Features", tooltip = "Filter and debug selected lighting features in the system." };
            public static readonly NameAndTooltip HDRDebugMode = new() { name = "HDR Debug Mode", tooltip = "Select which HDR brightness debug information to overlay on the screen." };
            public static readonly string Exposure = "Exposure";
            public static readonly NameAndTooltip ExposureShowReadout = new() { name = "Show Readout", tooltip = "Draw the exposure values over the camera output." };
            public static readonly NameAndTooltip ExposureStatus = new() { name = "Status", tooltip = "Why the readout or automatic exposure is not active, when it is not." };
        }

        internal static class WidgetFactory
        {
            internal static DebugUI.Widget CreateLightingDebugMode(DebugDisplaySettingsLighting data) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.LightingDebugMode,
                autoEnum = typeof(DebugLightingMode),
                getter = () => (int)data.lightingDebugMode,
                setter = (value) => data.lightingDebugMode = (DebugLightingMode)value,
                getIndex = () => (int)data.lightingDebugMode,
                setIndex = (value) => data.lightingDebugMode = (DebugLightingMode)value
            };

            internal static DebugUI.Widget CreateLightingFeatures(DebugDisplaySettingsLighting data) => new DebugUI.BitField
            {
                nameAndTooltip = Strings.LightingFeatures,
                getter = () => data.lightingFeatureFlags,
                setter = (value) => data.lightingFeatureFlags = (DebugLightingFeatureFlags)value,
                enumType = typeof(DebugLightingFeatureFlags),
            };

            internal static DebugUI.Widget CreateHDRDebugMode(DebugDisplaySettingsLighting data) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.HDRDebugMode,
                autoEnum = typeof(HDRDebugMode),
                getter = () => (int)data.hdrDebugMode,
                setter = (value) => data.hdrDebugMode = (HDRDebugMode)value,
                getIndex = () => (int)data.hdrDebugMode,
                setIndex = (value) => data.hdrDebugMode = (HDRDebugMode)value
            };

            // A message box wraps long reasons. Its style is set when the box is created, so warnings and information have a box each.
            internal static DebugUI.Widget CreateExposureStatus(DebugDisplaySettingsLighting data) => new DebugUI.Container
            {
                children =
                {
                    CreateExposureStatusBox(data, DebugUI.MessageBox.Style.Warning),
                    CreateExposureStatusBox(data, DebugUI.MessageBox.Style.Info),
                },
            };

            static DebugUI.MessageBox CreateExposureStatusBox(DebugDisplaySettingsLighting data, DebugUI.MessageBox.Style style) => new DebugUI.MessageBox
            {
                nameAndTooltip = Strings.ExposureStatus,
                style = style,
                messageCallback = () => GetExposureStatus(data, out _),
                isHiddenCallback = () =>
                {
                    string status = GetExposureStatus(data, out bool isWarning);
                    return string.IsNullOrEmpty(status) || isWarning != (style == DebugUI.MessageBox.Style.Warning);
                },
            };

            static string GetExposureStatus(DebugDisplaySettingsLighting data, out bool isWarning)
            {
                isWarning = false;
                if (!data.showExposureReadout)
                    return string.Empty;

                var materialSettings = UniversalRenderPipelineDebugDisplaySettings.Instance.materialSettings;
                if (materialSettings.materialDebugMode != DebugMaterialMode.None ||
                    materialSettings.vertexAttributeDebugMode != DebugVertexAttributeMode.None ||
                    materialSettings.materialValidationMode != DebugMaterialValidationMode.None)
                    return "A Material debug mode is active, so the readout is not drawn.";

                if (!data.m_HasExposureStatus)
                    return string.Empty;

                isWarning = data.m_ExposureStatus.isStatusWarning;
                return data.m_ExposureStatus.GetStatus();
            }

            internal static DebugUI.Widget CreateExposureShowReadout(DebugDisplaySettingsLighting data) => new DebugUI.BoolField
            {
                nameAndTooltip = Strings.ExposureShowReadout,
                getter = () => data.showExposureReadout,
                setter = (value) => data.showExposureReadout = value,
            };
        }

        [DisplayInfo(name = "Lighting", order = 3)]
        [URPHelpURL("urp/features/rendering-debugger-reference", "lighting")]
        internal class SettingsPanel : DebugDisplaySettingsPanel<DebugDisplaySettingsLighting>
        {
            public SettingsPanel(DebugDisplaySettingsLighting data)
                : base(data)
            {
                AddWidget(new DebugUI.RuntimeDebugShadersMessageBox());

                AddWidget(new DebugUI.Foldout
                {
                    displayName = "Lighting Debug Modes",
                    opened = true,
                    children =
                    {
                        WidgetFactory.CreateLightingDebugMode(data),
                        WidgetFactory.CreateHDRDebugMode(data),
                        WidgetFactory.CreateLightingFeatures(data)
                    },
                    documentationUrl = typeof(DebugDisplaySettingsLighting).GetCustomAttribute<HelpURLAttribute>()?.URL
                });

                AddWidget(new DebugUI.Foldout
                {
                    displayName = Strings.Exposure,
                    opened = true,
                    children =
                    {
                        WidgetFactory.CreateExposureShowReadout(data),
                        WidgetFactory.CreateExposureStatus(data),
                    },
                });
            }
        }

        #region IDebugDisplaySettingsData

        // The exposure readout is left out, so turning it on keeps the shader variants and the camera color of the scene.
        /// <inheritdoc/>
        public bool AreAnySettingsActive => (lightingDebugMode != DebugLightingMode.None) || (lightingFeatureFlags != DebugLightingFeatureFlags.None) || (hdrDebugMode != HDRDebugMode.None);

        /// <inheritdoc/>
        public bool IsPostProcessingAllowed => (lightingDebugMode != DebugLightingMode.Reflections && lightingDebugMode != DebugLightingMode.ReflectionsWithSmoothness);

        /// <inheritdoc/>
        public bool IsLightingActive => true;

        /// <inheritdoc/>
        IDebugDisplaySettingsPanelDisposable IDebugDisplaySettingsData.CreatePanel()
        {
            return new SettingsPanel(this);
        }

        #endregion
    }
}
