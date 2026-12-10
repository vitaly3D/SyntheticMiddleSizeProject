#if VOLUMETRIC_FOG

using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal
{
    [CustomEditor(typeof(FogVolumeComponent))]
    sealed class FogEditor : VolumeComponentEditor
    {
        SerializedDataParameter m_VolumetricFogEnabled;
        SerializedDataParameter m_VolumetricFogDensityMode;
        SerializedDataParameter m_VolumetricFogDensity;
        SerializedDataParameter m_VolumetricFogDensityTexture;
        SerializedDataParameter m_VolumetricFogDensityTextureTiling;
        SerializedDataParameter m_VolumetricFogBaseHeight;
        SerializedDataParameter m_VolumetricFogMaximumHeight;
        SerializedDataParameter m_VolumetricFogAlbedo;
        SerializedDataParameter m_Anisotropy;
        SerializedDataParameter m_ScreenResolutionPercentage;
        SerializedDataParameter m_NumKnots;
        SerializedDataParameter m_NumDensitySamples;
        SerializedDataParameter m_NumMainShadowSamples;
        SerializedDataParameter m_NumLocalShadowSamples;
        SerializedDataParameter m_NumLocalCookieSamples;
        SerializedDataParameter m_LightFilter;
        SerializedDataParameter m_AmbientMultiplier;
        SerializedDataParameter m_MultipleScatteringIntensity;

        static readonly UnityEngine.GUIContent[] k_NumLocalSamplesLabels =
        {
            L10n.TextContent("Off", null, null, null),
            new UnityEngine.GUIContent("2"),
            new UnityEngine.GUIContent("4"),
            new UnityEngine.GUIContent("8"),
            new UnityEngine.GUIContent("16"),
        };
        static readonly int[] k_NumLocalSamplesValues = { 0, 2, 4, 8, 16 };

        public override void OnEnable()
        {
            var o = new PropertyFetcher<FogVolumeComponent>(serializedObject);

            m_VolumetricFogEnabled = Unpack(o.Find(x => x.volumetricFogEnabled));
            m_VolumetricFogDensityMode = Unpack(o.Find(x => x.volumetricFogDensityMode));
            m_VolumetricFogDensity = Unpack(o.Find(x => x.volumetricFogDensity));
            m_VolumetricFogDensityTexture = Unpack(o.Find(x => x.volumetricFogDensityTexture));
            m_VolumetricFogDensityTextureTiling = Unpack(o.Find(x => x.volumetricFogDensityTextureTiling));
            m_VolumetricFogBaseHeight = Unpack(o.Find(x => x.volumetricFogBaseHeight));
            m_VolumetricFogMaximumHeight = Unpack(o.Find(x => x.volumetricFogMaximumHeight));
            m_VolumetricFogAlbedo = Unpack(o.Find(x => x.volumetricFogAlbedo));
            m_Anisotropy = Unpack(o.Find(x => x.anisotropy));
            m_ScreenResolutionPercentage = Unpack(o.Find(x => x.screenResolutionPercentage));
            m_NumKnots = Unpack(o.Find(x => x.numKnots));
            m_NumDensitySamples = Unpack(o.Find(x => x.numDensitySamples));
            m_NumMainShadowSamples = Unpack(o.Find(x => x.numMainShadowSamples));
            m_NumLocalShadowSamples = Unpack(o.Find(x => x.numLocalShadowSamples));
            m_NumLocalCookieSamples = Unpack(o.Find(x => x.numLocalCookieSamples));
            m_LightFilter = Unpack(o.Find(x => x.lightFilter));
            m_AmbientMultiplier = Unpack(o.Find(x => x.ambientMultiplier));
            m_MultipleScatteringIntensity = Unpack(o.Find(x => x.multipleScatteringIntensity));
        }

        static UnityEngine.GUIContent Label(SerializedDataParameter property, string text)
            => L10n.TextContent(text, property.GetAttribute<UnityEngine.TooltipAttribute>()?.tooltip, null, null);

        public override void OnInspectorGUI()
        {
            using (new BoldLabelScope())
                PropertyField(m_VolumetricFogEnabled, Label(m_VolumetricFogEnabled, "Volumetric Fog"));

            using (new IndentLevelScope())
            {
                PropertyField(m_VolumetricFogDensityMode, Label(m_VolumetricFogDensityMode, "Density Mode"));
                var volumetricFogDensityMode = (VolumetricFogDensityMode)m_VolumetricFogDensityMode.value.intValue;
                using (new IndentLevelScope())
                {
                    PropertyField(m_VolumetricFogDensity, Label(m_VolumetricFogDensity, "Density"));
                    if (volumetricFogDensityMode == VolumetricFogDensityMode.Height || volumetricFogDensityMode == VolumetricFogDensityMode.Texture)
                    {
                        PropertyField(m_VolumetricFogBaseHeight, Label(m_VolumetricFogBaseHeight, "Base Height"));
                        PropertyField(m_VolumetricFogMaximumHeight, Label(m_VolumetricFogMaximumHeight, "Max Height"));
                    }
                    if (volumetricFogDensityMode == VolumetricFogDensityMode.Texture)
                    {
                        PropertyField(m_VolumetricFogDensityTexture, Label(m_VolumetricFogDensityTexture, "Density Texture"));
                        PropertyField(m_VolumetricFogDensityTextureTiling, Label(m_VolumetricFogDensityTextureTiling, "Tiling"));
                    }
                }
                PropertyField(m_VolumetricFogAlbedo, Label(m_VolumetricFogAlbedo, "Albedo"));
                PropertyField(m_Anisotropy);
                PropertyField(m_MultipleScatteringIntensity);
            }

            EditorGUILayout.Space();
            using (new IndentLevelScope())
            {
                var lightingRect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
                lightingRect.xMin += 10f;
                EditorGUI.LabelField(lightingRect, "Lighting", EditorStyles.boldLabel);
                PropertyField(m_LightFilter);
                PropertyField(m_AmbientMultiplier);
            }

            EditorGUILayout.Space();
            using (new IndentLevelScope())
            {
                var qualityRect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
                qualityRect.xMin += 10f;
                EditorGUI.LabelField(qualityRect, "Quality", EditorStyles.boldLabel);
                PropertyField(m_ScreenResolutionPercentage);
                PropertyField(m_NumKnots, Label(m_NumKnots, "Knots"));
                PropertyField(m_NumDensitySamples, Label(m_NumDensitySamples, "Density Samples"));
                PropertyField(m_NumMainShadowSamples, Label(m_NumMainShadowSamples, "Main Shadow Samples"));
                foreach (var (property, text) in new[] { (m_NumLocalShadowSamples, "Local Shadow Samples"), (m_NumLocalCookieSamples, "Local Cookie Samples") })
                {
                    var title = Label(property, text);
                    using (var scope = new OverridablePropertyScope(property, title, this))
                    {
                        if (scope.displayed)
                            property.value.intValue = EditorGUILayout.IntPopup(title, property.value.intValue, k_NumLocalSamplesLabels, k_NumLocalSamplesValues);
                    }
                }
            }

        }

        sealed class BoldLabelScope : UnityEngine.GUI.Scope
        {
            readonly UnityEngine.FontStyle m_PrevFontStyle;

            public BoldLabelScope()
            {
                m_PrevFontStyle = EditorStyles.label.fontStyle;
                EditorStyles.label.fontStyle = UnityEngine.FontStyle.Bold;
            }

            protected override void CloseScope()
            {
                EditorStyles.label.fontStyle = m_PrevFontStyle;
            }
        }
    }
}

#endif
