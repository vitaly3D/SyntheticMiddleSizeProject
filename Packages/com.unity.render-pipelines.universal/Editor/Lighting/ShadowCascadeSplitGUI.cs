using UnityEngine;

namespace UnityEditor.Rendering.Universal
{
    internal static class ShadowCascadeSplitGUI
    {
        const float k_SplitBias = 0.001f;

        internal static Vector4 SortSplits(Vector4 splits, int splitCount)
        {
            Debug.Assert(splitCount >= 0 && splitCount < 4);

            splits[splitCount] = 1f;
            for (int i = 0; i < splitCount; ++i)
                splits[i] = Mathf.Max(splits[i], i == 0 ? 0f : splits[i - 1] + k_SplitBias);
            for (int i = splitCount - 1; i >= 0; --i)
                splits[i] = Mathf.Min(splits[i], splits[i + 1] - k_SplitBias);

            return splits;
        }

        internal static float SplitScale(bool useMetric, float maxDistance)
        {
            return useMetric ? maxDistance : 100f;
        }

        internal static float SplitFromSliderValue(float scaledValue, Vector4 splits, int index, int splitCount, float scale)
        {
            float minimum = index == 0 ? 0f : splits[index - 1] + k_SplitBias;
            float maximum = index == splitCount - 1 ? 1f : splits[index + 1] - k_SplitBias;
            float invScale = scale == 0f ? 0f : 1f / scale;
            return Mathf.Clamp(scaledValue * invScale, minimum, maximum);
        }

        // The last cascade reads splits[splitCount], so the splits must come from SortSplits
        internal static float BorderScale(Vector4 splits, int index, bool useMetric, float maxDistance)
        {
            if (!useMetric)
                return 100f;

            float cascadeStart = index == 0 ? 0f : splits[index - 1];
            return (splits[index] - cascadeStart) * maxDistance;
        }

        internal static float BorderFromSliderValue(float scaledValue, float scale)
        {
            return scale == 0f ? 0f : scaledValue / scale;
        }

        internal static ShadowCascadeGUI.Cascade[] ToCascades(Vector4 splits, Vector4 borders, int cascadeCount, bool[] splitHandlesEnabled, bool[] borderHandlesEnabled)
        {
            var cascades = new ShadowCascadeGUI.Cascade[cascadeCount];
            int lastCascade = cascadeCount - 1;

            float previousSplit = 0f;
            for (int i = 0; i < cascadeCount; ++i)
            {
                float split = i == lastCascade ? 1f : splits[i];
                cascades[i] = new ShadowCascadeGUI.Cascade()
                {
                    size = split - previousSplit,
                    borderSize = borders[i],
                    cascadeHandleState = i == lastCascade ? ShadowCascadeGUI.HandleState.Hidden
                        : splitHandlesEnabled[i] ? ShadowCascadeGUI.HandleState.Enabled : ShadowCascadeGUI.HandleState.Disabled,
                    borderHandleState = borderHandlesEnabled[i] ? ShadowCascadeGUI.HandleState.Enabled : ShadowCascadeGUI.HandleState.Disabled,
                };
                previousSplit = split;
            }

            return cascades;
        }

        internal static void FromCascades(ShadowCascadeGUI.Cascade[] cascades, ref Vector4 splits, ref Vector4 borders)
        {
            int lastCascade = cascades.Length - 1;

            float split = 0f;
            for (int i = 0; i < lastCascade; ++i)
            {
                split += cascades[i].size;
                splits[i] = split;
            }

            for (int i = 0; i < cascades.Length; ++i)
                borders[i] = cascades[i].borderSize;
        }

        internal static bool SplitSlider(Rect rect, GUIContent label, ref Vector4 splits, int index, int splitCount, bool useMetric, float maxDistance)
        {
            float scale = SplitScale(useMetric, maxDistance);

            EditorGUI.BeginChangeCheck();
            float scaledValue = EditorGUI.Slider(rect, label, splits[index] * scale, 0f, scale);
            if (!EditorGUI.EndChangeCheck())
                return false;

            splits[index] = SplitFromSliderValue(scaledValue, splits, index, splitCount, scale);
            return true;
        }

        internal static bool BorderSlider(Rect rect, GUIContent label, ref float border, Vector4 splits, int index, bool useMetric, float maxDistance)
        {
            float scale = BorderScale(splits, index, useMetric, maxDistance);

            EditorGUI.BeginChangeCheck();
            float scaledValue = EditorGUI.Slider(rect, label, border * scale, 0f, scale);
            if (!EditorGUI.EndChangeCheck())
                return false;

            border = BorderFromSliderValue(scaledValue, scale);
            return true;
        }

        internal static bool DrawCascades(ref Vector4 splits, ref Vector4 borders, int cascadeCount, bool useMetric, float maxDistance, bool[] splitHandlesEnabled, bool[] borderHandlesEnabled)
        {
            var cascades = ToCascades(splits, borders, cascadeCount, splitHandlesEnabled, borderHandlesEnabled);

            EditorGUI.BeginChangeCheck();
            ShadowCascadeGUI.DrawCascades(ref cascades, useMetric, maxDistance);
            if (!EditorGUI.EndChangeCheck())
                return false;

            FromCascades(cascades, ref splits, ref borders);
            return true;
        }
    }
}
