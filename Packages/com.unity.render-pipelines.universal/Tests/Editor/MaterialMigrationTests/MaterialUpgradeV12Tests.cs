using System.Collections.Generic;
using NUnit.Framework;
using Unity.Rendering.Universal;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering.Universal.Test.MaterialMigration
{
    class MaterialUpgradeV12Tests
    {
        const int k_UpgradeV12Index = 11;
        const float k_Tolerance = 1e-4f;
        const float k_NitsIntensity = 1000f;

        static readonly Color k_HDREmission = new Color(4f, 2f, 1f, 0.5f);
        static readonly Color k_LDREmission = new Color(1f, 0.5f, 0.25f, 1f);

        static readonly object[] k_ShadersWithEmission =
        {
            new object[] { "Universal Render Pipeline/Lit", ShaderUtils.ShaderID.Lit },
            new object[] { "Universal Render Pipeline/Complex Lit", ShaderUtils.ShaderID.ComplexLit },
            new object[] { "Universal Render Pipeline/Simple Lit", ShaderUtils.ShaderID.SimpleLit },
            new object[] { "Universal Render Pipeline/Particles/Lit", ShaderUtils.ShaderID.ParticlesLit },
            new object[] { "Universal Render Pipeline/Particles/Simple Lit", ShaderUtils.ShaderID.ParticlesSimpleLit },
        };

        static readonly object[] k_ShadersWithUnexposedEmission =
        {
            new object[] { "Universal Render Pipeline/Particles/Unlit", ShaderUtils.ShaderID.ParticlesUnlit },
        };

        static readonly object[] k_ShadersWithoutEmission =
        {
            new object[] { "Universal Render Pipeline/Unlit", ShaderUtils.ShaderID.Unlit },
            new object[] { "Universal Render Pipeline/Baked Lit", ShaderUtils.ShaderID.BakedLit },
        };

        Material m_Material;
        RenderPipelineAsset m_PreviousQualityPipeline;
        UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset m_TemporaryPipeline;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            Assert.AreEqual("UpgradeV12", MaterialPostprocessor.k_Upgraders[k_UpgradeV12Index].Method.Name,
                $"k_Upgraders[{k_UpgradeV12Index}] is not UpgradeV12, update k_UpgradeV12Index.");
        }

        // UpgradeV12 only runs when URP is active, and package verification projects have no pipeline assigned.
        [SetUp]
        public void SetUp()
        {
            if (GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset)
                return;

            m_PreviousQualityPipeline = QualitySettings.renderPipeline;
            m_TemporaryPipeline = UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset.Create();
            QualitySettings.renderPipeline = m_TemporaryPipeline;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Material != null)
                Object.DestroyImmediate(m_Material);

            if (m_TemporaryPipeline == null)
                return;

            QualitySettings.renderPipeline = m_PreviousQualityPipeline;
            foreach (var rendererData in m_TemporaryPipeline.rendererDataList)
            {
                Object.DestroyImmediate(rendererData);
            }
            Object.DestroyImmediate(m_TemporaryPipeline);
            m_TemporaryPipeline = null;
            m_PreviousQualityPipeline = null;
        }

        static void RunUpgradeV12(Material material, ShaderUtils.ShaderID shaderID)
        {
            MaterialPostprocessor.k_Upgraders[k_UpgradeV12Index](material, shaderID);
        }

        Material CreateMaterial(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            Assert.IsNotNull(shader, $"Shader '{shaderName}' not found.");
            m_Material = new Material(shader);
            return m_Material;
        }

        Material CreateHDRMaterial(string shaderName)
        {
            var material = CreateMaterial(shaderName);
            material.SetFloat(Property.UseEmissionIntensity, 0f);
            material.SetFloat(Property.EmissionIntensity, k_NitsIntensity);
            material.SetColor(Property.EmissionColor, k_HDREmission);
            return material;
        }

        static void AssertColorRGB(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, k_Tolerance * Mathf.Max(1f, expected.r));
            Assert.AreEqual(expected.g, actual.g, k_Tolerance * Mathf.Max(1f, expected.g));
            Assert.AreEqual(expected.b, actual.b, k_Tolerance * Mathf.Max(1f, expected.b));
        }

        static void AssertHDREmissionScaled(Material material)
        {
            var color = material.GetColor(Property.EmissionColor);
            AssertColorRGB(k_HDREmission / Mathf.PI, color);
            Assert.AreEqual(k_HDREmission.a, color.a, k_Tolerance, "Alpha must not be scaled.");
        }

        [TestCaseSource(nameof(k_ShadersWithoutEmission))]
        public void ShaderWithoutEmissionColor_IsSkippedWithoutErrors(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            var material = CreateMaterial(shaderName);
            Assert.IsFalse(material.HasProperty(Property.EmissionColor));

            RunUpgradeV12(material, shaderID);
        }

        [TestCaseSource(nameof(k_ShadersWithUnexposedEmission))]
        public void ShaderWithUnexposedEmission_IsNotScaled(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            var material = CreateHDRMaterial(shaderName);
            Assert.IsTrue(material.HasProperty(Property.EmissionColor));

            RunUpgradeV12(material, shaderID);

            var color = material.GetColor(Property.EmissionColor);
            AssertColorRGB(k_HDREmission, color);
            Assert.AreEqual(k_HDREmission.a, color.a, k_Tolerance);
            Assert.AreEqual(k_NitsIntensity, material.GetFloat(Property.EmissionIntensity), k_Tolerance * k_NitsIntensity);
        }

        [TestCaseSource(nameof(k_ShadersWithEmission))]
        public void HDRMode_ScalesEmissionColorByInvPi(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            var material = CreateHDRMaterial(shaderName);

            RunUpgradeV12(material, shaderID);

            AssertHDREmissionScaled(material);
            Assert.AreEqual(k_NitsIntensity / Mathf.PI, material.GetFloat(Property.EmissionIntensity), k_Tolerance * k_NitsIntensity);
        }

        [TestCaseSource(nameof(k_ShadersWithEmission))]
        public void IntensityMode_ScalesIntensityByInvPi_ForBothUnits(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            foreach (var unit in new[] { 0f, 1f })
            {
                var material = CreateMaterial(shaderName);
                material.SetFloat(Property.UseEmissionIntensity, 1f);
                material.SetFloat(Property.EmissionIntensityUnit, unit);
                material.SetColor(Property.EmissionColorLDR, k_LDREmission);
                material.SetFloat(Property.EmissionIntensity, k_NitsIntensity);
                material.SetColor(Property.EmissionColor, k_LDREmission.linear * k_NitsIntensity);

                RunUpgradeV12(material, shaderID);

                float expectedIntensity = k_NitsIntensity / Mathf.PI;
                float intensity = material.GetFloat(Property.EmissionIntensity);
                Assert.AreEqual(expectedIntensity, intensity, k_Tolerance * expectedIntensity, $"Unit {unit}");

                float expectedEv100 = LightUnitUtils.NitsToEv100(k_NitsIntensity) - Mathf.Log(Mathf.PI, 2f);
                Assert.AreEqual(expectedEv100, LightUnitUtils.NitsToEv100(intensity), k_Tolerance, $"Unit {unit}");

                AssertColorRGB(k_LDREmission.linear * intensity, material.GetColor(Property.EmissionColor));

                AssertColorRGB(k_LDREmission, material.GetColor(Property.EmissionColorLDR));
                Assert.AreEqual(unit, material.GetFloat(Property.EmissionIntensityUnit), $"Unit {unit}");

                Object.DestroyImmediate(material);
            }
        }

        [TestCaseSource(nameof(k_ShadersWithEmission))]
        public void BlackEmission_IntensityIsStillScaled(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            var material = CreateMaterial(shaderName);
            material.SetFloat(Property.UseEmissionIntensity, 0f);
            material.SetColor(Property.EmissionColor, Color.black);
            material.SetFloat(Property.EmissionIntensity, k_NitsIntensity);

            RunUpgradeV12(material, shaderID);

            AssertColorRGB(Color.black, material.GetColor(Property.EmissionColor));
            Assert.AreEqual(k_NitsIntensity / Mathf.PI, material.GetFloat(Property.EmissionIntensity), k_Tolerance * k_NitsIntensity);
        }

        [TestCaseSource(nameof(k_ShadersWithEmission))]
        public void BuiltInRenderPipeline_EmissionIsNotScaled(string shaderName, ShaderUtils.ShaderID shaderID)
        {
            var material = CreateHDRMaterial(shaderName);

            var previousDefaultPipeline = GraphicsSettings.defaultRenderPipeline;
            var previousQualityPipeline = QualitySettings.renderPipeline;
            try
            {
                GraphicsSettings.defaultRenderPipeline = null;
                QualitySettings.renderPipeline = null;

                RunUpgradeV12(material, shaderID);
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline = previousDefaultPipeline;
                QualitySettings.renderPipeline = previousQualityPipeline;
            }

            var color = material.GetColor(Property.EmissionColor);
            AssertColorRGB(k_HDREmission, color);
            Assert.AreEqual(k_HDREmission.a, color.a, k_Tolerance);
            Assert.AreEqual(k_NitsIntensity, material.GetFloat(Property.EmissionIntensity), k_Tolerance * k_NitsIntensity);
        }

        [Test]
        public void FindLatestAssetVersion_ReturnsTheHighestVersion_InAnyOrder()
        {
            var material = CreateMaterial("Universal Render Pipeline/Simple Lit");
            var older = ScriptableObject.CreateInstance<AssetVersion>();
            var latest = ScriptableObject.CreateInstance<AssetVersion>();
            try
            {
                older.version = k_UpgradeV12Index - 1;
                latest.version = MaterialPostprocessor.k_Upgraders.Length;

                Assert.AreSame(latest, MaterialPostprocessor.FindLatestAssetVersion(new Object[] { material, latest, older }));
                Assert.AreSame(latest, MaterialPostprocessor.FindLatestAssetVersion(new Object[] { older, material, latest }));
                Assert.IsNull(MaterialPostprocessor.FindLatestAssetVersion(new Object[] { material }));
            }
            finally
            {
                Object.DestroyImmediate(older);
                Object.DestroyImmediate(latest);
            }
        }

        const string k_TestFolder = "Assets/MaterialUpgradeV12Tests";
        const string k_TwoAssetVersionsPath = k_TestFolder + "/TwoAssetVersions.mat";

        // Saves a material that holds an older AssetVersion next to its own, then imports it again.
        static Material ImportMaterialWithAnOlderAssetVersion()
        {
            AssetDatabase.CreateFolder("Assets", "MaterialUpgradeV12Tests");
            var material = new Material(Shader.Find("Universal Render Pipeline/Simple Lit"));
            material.SetColor(Property.EmissionColor, k_HDREmission);
            // The import of a new material gives it the latest AssetVersion.
            AssetDatabase.CreateAsset(material, k_TwoAssetVersionsPath);

            var older = ScriptableObject.CreateInstance<AssetVersion>();
            older.version = k_UpgradeV12Index - 1;
            older.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector | HideFlags.NotEditable;
            AssetDatabase.AddObjectToAsset(older, k_TwoAssetVersionsPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(k_TwoAssetVersionsPath, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<Material>(k_TwoAssetVersionsPath);
        }

        [Test]
        public void MaterialWithAnOlderAssetVersion_IsNotUpgradedAgainOnImport()
        {
            try
            {
                var material = ImportMaterialWithAnOlderAssetVersion();
                AssertColorRGB(k_HDREmission, material.GetColor(Property.EmissionColor));
            }
            finally
            {
                AssetDatabase.DeleteAsset(k_TestFolder);
            }
        }

        [Test]
        public void MaterialWithAnOlderAssetVersion_IsSavedWithItsLatestAssetVersionOnly()
        {
            try
            {
                ImportMaterialWithAnOlderAssetVersion();
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(k_TwoAssetVersionsPath, ImportAssetOptions.ForceUpdate);

                var versions = new List<int>();
                foreach (var subAsset in AssetDatabase.LoadAllAssetsAtPath(k_TwoAssetVersionsPath))
                {
                    if (subAsset is AssetVersion assetVersion)
                        versions.Add(assetVersion.version);
                }
                CollectionAssert.AreEqual(new[] { MaterialPostprocessor.k_Upgraders.Length }, versions);
            }
            finally
            {
                AssetDatabase.DeleteAsset(k_TestFolder);
            }
        }
    }
}
