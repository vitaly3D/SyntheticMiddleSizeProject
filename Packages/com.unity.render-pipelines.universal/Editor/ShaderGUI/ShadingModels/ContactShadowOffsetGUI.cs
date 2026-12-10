#if SCREEN_SPACE_CONTACT_SHADOWS
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.ShaderGUI
{
    internal static class ContactShadowOffsetGUI
    {
        const string k_MapProperty = "_ContactShadowOffsetMap";
        const string k_SmallAmountProperty = "_ContactShadowOffsetSmallAmount";
        const string k_LargeAmountProperty = "_ContactShadowOffsetLargeAmount";
        const string k_CenterProperty = "_ContactShadowOffsetCenter";

        internal static class Styles
        {
            public static readonly GUIContent header = L10n.TextContent("Contact Shadow Offset",
                "Moves the depth that screen space contact shadows march against, so that surface detail casts contact shadows. Requires Offset Shadows under Contact Shadows in the Shadows section of the URP Asset, the Screen Space Shadows renderer feature, and an enabled Screen Space Contact Shadows volume override.", null, null);

            public static readonly GUIContent castOffsetShadowsText = L10n.TextContent("Cast Offset Shadows",
                "Adds this material's surface detail to contact shadows. When this is off, the material casts regular contact shadows only.", null, null);

            public static readonly GUIContent scaleText = L10n.TextContent("Scale",
                "Select Small Scale for fine detail, such as cracks, or Large Scale for large shapes on distant surfaces. Each scale keeps its own strength.", null, null);

            public static readonly GUIContent offsetText = L10n.TextContent("Offset",
                "Assign a height map and set how far it offsets the surface. Negative values invert the height map.", null, null);

            public static readonly GUIContent centerText = L10n.TextContent("Offset Center",
                "Sets the height map value that means flat. Use 0.5 for maps where mid-gray is flat, or 0 for maps where black is flat.", null, null);

            public static readonly string[] scaleNames = { L10n.Tr("Small Scale"), L10n.Tr("Large Scale") };

            static readonly string k_DisabledTooltip = L10n.Tr("This setting is unavailable because Cast Offset Shadows is off. Enable Cast Offset Shadows to use it.");
            public static readonly GUIContent scaleDisabledText = new GUIContent(scaleText.text, k_DisabledTooltip);
            public static readonly GUIContent offsetDisabledText = new GUIContent(offsetText.text, k_DisabledTooltip);
            public static readonly GUIContent centerDisabledText = new GUIContent(centerText.text, k_DisabledTooltip);

            public static readonly string offsetShadowsOffWarning = L10n.Tr("Contact shadow offsets have no effect because Offset Shadows is off in the active URP Asset. Enable it under Shadows > Contact Shadows.");
        }

        public struct ContactShadowOffsetProperties
        {
            public MaterialProperty enabled;
            public MaterialProperty scale;
            public MaterialProperty map;
            public MaterialProperty smallAmount;
            public MaterialProperty largeAmount;
            public MaterialProperty center;

            public ContactShadowOffsetProperties(MaterialProperty[] properties)
            {
                enabled = BaseShaderGUI.FindProperty(Property.ContactShadowOffset, properties, false);
                scale = BaseShaderGUI.FindProperty(Property.ContactShadowOffsetScaleMode, properties, false);
                map = BaseShaderGUI.FindProperty(k_MapProperty, properties, false);
                smallAmount = BaseShaderGUI.FindProperty(k_SmallAmountProperty, properties, false);
                largeAmount = BaseShaderGUI.FindProperty(k_LargeAmountProperty, properties, false);
                center = BaseShaderGUI.FindProperty(k_CenterProperty, properties, false);
            }

            public bool isValid => enabled != null && scale != null;

            public bool hasHeightMap => map != null && smallAmount != null && largeAmount != null && center != null;
        }

        public static void DoContactShadowOffsetArea(ContactShadowOffsetProperties properties, MaterialEditor materialEditor)
        {
            // Foldouts are registered once, so this still runs after a graph turns the offset off.
            if (!properties.isValid)
                return;

            bool transparent = IsTransparent((Material)materialEditor.target);
            using var transparentScope = new EditorGUI.DisabledScope(transparent);

            // Shader Graph declares both properties without drawer attributes, so draw them as a toggle and a popup
            // here.
            BaseShaderGUI.DrawFloatToggleProperty(Styles.castOffsetShadowsText, properties.enabled);
            bool disabled = properties.enabled.floatValue <= 0.5f;

            var urpAsset = UniversalRenderPipeline.asset;
            if (!disabled && !transparent && urpAsset != null && !urpAsset.contactShadowOffset)
                EditorGUILayout.HelpBox(Styles.offsetShadowsOffWarning, MessageType.Warning);

            using (new EditorGUI.DisabledScope(disabled))
            {
                materialEditor.PopupShaderProperty(properties.scale, disabled ? Styles.scaleDisabledText : Styles.scaleText, Styles.scaleNames);
                if (!properties.hasHeightMap)
                    return;

                // The same split as the shader, which treats a Scale above 0.5 as Large Scale.
                var amountProperty = properties.scale.floatValue > 0.5f ? properties.largeAmount : properties.smallAmount;
                materialEditor.TexturePropertySingleLine(disabled ? Styles.offsetDisabledText : Styles.offsetText, properties.map, amountProperty);
                materialEditor.ShaderProperty(properties.center, disabled ? Styles.centerDisabledText : Styles.centerText);
            }
        }

        public static void UpdatePassState(Material material)
        {
            if (!material.HasProperty(Property.ContactShadowOffset))
                return;

            // Without a height map the pass is skipped, even though the gray default map offsets surfaces when
            // Center is not 0.5. Shader Graph materials set the offset in the graph.
            bool enabled = material.GetFloat(Property.ContactShadowOffset) > 0.5f && (!material.HasProperty(k_MapProperty) || HasOffset(material))
                && !IsTransparent(material);
            material.SetShaderPassEnabled(ScreenSpaceContactShadows.k_OffsetPassName, enabled);
        }

        // Transparent materials are outside the opaque queue range that the offset pass draws.
        static bool IsTransparent(Material material) => material.renderQueue >= (int)RenderQueue.Transparent;

        static bool HasOffset(Material material)
        {
            if (material.GetTexture(k_MapProperty) == null)
                return false;

            bool largeScale = material.GetFloat(Property.ContactShadowOffsetScaleMode) > 0.5f;
            string amountProperty = largeScale ? k_LargeAmountProperty : k_SmallAmountProperty;
            return material.HasProperty(amountProperty) && material.GetFloat(amountProperty) != 0f;
        }
    }
}
#endif
