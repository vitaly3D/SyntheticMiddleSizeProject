using System;
using System.Collections.Generic;
using System.Text;
using Unity.Properties;
using UnityEditor.Inspector.GraphicsSettingsInspectors;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEditor.Rendering.Universal
{
    [CustomEditor(typeof(ExposureVolume))]
    sealed class ExposureVolumeEditor : VolumeComponentEditor
    {
        static readonly GUIContent k_StartExposure = L10n.TextContent("Start Exposure", "The exposure value, in EV units, that the Camera uses until it has measured the scene. Reflection probes are also captured with it.", null, null);
        static readonly GUIContent k_AdaptationHeader = L10n.TextContent("Adaptation", null, null, null);
        static readonly GUIContent k_AdaptationMode = L10n.TextContent("Mode", null, null, null);
        static readonly GUIContent k_SpeedDarkToLight = L10n.TextContent("Speed Dark to Light", null, null, null);
        static readonly GUIContent k_SpeedLightToDark = L10n.TextContent("Speed Light to Dark", null, null, null);

        SerializedDataParameter m_Mode;
        SerializedDataParameter m_FixedExposureValue;
        SerializedDataParameter m_Compensation;
        SerializedDataParameter m_LimitMin;
        SerializedDataParameter m_LimitMax;
        SerializedDataParameter m_MeteringMode;
        SerializedDataParameter m_AdaptationMode;
        SerializedDataParameter m_AdaptationSpeedDarkToLight;
        SerializedDataParameter m_AdaptationSpeedLightToDark;
        private LightUnitSliderUIDrawer m_LightUnitSlider;

        int m_AutomaticSettingsHash;
        int m_RepaintsAfterChange;

        // Keeps the warning short when many cameras are inactive. The Fix button still fixes all of them.
        const int k_MaxListedCameras = 5;
        Camera[] m_CameraBuffer = Array.Empty<Camera>();
        readonly List<Camera> m_InactiveCameras = new();

        public override void OnEnable()
        {
            var o = new PropertyFetcher<ExposureVolume>(serializedObject);

            m_Mode = Unpack(o.Find(x => x.mode));
            m_FixedExposureValue = Unpack(o.Find(x => x.fixedExposure));
            m_Compensation = Unpack(o.Find(x => x.compensation));
            m_LimitMin = Unpack(o.Find(x => x.limitMin));
            m_LimitMax = Unpack(o.Find(x => x.limitMax));
            m_MeteringMode = Unpack(o.Find(x => x.meteringMode));
            m_AdaptationMode = Unpack(o.Find(x => x.adaptationMode));
            m_AdaptationSpeedDarkToLight = Unpack(o.Find(x => x.adaptationSpeedDarkToLight));
            m_AdaptationSpeedLightToDark = Unpack(o.Find(x => x.adaptationSpeedLightToDark));

            m_LightUnitSlider = new LightUnitSliderUIDrawer();
        }

        // Lists the enabled cameras that cannot measure their exposure, with a button that fixes them.
        // The engine keeps the list of enabled cameras, so it is read again on every repaint.
        void DrawInactiveCamerasWarning()
        {
            int cameraCount = Camera.allCamerasCount;
            if (m_CameraBuffer.Length < cameraCount)
                m_CameraBuffer = new Camera[cameraCount];
            Camera.GetAllCameras(m_CameraBuffer);

            m_InactiveCameras.Clear();
            var message = new StringBuilder("Automatic exposure is inactive on these Cameras, which use the Start Exposure instead:");
            for (int i = 0; i < cameraCount; i++)
            {
                var camera = m_CameraBuffer[i];
                if (camera == null || camera.cameraType != CameraType.Game)
                    continue;

                var reason = AutomaticExposurePass.GetInactiveReason(camera);
                if (reason != AutomaticExposurePass.InactiveReason.NoAdditionalCameraData && reason != AutomaticExposurePass.InactiveReason.CameraHdrDisabled)
                    continue;

                if (m_InactiveCameras.Count < k_MaxListedCameras)
                    message.Append($"\n• {camera.name}: {AutomaticExposurePass.GetInactiveReasonMessage(reason)}");
                m_InactiveCameras.Add(camera);
            }

            if (m_InactiveCameras.Count == 0)
                return;

            if (m_InactiveCameras.Count > k_MaxListedCameras)
                message.Append($"\n… and {m_InactiveCameras.Count - k_MaxListedCameras} more.");

            CoreEditorUtils.DrawFixMeBox(message.ToString(), MessageType.Warning, "Fix", FixInactiveCameras);
        }

        // Enables HDR and adds the Universal Additional Camera Data, which holds the exposure history.
        void FixInactiveCameras()
        {
            foreach (var camera in m_InactiveCameras)
            {
                if (camera == null)
                    continue;

                if (!camera.allowHDR)
                {
                    Undo.RecordObject(camera, "Enable Camera HDR");
                    camera.allowHDR = true;
                }

                if (!camera.TryGetComponent<UniversalAdditionalCameraData>(out _))
                    Undo.AddComponent<UniversalAdditionalCameraData>(camera.gameObject);
            }
        }

        public override void OnInspectorGUI()
        {
            if (!GraphicsSettings.TryGetRenderPipelineSettings<URPExposureSettings>(out var exposureSetting) || !exposureSetting.UseExposure)
            {
                var useExposureName = ObjectNames.NicifyVariableName(nameof(exposureSetting.UseExposure));
                var message = $"Exposure is currently disabled in the Project Settings, enable \"{useExposureName}\" to use this feature.";
                CoreEditorUtils.DrawFixMeBox(message, MessageType.Warning, "Open", () =>
                {
                    // Open the Graphics page in Project Settings and scroll to (and highlight) the UseExposure checkbox.
                    GraphicsSettingsInspectorUtility.OpenAndScrollTo<URPExposureSettings>(nameof(URPExposureSettings.UseExposure));
                });
            }

            PropertyField(m_Mode);

            if (m_Mode.value.intValue == (int)ExposureVolume.Mode.Fixed)
            {
                DoFixedExposureField(null);
                return;
            }

            var asset = UniversalRenderPipeline.asset;
            if (!AutomaticExposurePass.isSupported)
                EditorGUILayout.HelpBox("Automatic exposure needs to render to RG16F and RG32F textures, which this platform does not support. Cameras use the Start Exposure instead.", MessageType.Warning);
            else if (asset != null && !asset.supportsHDR)
                EditorGUILayout.HelpBox("Automatic exposure needs High Dynamic Range (HDR). Enable HDR in the active Render Pipeline Asset, otherwise Cameras use the Start Exposure instead.", MessageType.Warning);
            else
            {
                if (asset != null && HasTileOnlyRenderer(asset))
                    EditorGUILayout.HelpBox("Automatic exposure does not support Tile-Only Mode. Cameras that use a Tile-Only renderer of the active Render Pipeline Asset use the Start Exposure instead.", MessageType.Warning);

                DrawInactiveCamerasWarning();
            }

            PropertyField(m_MeteringMode);
            DoFixedExposureField(k_StartExposure);
            DoExposurePropertyField(m_LimitMin);
            DoExposurePropertyField(m_LimitMax);
            PropertyField(m_Compensation);

            EditorGUILayout.LabelField(k_AdaptationHeader, EditorStyles.miniLabel);
            PropertyField(m_AdaptationMode, k_AdaptationMode);
            if (m_AdaptationMode.value.intValue == (int)ExposureVolume.AdaptationMode.Progressive)
            {
                PropertyField(m_AdaptationSpeedDarkToLight, k_SpeedDarkToLight);
                PropertyField(m_AdaptationSpeedLightToDark, k_SpeedLightToDark);
            }

            RepaintSceneViewsAfterChange();
        }

        void DoFixedExposureField(GUIContent label)
        {
            float previousFixedExposure = m_FixedExposureValue.value.floatValue;
            EditorGUI.BeginChangeCheck();
            if (label == null)
                DoExposurePropertyField(m_FixedExposureValue);
            else
                DoExposurePropertyField(m_FixedExposureValue, label);
            if (EditorGUI.EndChangeCheck())
                m_FixedExposureValue.value.floatValue = ExposureVolume.SanitizeFixedExposure(m_FixedExposureValue.value.floatValue, previousFixedExposure);
        }

        void DoExposurePropertyField(SerializedDataParameter exposureProperty)
        {
            var tooltip = exposureProperty.GetAttribute<TooltipAttribute>()?.tooltip;
            DoExposurePropertyField(exposureProperty, L10n.TextContent(exposureProperty.displayName, tooltip, null, null));
        }

        void DoExposurePropertyField(SerializedDataParameter exposureProperty, GUIContent label)
        {
            using (var scope = new OverridablePropertyScope(exposureProperty, label, this))
            {
                if (!scope.displayed)
                    return;

                using (new EditorGUILayout.VerticalScope())
                {
                    EditorGUILayout.LabelField(scope.label);

                    var xOffset = EditorGUIUtility.labelWidth + 2;

                    var lineRect = EditorGUILayout.GetControlRect();
                    lineRect.x += xOffset;
                    lineRect.width -= xOffset;

                    var sliderRect = lineRect;
                    sliderRect.y -= EditorGUIUtility.singleLineHeight;
                    m_LightUnitSlider.SetSerializedObject(serializedObject);
                    m_LightUnitSlider.DrawExposureSlider(exposureProperty.value, sliderRect);

                    // Draw the numeric field below the slider
                    lineRect.x -= EditorGUIUtility.labelWidth + 2;
                    lineRect.y += EditorGUIUtility.standardVerticalSpacing;
                    lineRect.width += EditorGUIUtility.labelWidth + 2;
                    EditorGUI.PropertyField(lineRect, exposureProperty.value, EditorGUIUtility.TrTextContent(" ", (Texture)null, null));
                }
            }
        }

        // A change of the automatic exposure settings shows one render after it is measured, so the Scene view needs two repaints.
        void RepaintSceneViewsAfterChange()
        {
            int settingsHash = HashCode.Combine(
                m_LimitMin.value.floatValue,
                m_LimitMax.value.floatValue,
                m_Compensation.value.floatValue,
                m_MeteringMode.value.intValue,
                m_AdaptationMode.value.intValue);

            if (settingsHash != m_AutomaticSettingsHash)
                m_RepaintsAfterChange = 2;
            else
                m_RepaintsAfterChange = Mathf.Max(0, m_RepaintsAfterChange - 1);
            m_AutomaticSettingsHash = settingsHash;

            if (m_RepaintsAfterChange > 0)
                SceneView.RepaintAll();
        }

        static bool HasTileOnlyRenderer(UniversalRenderPipelineAsset asset)
        {
            foreach (var rendererData in asset.rendererDataList)
            {
                if (rendererData is UniversalRendererData { tileOnlyMode: true })
                    return true;
            }

            return false;
        }
    }
}
