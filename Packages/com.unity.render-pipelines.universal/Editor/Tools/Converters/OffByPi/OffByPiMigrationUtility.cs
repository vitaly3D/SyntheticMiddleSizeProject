using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityEditor.Rendering.Universal
{
    static class OffByPiMigrationUtility
    {
        public const string k_MigratedLabel = "OffByPiMigrated";

        public const string k_SkyboxCubemap    = "Skybox/Cubemap";    // [Gamma] _Exposure  -> gamma
        public const string k_SkyboxPanoramic  = "Skybox/Panoramic";  // [Gamma] _Exposure  -> gamma
        public const string k_SkyboxProcedural = "Skybox/Procedural"; //         _Exposure  -> linear
        public const string k_Skybox6Sided     = "Skybox/6 Sided";    // [Gamma] _Exposure  -> gamma

        public static float MigrateLinear(float value) => value / Mathf.PI;

        public static float MigrateGamma(float value) => MigrateGamma(value, PlayerSettings.colorSpace);

        internal static float MigrateGamma(float value, ColorSpace colorSpace)
            => colorSpace == ColorSpace.Linear ? MigrateAmbientIntensity(value) : value / Mathf.PI;

        public static float MigrateAmbientIntensity(float value)
            => Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(value) / Mathf.PI);

        public static bool TryGetSkyExposureMigrator(Shader shader, out Func<float, float> migrate)
        {
            migrate = null;
            if (shader == null)
                return false;

            switch (shader.name)
            {
                case k_SkyboxCubemap:
                case k_SkyboxPanoramic:
                case k_Skybox6Sided:
                    migrate = MigrateGamma;
                    return true;
                case k_SkyboxProcedural:
                    migrate = MigrateLinear;
                    return true;
                default:
                    return false;
            }
        }

        public static Color MigrateGammaColor(Color c) => MigrateGammaColor(c, PlayerSettings.colorSpace);

        internal static Color MigrateGammaColor(Color c, ColorSpace colorSpace)
        {
            if (colorSpace == ColorSpace.Linear)
                return MigrateAmbientColor(c);

            return new Color(c.r / Mathf.PI, c.g / Mathf.PI, c.b / Mathf.PI, c.a);
        }

        public static Color MigrateAmbientColor(Color c)
        {
            Color lin = c.linear;
            lin.r /= Mathf.PI;
            lin.g /= Mathf.PI;
            lin.b /= Mathf.PI;
            lin.a = c.a;
            return lin.gamma;
        }

        public static bool IsMigrated(UnityEngine.Object asset)
            => asset != null && Array.IndexOf(AssetDatabase.GetLabels(asset), k_MigratedLabel) >= 0;

        public static void MarkMigrated(UnityEngine.Object asset)
        {
            if (asset == null)
                return;

            var labels = new List<string>(AssetDatabase.GetLabels(asset));
            if (labels.Contains(k_MigratedLabel))
                return;

            labels.Add(k_MigratedLabel);
            AssetDatabase.SetLabels(asset, labels.ToArray());
        }
    }
}
