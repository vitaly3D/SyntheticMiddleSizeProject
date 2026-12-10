using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal
{
    [CustomEditor(typeof(DecalRendererFeature))]
    internal class DecalSettings : Editor, IOwningRendererDataConsumer
    {
        private struct Styles
        {
            public static GUIContent Technique = L10n.TextContent("Technique", "This option determines what method is used for rendering decals.", null, null);
            public static GUIContent MaxDrawDistance = L10n.TextContent("Max Draw Distance", "Maximum global draw distance of decals.", null, null);
            public static GUIContent UseRenderingLayers = L10n.TextContent("Use Rendering Layers", "When enabled, you can configure specific Decal Projectors to affect only specific objects. The number of Rendering Layers affects the performance.", null, null);
            public static GUIContent SurfaceData = L10n.TextContent("Surface Data", "Allows specifying which decals surface data should be blended with surfaces.", null, null);
            public static GUIContent NormalBlend = L10n.TextContent("Normal Blend", "Controls the quality of normal reconstruction. The higher the value the more accurate normal reconstruction and the cost on performance.", null, null);
            public static readonly string TileOnlyModeInfo = L10n.Tr("The renderer uses 'Tile-Only Mode', which requires the Screen Space On-tile technique.", null);
            public static readonly string UnsupportedAPIDecalsDisabledWarning = L10n.Tr("Screen Space On-tile needs depth as an input attachment (DX12/Vulkan only). On {0}, decals don't render while the renderer uses Tile-Only Mode.", null);
            public static readonly string UnsupportedAPIDepthTextureMessage = L10n.Tr("Screen Space On-tile needs depth as an input attachment (DX12/Vulkan only). On {0}, decals sample the depth texture instead, which leaves tile memory.", null);
            public static readonly string UnsupportedAPIMsaaDecalsDisabledWarning = L10n.Tr("With MSAA, a Deferred renderer that uses Tile-Only Mode falls back to the Forward rendering path, where Screen Space On-tile needs depth as an input attachment (DX12/Vulkan only). On {0}, decals don't render with MSAA.", null);
            public static readonly string MsaaDecalLayersInfo = L10n.Tr("With MSAA, a Deferred renderer that uses Tile-Only Mode falls back to the Forward rendering path, which ignores Rendering Layers.", null);
            public static readonly string OnTileDecalLayersWarning = L10n.Tr("Rendering Layers are not supported by Screen Space On-tile with the Forward rendering paths. To use Rendering Layers, use a Deferred rendering path, or a technique other than Screen Space On-tile.", null);
            public static readonly GUIContent OpenGlSupportWarning = L10n.TextContentWithIcon("Rendering Layers are not supported on OpenGL.", "This feature is incompatible with OpenGL. Disable 'Auto Graphics API' in Player Settings and remove OpenGL from the list.", MessageType.Warning, null);
        }

        private SerializedProperty m_Technique;
        private SerializedProperty m_MaxDrawDistance;
        private SerializedProperty m_DecalLayers;
        private SerializedProperty m_DBufferSettings;
        private SerializedProperty m_DBufferSurfaceData;
        private SerializedProperty m_ScreenSpaceSettings;
        private SerializedProperty m_ScreenSpaceNormalBlend;

        private bool m_IsInitialized = false;
        public ScriptableRendererData owningRendererData { get; set; }

        private void Init()
        {
            if (m_IsInitialized)
                return;
            SerializedProperty settings = serializedObject.FindProperty("m_Settings");
            m_Technique = settings.FindPropertyRelative("technique");
            m_MaxDrawDistance = settings.FindPropertyRelative("maxDrawDistance");
            m_DecalLayers = settings.FindPropertyRelative("decalLayers");
            m_DBufferSettings = settings.FindPropertyRelative("dBufferSettings");
            m_DBufferSurfaceData = m_DBufferSettings.FindPropertyRelative("surfaceData");
            m_ScreenSpaceSettings = settings.FindPropertyRelative("screenSpaceSettings");
            m_ScreenSpaceNormalBlend = m_ScreenSpaceSettings.FindPropertyRelative("normalBlend");
            m_IsInitialized = true;
        }

        public override void OnInspectorGUI()
        {
            Init();

            var gfxTypes = PlayerSettings.GetGraphicsAPIs(EditorUserBuildSettings.activeBuildTarget);

            var isGLDevice = false;
            foreach (var type in gfxTypes)
            {
                if (type == GraphicsDeviceType.OpenGLES3 || type == GraphicsDeviceType.OpenGLCore)
                    isGLDevice = true;
            }

            var isWebPlatform = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget) == BuildTargetGroup.WebGL;
            var rendererData = owningRendererData as UniversalRendererData;
            var tileOnlyMode = rendererData != null && rendererData.UsesTileOnlyMode(isWebPlatform);
            var deferred = rendererData != null && rendererData.usesDeferredLighting;
            // With MSAA, which can change at runtime, a Deferred renderer that uses Tile-Only Mode falls back to the Forward paths.
            var msaaForwardFallback = deferred && tileOnlyMode;
            DecalTechniqueOption technique;

            if (tileOnlyMode)
            {
                technique = DecalTechniqueOption.ScreenSpaceOnTile;
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.EnumPopup(Styles.Technique, technique);
                EditorGUILayout.HelpBox(Styles.TileOnlyModeInfo, MessageType.Info);
            }
            else
            {
                EditorGUILayout.PropertyField(m_Technique, Styles.Technique);
                technique = (DecalTechniqueOption)m_Technique.intValue;
            }

            if (technique == DecalTechniqueOption.DBuffer)
            {
                if (isGLDevice)
                {
                    EditorGUILayout.HelpBox("DBuffer technique is not supported on OpenGL. Decals will not be rendered.", MessageType.Error);
                    EditorGUILayout.Space();
                }

                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(m_DBufferSurfaceData, Styles.SurfaceData);
                EditorGUI.indentLevel--;
            }

            if (technique == DecalTechniqueOption.ScreenSpace)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(m_ScreenSpaceNormalBlend, Styles.NormalBlend);
                EditorGUI.indentLevel--;
            }

            if (technique == DecalTechniqueOption.ScreenSpaceOnTile)
            {
                EditorGUI.indentLevel++;
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.EnumPopup(Styles.NormalBlend, DecalNormalBlend.Low);
                EditorGUI.indentLevel--;

                // The GBuffer technique used with the Deferred rendering paths doesn't need depth as an input attachment.
                if ((!deferred || msaaForwardFallback) && !ValidateGraphicsApisForDepthInputAttachment(gfxTypes, out var unsupportedGraphicsApis, out var noneSupported))
                {
                    string message;
                    if (msaaForwardFallback)
                        message = Styles.UnsupportedAPIMsaaDecalsDisabledWarning;
                    else if (tileOnlyMode)
                        message = Styles.UnsupportedAPIDecalsDisabledWarning;
                    else
                        message = Styles.UnsupportedAPIDepthTextureMessage;

                    // The depth texture fallback still renders decals, but without any supported graphics API, Screen Space On-tile only costs quality over Screen Space.
                    var messageType = tileOnlyMode || noneSupported ? MessageType.Warning : MessageType.Info;
                    EditorGUILayout.HelpBox(string.Format(message, unsupportedGraphicsApis), messageType);
                }
            }

            EditorGUILayout.PropertyField(m_MaxDrawDistance, Styles.MaxDrawDistance);

            // With the Deferred rendering paths, Screen Space On-tile uses the GBuffer technique, which supports Rendering Layers on-tile.
            var onTileForward = technique == DecalTechniqueOption.ScreenSpaceOnTile && !deferred;
            if (isGLDevice || onTileForward)
            {
                if (m_DecalLayers.boolValue)
                {
                    m_DecalLayers.boolValue = false;
                    serializedObject.ApplyModifiedProperties();
                }

                GUI.enabled = false;
            }

            EditorGUILayout.PropertyField(m_DecalLayers, Styles.UseRenderingLayers);

            if (isGLDevice || onTileForward)
            {
                GUI.enabled = true;
                if (isGLDevice)
                    EditorGUILayout.HelpBox(Styles.OpenGlSupportWarning);
                if (onTileForward)
                    EditorGUILayout.HelpBox(Styles.OnTileDecalLayersWarning, MessageType.Warning);
            }
            else if (msaaForwardFallback && m_DecalLayers.boolValue)
            {
                EditorGUILayout.HelpBox(Styles.MsaaDecalLayersInfo, MessageType.Info);
            }
        }

        static bool ValidateGraphicsApisForDepthInputAttachment(GraphicsDeviceType[] graphicsApis, out string unsupportedGraphicsApis, out bool noneSupported)
        {
            unsupportedGraphicsApis = null;
            noneSupported = graphicsApis.Length > 0;

            for (int apiIndex = 0; apiIndex < graphicsApis.Length; apiIndex++)
            {
                if (RenderingUtils.SupportsDepthInputAttachment(graphicsApis[apiIndex]))
                {
                    noneSupported = false;
                    continue;
                }

                if (unsupportedGraphicsApis != null)
                    unsupportedGraphicsApis += ", ";
                unsupportedGraphicsApis += graphicsApis[apiIndex];
            }

            return unsupportedGraphicsApis == null;
        }
    }
}
