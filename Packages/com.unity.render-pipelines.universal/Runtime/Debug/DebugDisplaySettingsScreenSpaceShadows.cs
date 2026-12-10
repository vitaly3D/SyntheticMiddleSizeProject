#if SCREEN_SPACE_CONTACT_SHADOWS
using System;
using NameAndTooltip = UnityEngine.Rendering.DebugUI.Widget.NameAndTooltip;

namespace UnityEngine.Rendering.Universal
{
    internal enum ScreenSpaceShadowsDebugViewMode
    {
        None,
        ScreenSpaceShadows,
        ContactShadows,
        ContactShadowOffset,
        ContactShadowOffsetDepth,
    }

    /// <summary>
    /// Screen Space Shadows related Rendering Debugger settings.
    /// </summary>
    [Serializable]
    internal class DebugDisplaySettingsScreenSpaceShadows : IDebugDisplaySettingsData, ISerializedDebugDisplaySettings
    {
        /// <summary>
        /// Current debug view, displayed as a fullscreen overlay when not None.
        /// </summary>
        public ScreenSpaceShadowsDebugViewMode viewMode { get; set; }

        internal static class Strings
        {
            public const string Status = "Contact Shadows Status";
            public static readonly NameAndTooltip ViewMode = new() { name = "View Mode", tooltip = "Which Screen Space Shadows debug visualization to display as an overlay. These views also work while the Screen Space Contact Shadows override is disabled, without changing the image." };
            public const string Legend = "Legend";
            const string k_OffsetFallback = " Shows the contact shadows instead when the offset passes did not run, for example when Offset Shadows is off in the URP Asset.";

            public static string LegendMessage(ScreenSpaceShadowsDebugViewMode viewMode) => viewMode switch
            {
                ScreenSpaceShadowsDebugViewMode.ScreenSpaceShadows =>
                    "What opaque shaders sample as the main light's screen space shadow: the shadow map with the contact shadows applied after Opacity " +
                    "and the distance fade. With Beyond Shadow Distance on and the override enabled, it also includes the shadow distance fade. " +
                    "White is lit, black is shadowed.",
                ScreenSpaceShadowsDebugViewMode.ContactShadows =>
                    "The contact shadows before Opacity and the distance fade. White is lit, black is a contact shadow. Receivers that the shadow map " +
                    "already shadows as dark as the light's Shadow Strength show white while Skip Shadowed Receivers, a setting available only from script, is on.",
                ScreenSpaceShadowsDebugViewMode.ContactShadowOffset =>
                    "The material offsets: red toward the camera, blue away, black none. Brightness rises from black to full over the Max Small Scale Offset; beyond it, " +
                    "red turns yellow and blue turns cyan over a further Max Large Scale Offset." + k_OffsetFallback,
                ScreenSpaceShadowsDebugViewMode.ContactShadowOffsetDepth =>
                    "How far the offsets moved the linear depth: gray brightens from black to white over the Max Small Scale Offset, then white turns orange over a further " +
                    "Max Large Scale Offset. Black is unchanged." + k_OffsetFallback,
                _ => "",
            };
            public static readonly NameAndTooltip MapSize = new() { name = "Map Size", tooltip = "The size of the debug overlay texture in the view." };
        }

        internal static class WidgetFactory
        {
            internal static DebugUI.Widget CreateStatus(DebugUI.MessageBox.Style style, bool running) => new DebugUI.MessageBox
            {
                displayName = Strings.Status,
                style = style,
                messageCallback = () => ScreenSpaceContactShadows.statusDescription,
                isHiddenCallback = () => ScreenSpaceContactShadows.isRunning != running,
            };

            internal static DebugUI.Widget CreateLegend(DebugDisplaySettingsScreenSpaceShadows data) => new DebugUI.MessageBox
            {
                displayName = Strings.Legend,
                style = DebugUI.MessageBox.Style.Info,
                messageCallback = () => Strings.LegendMessage(data.viewMode),
                isHiddenCallback = () => data.viewMode == ScreenSpaceShadowsDebugViewMode.None,
            };

            internal static DebugUI.Widget CreateViewMode(DebugDisplaySettingsScreenSpaceShadows data) => new DebugUI.EnumField
            {
                nameAndTooltip = Strings.ViewMode,
                autoEnum = typeof(ScreenSpaceShadowsDebugViewMode),
                getter = () => (int)data.viewMode,
                setter = value => data.viewMode = (ScreenSpaceShadowsDebugViewMode)value,
                getIndex = () => (int)data.viewMode,
                setIndex = value => data.viewMode = (ScreenSpaceShadowsDebugViewMode)value,
            };

            internal static DebugUI.Widget CreateMapSize(DebugDisplaySettingsScreenSpaceShadows data) => new DebugUI.IntField
            {
                nameAndTooltip = Strings.MapSize,
                getter = () => UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings.fullScreenDebugModeOutputSizeScreenPercent,
                setter = value => UniversalRenderPipelineDebugDisplaySettings.Instance.renderingSettings.fullScreenDebugModeOutputSizeScreenPercent = value,
                incStep = 10,
                incStepMult = 50,
                min = () => 0,
                max = () => 100,
                isHiddenCallback = () => data.viewMode == ScreenSpaceShadowsDebugViewMode.None,
            };
        }

        [DisplayInfo(name = "Screen Space Shadows", order = 6)]
        internal class SettingsPanel : DebugDisplaySettingsPanel<DebugDisplaySettingsScreenSpaceShadows>
        {
            public SettingsPanel(DebugDisplaySettingsScreenSpaceShadows data)
                : base(data)
            {
                AddWidget(WidgetFactory.CreateStatus(DebugUI.MessageBox.Style.Warning, false));
                AddWidget(WidgetFactory.CreateStatus(DebugUI.MessageBox.Style.Info, true));
                AddWidget(WidgetFactory.CreateViewMode(data));
                AddWidget(WidgetFactory.CreateLegend(data));
                AddWidget(WidgetFactory.CreateMapSize(data));
            }
        }

        /// <inheritdoc/>
        public bool AreAnySettingsActive => viewMode != ScreenSpaceShadowsDebugViewMode.None;

        /// <inheritdoc/>
        IDebugDisplaySettingsPanelDisposable IDebugDisplaySettingsData.CreatePanel()
        {
            return new SettingsPanel(this);
        }
    }
}
#endif
