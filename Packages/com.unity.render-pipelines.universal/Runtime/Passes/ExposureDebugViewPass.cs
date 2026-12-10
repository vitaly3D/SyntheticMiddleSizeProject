using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.Universal.Internal
{
    // Exposure settings that the readout shows, from the exposure state of the camera that exposes the stack.
    internal struct ExposureDebugInfo
    {
        internal bool useExposure;
        internal ExposureVolume.Mode mode;
        internal AutomaticExposurePass.InactiveReason inactiveReason;
        internal float fixedExposure;
        internal float compensation;
        internal float limitMin;
        internal float limitMax;

        internal bool isAutomatic => inactiveReason == AutomaticExposurePass.InactiveReason.None;

        internal static ExposureDebugInfo Capture(in CameraExposureState exposure)
        {
            return new ExposureDebugInfo
            {
                useExposure = exposure.useExposure,
                mode = exposure.mode,
                inactiveReason = exposure.inactiveReason,
                fixedExposure = exposure.fixedExposure,
                compensation = exposure.compensation,
                limitMin = exposure.limitMin,
                limitMax = exposure.limitMax,
            };
        }

        // Why the exposure is not measured, or an empty string when it is.
        internal string GetStatus()
        {
            switch (inactiveReason)
            {
                case AutomaticExposurePass.InactiveReason.None:
                    return string.Empty;
                case AutomaticExposurePass.InactiveReason.ExposureDisabled:
                    return "Exposure is disabled in the URP Global Settings.";
                case AutomaticExposurePass.InactiveReason.FixedMode:
                    return "The Exposure override uses Fixed mode, so the exposure is not measured.";
                case AutomaticExposurePass.InactiveReason.OverlayCamera:
                    return "Overlay cameras use the exposure of their base camera.";
                case AutomaticExposurePass.InactiveReason.UnsupportedRenderer:
                    return "The renderer of the Camera does not apply exposure.";
                case AutomaticExposurePass.InactiveReason.MissingComputeShader:
                    return "Automatic exposure uses the Start Exposure because its compute shader is missing from the URP Global Settings.";
                case AutomaticExposurePass.InactiveReason.MissingFragmentShader:
                    return "Automatic exposure uses the Start Exposure because its fragment shader is missing from the URP Global Settings.";
                default:
                    return "Automatic exposure uses the Start Exposure because " + AutomaticExposurePass.GetInactiveReasonMessage(inactiveReason);
            }
        }

        // Reasons that need the user to change something are warnings, the others are information.
        internal bool isStatusWarning =>
            inactiveReason != AutomaticExposurePass.InactiveReason.None &&
            inactiveReason != AutomaticExposurePass.InactiveReason.FixedMode &&
            inactiveReason != AutomaticExposurePass.InactiveReason.ExposureDisabled &&
            inactiveReason != AutomaticExposurePass.InactiveReason.OverlayCamera &&
            inactiveReason != AutomaticExposurePass.InactiveReason.UnsupportedRenderer;
    }

    // Draws the exposure readout over the output of the last camera of a stack.
    internal class ExposureDebugViewPass
    {
        // Keep in sync with ExposureDebugView.shader.
        const int k_MaxRows = 10;
        const int k_MaxColumns = 48;
        const int k_VectorsPerRow = k_MaxColumns / 12;
        const int k_NumberWidth = 6;
        const int k_PanelMargin = 8;
        const int k_RowAlways = 0;
        const int k_RowIfAdapting = 1;
        const int k_RowIfClamped = 2;
        const int k_RowIfConverged = 3;
        const int k_ColorDefault = 0;
        const int k_ColorWarning = 1;
        const int k_ColorDim = 2;
        const int k_LabelWidth = 16;
        const float k_ConvergedThreshold = 0.05f;

        internal const int k_CurrentValue = 0;
        internal const int k_MeasuredValue = 1;
        internal const int k_TargetValue = 2;

        static readonly int k_DebugFontID = Shader.PropertyToID("_DebugFont");
        static readonly int k_ExposureTextureID = Shader.PropertyToID("_ExposureDebugExposure");
        static readonly int k_DebugDataTextureID = Shader.PropertyToID("_ExposureDebugData");
        static readonly int k_TextID = Shader.PropertyToID("_ExposureDebugText");
        static readonly int k_RowsID = Shader.PropertyToID("_ExposureDebugRows");
        static readonly int k_ParamsID = Shader.PropertyToID("_ExposureDebugParams");
        static readonly int k_LayoutID = Shader.PropertyToID("_ExposureDebugLayout");
        static readonly int k_LimitsID = Shader.PropertyToID("_ExposureDebugLimits");

        readonly Material m_Material;
        readonly Texture2D m_FontTexture;
        readonly ProfilingSampler m_ProfilingSampler = new ProfilingSampler("Exposure Readout");

        readonly List<ExposureDebugTextRow> m_Rows = new List<ExposureDebugTextRow>(k_MaxRows);

        class PassData
        {
            internal Material material;
            internal Texture2D fontTexture;
            internal TextureHandle destination;
            internal TextureHandle exposure;
            internal TextureHandle debugData;
            internal Vector4[] text = new Vector4[k_MaxRows * k_VectorsPerRow];
            internal Vector4[] rows = new Vector4[k_MaxRows];
            internal int rowCount;
            internal Rect viewport;
            internal bool setViewport;
            internal bool hasMeasurement;
            internal Vector4 limits;
            internal bool isHDROutputActive;
            internal ColorGamut hdrDisplayColorGamut;
            internal Vector4 hdrOutputLuminanceParams;
        }

        internal struct ExposureDebugTextRow
        {
            internal string text;
            internal int condition;
            internal int color;
        }

        internal ExposureDebugViewPass(Material material, Texture2D fontTexture)
        {
            m_Material = material;
            m_FontTexture = fontTexture;
        }

        // Character that stands for one column of a value the shader prints, see GetNumberCharacter in the shader.
        static string ValuePlaceholder(int valueIndex)
        {
            var placeholder = new char[k_NumberWidth];
            for (int i = 0; i < k_NumberWidth; i++)
                placeholder[i] = (char)(1 + valueIndex * k_NumberWidth + i);
            return new string(placeholder);
        }

        static string Label(string label) => label.PadRight(k_LabelWidth);

        // EV with one decimal. Values that round to zero print without a minus sign.
        internal static string FormatEV(float value)
        {
            float rounded = Mathf.Round(value * 10f) / 10f;
            return (rounded == 0f ? 0f : rounded).ToString("0.0", CultureInfo.InvariantCulture);
        }

        static string FormatEVColumn(float value) => FormatEV(value).PadLeft(k_NumberWidth);

        internal static void BuildRows(in ExposureDebugInfo info, bool hasExposure, bool hasMeasurement, List<ExposureDebugTextRow> rows)
        {
            rows.Clear();

            string modeName = !info.useExposure ? "Off" : info.mode.ToString();
            if (info.useExposure && info.mode == ExposureVolume.Mode.Automatic && !info.isAutomatic)
                modeName += " (inactive)";
            rows.Add(new ExposureDebugTextRow { text = Label("Exposure") + modeName });

            if (hasExposure)
                rows.Add(new ExposureDebugTextRow { text = Label("EV100") + ValuePlaceholder(k_CurrentValue) });

            if (info.isAutomatic)
            {
                if (hasMeasurement)
                {
                    rows.Add(new ExposureDebugTextRow { text = Label("Measured EV100") + ValuePlaceholder(k_MeasuredValue) });
                    rows.Add(new ExposureDebugTextRow { text = Label("Target EV100") + ValuePlaceholder(k_TargetValue) });
                }
                rows.Add(new ExposureDebugTextRow { text = Label("Compensation") + FormatEVColumn(info.compensation) });
                rows.Add(new ExposureDebugTextRow { text = Label("Limits") + FormatEVColumn(info.limitMin) + " .." + FormatEVColumn(info.limitMax) });

                if (hasMeasurement)
                {
                    rows.Add(new ExposureDebugTextRow { text = "Adapting", condition = k_RowIfAdapting });
                    rows.Add(new ExposureDebugTextRow { text = "Clamped by the limits", condition = k_RowIfClamped, color = k_ColorWarning });
                    rows.Add(new ExposureDebugTextRow { text = "Converged", condition = k_RowIfConverged, color = k_ColorDim });
                }
                else
                {
                    rows.Add(new ExposureDebugTextRow { text = "Waiting for the first measurement", color = k_ColorDim });
                }
            }

            AddWrapped(info.GetStatus(), info.isStatusWarning ? k_ColorWarning : k_ColorDim, rows);
        }

        static void AddWrapped(string text, int color, List<ExposureDebugTextRow> rows)
        {
            int start = 0;
            while (start < text.Length && rows.Count < k_MaxRows)
            {
                int length = Mathf.Min(k_MaxColumns, text.Length - start);
                if (start + length < text.Length)
                {
                    int lastSpace = text.LastIndexOf(' ', start + length, length);
                    if (lastSpace > start)
                        length = lastSpace - start;
                }

                rows.Add(new ExposureDebugTextRow { text = text.Substring(start, length), color = color });
                start += length;
                while (start < text.Length && text[start] == ' ')
                    start++;
            }
        }

        static void PackRows(List<ExposureDebugTextRow> rows, PassData passData)
        {
            Array.Clear(passData.text, 0, passData.text.Length);
            Array.Clear(passData.rows, 0, passData.rows.Length);
            passData.rowCount = Mathf.Min(rows.Count, k_MaxRows);

            for (int row = 0; row < passData.rowCount; row++)
            {
                string text = rows[row].text;
                int length = Mathf.Min(text.Length, k_MaxColumns);
                for (int column = 0; column < length; column++)
                {
                    int character = Mathf.Min(text[column], 127);
                    int floatIndex = column / 3;
                    ref var vector = ref passData.text[row * k_VectorsPerRow + floatIndex / 4];
                    vector[floatIndex % 4] += character << (7 * (column % 3));
                }

                passData.rows[row] = new Vector4(rows[row].condition, rows[row].color, 0f, 0f);
            }
        }

        internal void Render(RenderGraph renderGraph, UniversalCameraData cameraData, UniversalResourceData resourceData, TextureHandle destination)
        {
            if (m_Material == null || m_FontTexture == null || !destination.IsValid())
                return;

            var exposure = cameraData.exposure;
            var exposureHistory = exposure.history;
            var info = ExposureDebugInfo.Capture(exposure);
            bool hasExposure = resourceData.exposureMultiplier.IsValid();
            bool hasMeasurement = info.isAutomatic && exposureHistory != null && exposureHistory.debugDataFrame == exposure.frameIndex;

            var debugData = hasMeasurement ? renderGraph.ImportTexture(exposureHistory.GetDebugDataTexture()) : TextureHandle.nullHandle;

            BuildRows(info, hasExposure, hasMeasurement, m_Rows);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Exposure Readout", out var passData, m_ProfilingSampler))
            {
                passData.material = m_Material;
                passData.fontTexture = m_FontTexture;
                passData.destination = destination;
                builder.SetRenderAttachment(destination, 0, AccessFlags.ReadWrite);

                passData.exposure = hasExposure ? resourceData.exposureMultiplier : TextureHandle.nullHandle;
                if (hasExposure)
                    builder.UseTexture(passData.exposure);

                passData.hasMeasurement = hasMeasurement;
                passData.debugData = debugData;
                if (hasMeasurement)
                    builder.UseTexture(passData.debugData);

                PackRows(m_Rows, passData);

                // The panel sits at the top left of the camera viewport. XR draws over the whole eye texture.
                passData.setViewport = !cameraData.xr.enabled;
                passData.viewport = cameraData.xr.enabled
                    ? new Rect(0, 0, cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height)
                    : cameraData.pixelRect;
                passData.limits = new Vector4(info.limitMin, info.limitMax, k_ConvergedThreshold, 0f);

                // The final pass has already encoded the destination for an HDR display.
                // The display is queried only then, because querying it without HDR output throws.
                passData.isHDROutputActive = cameraData.isHDROutputActive;
                if (passData.isHDROutputActive)
                {
                    passData.hdrDisplayColorGamut = cameraData.hdrDisplayColorGamut;
                    passData.hdrOutputLuminanceParams = HDRDebugViewPass.GetLuminanceParameters(cameraData);
                }

                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) =>
                {
                    var material = data.material;
                    material.SetTexture(k_DebugFontID, data.fontTexture);
                    if (data.exposure.IsValid())
                        material.SetTexture(k_ExposureTextureID, data.exposure);
                    if (data.debugData.IsValid())
                        material.SetTexture(k_DebugDataTextureID, data.debugData);
                    material.SetVectorArray(k_TextID, data.text);
                    material.SetVectorArray(k_RowsID, data.rows);

                    bool isYFlipped = RenderingUtils.IsHandleYFlipped(context, in data.destination);
                    material.SetVector(k_ParamsID, new Vector4(data.rowCount, isYFlipped ? 1f : 0f, data.exposure.IsValid() ? 1f : 0f, data.hasMeasurement ? 1f : 0f));
                    material.SetVector(k_LayoutID, new Vector4(data.viewport.width, data.viewport.height, k_PanelMargin, k_PanelMargin));
                    if (data.setViewport)
                        context.cmd.SetViewport(data.viewport);
                    material.SetVector(k_LimitsID, new Vector4(data.limits.x, data.limits.y, data.limits.z, 0f));
                    if (data.isHDROutputActive)
                    {
                        HDROutputUtils.ConfigureHDROutput(material, data.hdrDisplayColorGamut, HDROutputUtils.Operation.ColorEncoding);
                        material.SetVector(ShaderPropertyId.hdrOutputLuminanceParams, data.hdrOutputLuminanceParams);
                    }
                    else
                    {
                        HDROutputUtils.ConfigureHDROutput(material, HDROutputUtils.Operation.None);
                    }

                    Blitter.BlitTexture(context.cmd, new Vector4(1f, 1f, 0f, 0f), material, 0);
                });
            }
        }
    }
}
