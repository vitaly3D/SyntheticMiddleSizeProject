using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor.Rendering.Converter;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tools
{
    [TestFixture]
    [Category("Graphics Tools")]
    class OffByPiConvertersTests
    {
        const string k_Folder = "Assets/OffByPiConvertersTests";
        const string k_ScenePath = k_Folder + "/Scene.unity";
        const string k_OtherScenePath = k_Folder + "/OtherScene.unity";
        const float k_Tolerance = 1e-3f;

        static readonly Color k_Color = new Color(0.8f, 0.6f, 0.4f, 1f);

        [SetUp]
        public void SetUp()
        {
            if (AssetDatabase.IsValidFolder(k_Folder))
                AssetDatabase.DeleteAsset(k_Folder);
            AssetDatabase.CreateFolder("Assets", "OffByPiConvertersTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (Lightmapping.isRunning)
                Lightmapping.Cancel();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(k_Folder);
        }

        static void CreateScene(string path, Action setup)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = k_Color;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.fog = false;
            setup?.Invoke();
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path), $"Could not save {path}.");
        }

        static RenderPipelineConverterAssetItem ItemFor(string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            Assert.IsNotNull(asset, $"No asset at {path}.");
            return new RenderPipelineConverterAssetItem(GlobalObjectId.GetGlobalObjectIdSlow(asset), path);
        }

        static Status ConvertScene(string path, out string message)
            => new OffByPiEnvironmentConverter().Convert(ItemFor(path), out message);

        static void ReopenScene(string path) => EditorSceneManager.OpenScene(path, OpenSceneMode.Single);

        static void AssertColorsEqual(Color expected, Color actual)
        {
            Assert.AreEqual(expected.r, actual.r, k_Tolerance);
            Assert.AreEqual(expected.g, actual.g, k_Tolerance);
            Assert.AreEqual(expected.b, actual.b, k_Tolerance);
        }

        static void AssertLinearDividedByPI(Color original, Color migrated)
        {
            Assert.AreEqual(original.linear.r / Mathf.PI, migrated.linear.r, k_Tolerance);
            Assert.AreEqual(original.linear.g / Mathf.PI, migrated.linear.g, k_Tolerance);
            Assert.AreEqual(original.linear.b / Mathf.PI, migrated.linear.b, k_Tolerance);
        }

        static Material CreateMaterial(string shaderName, float exposure)
        {
            var shader = Shader.Find(shaderName);
            Assert.IsNotNull(shader, $"Shader '{shaderName}' not found.");
            var material = new Material(shader);
            material.SetFloat("_Exposure", exposure);
            AssetDatabase.CreateAsset(material, $"{k_Folder}/{shaderName.Replace('/', '_')}.mat");
            return material;
        }

        [Test]
        public void EnvironmentConverter_FlatAmbientAndFog_AreDividedByPI()
        {
            CreateScene(k_ScenePath, () =>
            {
                RenderSettings.fog = true;
                RenderSettings.fogColor = k_Color;
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            Assert.AreEqual("Lighting updated: ambient, reflections, fog.", message);

            ReopenScene(k_ScenePath);
            AssertLinearDividedByPI(k_Color, RenderSettings.ambientLight);
            AssertColorsEqual(OffByPiMigrationUtility.MigrateGammaColor(k_Color), RenderSettings.fogColor);
            Assert.AreEqual(OffByPiMigrationUtility.MigrateGamma(1f), RenderSettings.reflectionIntensity, k_Tolerance);
            Assert.IsTrue(OffByPiMigrationUtility.IsMigrated(AssetDatabase.LoadAssetAtPath<SceneAsset>(k_ScenePath)));
        }

        [Test]
        public void EnvironmentConverter_GradientAmbient_ScalesAllThreeColors()
        {
            CreateScene(k_ScenePath, () =>
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = k_Color;
                RenderSettings.ambientEquatorColor = k_Color;
                RenderSettings.ambientGroundColor = k_Color;
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            ReopenScene(k_ScenePath);
            AssertLinearDividedByPI(k_Color, RenderSettings.ambientSkyColor);
            AssertLinearDividedByPI(k_Color, RenderSettings.ambientEquatorColor);
            AssertLinearDividedByPI(k_Color, RenderSettings.ambientGroundColor);
        }

        [Test]
        public void EnvironmentConverter_SecondRun_IsSkippedAndChangesNothing()
        {
            CreateScene(k_ScenePath, null);
            ConvertScene(k_ScenePath, out _);
            ReopenScene(k_ScenePath);
            var ambientAfterFirstRun = RenderSettings.ambientLight;

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Warning, status);
            Assert.AreEqual("Skipped: already updated.", message);
            ReopenScene(k_ScenePath);
            Assert.AreEqual(ambientAfterFirstRun, RenderSettings.ambientLight);
        }

        [Test]
        public void EnvironmentConverter_CustomAmbient_IsLeftUnchangedAndAsksForReview()
        {
            CreateScene(k_ScenePath, () => RenderSettings.ambientMode = AmbientMode.Custom);

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Warning, status);
            Assert.AreEqual("Lighting updated: reflections. Next step: divide the custom ambient probe by PI in the script.", message);
        }

        [Test]
        public void EnvironmentConverter_AmbientFromMigratedSky_KeepsAmbientIntensity()
        {
            var sky = CreateMaterial("Skybox/Procedural", 1f);
            OffByPiMigrationUtility.MarkMigrated(sky);
            CreateScene(k_ScenePath, () =>
            {
                RenderSettings.skybox = sky;
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1f;
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            Assert.AreEqual("Lighting updated: reflections.", message);
            ReopenScene(k_ScenePath);
            Assert.AreEqual(1f, RenderSettings.ambientIntensity, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_AmbientFromUnmigratedSky_ScalesAmbientIntensity()
        {
            var sky = CreateMaterial("Skybox/Procedural", 1f);
            CreateScene(k_ScenePath, () =>
            {
                RenderSettings.skybox = sky;
                RenderSettings.ambientMode = AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1f;
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            Assert.AreEqual("Lighting updated: ambient, reflections.", message);
            ReopenScene(k_ScenePath);
            Assert.AreEqual(OffByPiMigrationUtility.MigrateAmbientIntensity(1f), RenderSettings.ambientIntensity, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_SceneComponents_AreMigrated()
        {
            const float intensity = 5f;
            const float probeExposure = 0.5f;
            CreateScene(k_ScenePath, () =>
            {
                var areaLight = new GameObject("AreaLight").AddComponent<Light>();
                areaLight.type = LightType.Rectangle;
                areaLight.intensity = intensity;

                var pointLight = new GameObject("PointLight").AddComponent<Light>();
                pointLight.type = LightType.Point;
                pointLight.intensity = intensity;

                new GameObject("Flare").AddComponent<LensFlareComponentSRP>().intensity = intensity;

                var customProbe = new GameObject("CustomProbe").AddComponent<ReflectionProbe>();
                customProbe.mode = ReflectionProbeMode.Custom;
                customProbe.exposureValue = probeExposure;

                var bakedProbe = new GameObject("BakedProbe").AddComponent<ReflectionProbe>();
                bakedProbe.mode = ReflectionProbeMode.Baked;
                bakedProbe.exposureValue = probeExposure;
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            Assert.AreEqual("Lighting updated: ambient, reflections, 1 reflection probe, 1 area light, 1 lens flare.", message);

            ReopenScene(k_ScenePath);
            Assert.AreEqual(intensity / Mathf.PI, GameObject.Find("AreaLight").GetComponent<Light>().intensity, k_Tolerance);
            Assert.AreEqual(intensity, GameObject.Find("PointLight").GetComponent<Light>().intensity, k_Tolerance);
            Assert.AreEqual(intensity / Mathf.PI, GameObject.Find("Flare").GetComponent<LensFlareComponentSRP>().intensity, k_Tolerance);
            Assert.AreEqual(probeExposure + ExposureVolume.k_OffByPiCompensationEV, GameObject.Find("CustomProbe").GetComponent<ReflectionProbe>().exposureValue, k_Tolerance);
            Assert.AreEqual(probeExposure, GameObject.Find("BakedProbe").GetComponent<ReflectionProbe>().exposureValue, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_AreaLightFromPrefab_ListsPrefabValueToSetByHand()
        {
            const float intensity = 5f;
            var prefabSource = new GameObject("AreaLight");
            var light = prefabSource.AddComponent<Light>();
            light.type = LightType.Rectangle;
            light.intensity = intensity;
            var prefab = PrefabUtility.SaveAsPrefabAsset(prefabSource, $"{k_Folder}/AreaLight.prefab");
            UnityEngine.Object.DestroyImmediate(prefabSource);

            CreateScene(k_ScenePath, () => PrefabUtility.InstantiatePrefab(prefab));

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Warning, status);
            var expectedValue = OffByPiMigrationUtility.MigrateLinear(intensity).ToString("0.####");
            StringAssert.EndsWith($"Next step: set Intensity in {k_Folder}/AreaLight.prefab (AreaLight) to {expectedValue}.", message);
            Assert.AreEqual(intensity, prefab.GetComponent<Light>().intensity, k_Tolerance, "The prefab asset must not be changed.");
        }

        [Test]
        public void EnvironmentConverter_LensFlareFromPrefab_ListsPrefabValueToSetByHand()
        {
            const float intensity = 5f;
            var prefabSource = new GameObject("Flare");
            prefabSource.AddComponent<LensFlareComponentSRP>().intensity = intensity;
            var prefab = PrefabUtility.SaveAsPrefabAsset(prefabSource, $"{k_Folder}/Flare.prefab");
            UnityEngine.Object.DestroyImmediate(prefabSource);

            CreateScene(k_ScenePath, () => PrefabUtility.InstantiatePrefab(prefab));

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Warning, status);
            var expectedValue = OffByPiMigrationUtility.MigrateLinear(intensity).ToString("0.####");
            StringAssert.EndsWith($"Next step: set Intensity in {k_Folder}/Flare.prefab (Flare) to {expectedValue}.", message);
            Assert.AreEqual(intensity, prefab.GetComponent<LensFlareComponentSRP>().intensity, k_Tolerance, "The prefab asset must not be changed.");

            ReopenScene(k_ScenePath);
            Assert.AreEqual(intensity / Mathf.PI, GameObject.Find("Flare").GetComponent<LensFlareComponentSRP>().intensity, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_ReflectionProbeFromPrefab_ListsPrefabValueToSetByHand()
        {
            const float exposure = 0.5f;
            var prefabSource = new GameObject("Probe");
            var probe = prefabSource.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.exposureValue = exposure;
            var prefab = PrefabUtility.SaveAsPrefabAsset(prefabSource, $"{k_Folder}/Probe.prefab");
            UnityEngine.Object.DestroyImmediate(prefabSource);

            CreateScene(k_ScenePath, () => PrefabUtility.InstantiatePrefab(prefab));

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Warning, status);
            var expectedValue = (exposure + ExposureVolume.k_OffByPiCompensationEV).ToString("0.####");
            StringAssert.EndsWith($"Next step: set Exposure in {k_Folder}/Probe.prefab (Probe) to {expectedValue}.", message);
            Assert.AreEqual(exposure, prefab.GetComponent<ReflectionProbe>().exposureValue, k_Tolerance, "The prefab asset must not be changed.");

            ReopenScene(k_ScenePath);
            Assert.AreEqual(exposure + ExposureVolume.k_OffByPiCompensationEV, GameObject.Find("Probe").GetComponent<ReflectionProbe>().exposureValue, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_CustomProbeFromBakedPrefab_MigratesInstanceWithoutPrefabStep()
        {
            const float exposure = 0.5f;
            var prefabSource = new GameObject("Probe");
            var probe = prefabSource.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.exposureValue = exposure;
            var prefab = PrefabUtility.SaveAsPrefabAsset(prefabSource, $"{k_Folder}/Probe.prefab");
            UnityEngine.Object.DestroyImmediate(prefabSource);

            CreateScene(k_ScenePath, () =>
            {
                var instanceProbe = ((GameObject)PrefabUtility.InstantiatePrefab(prefab)).GetComponent<ReflectionProbe>();
                instanceProbe.mode = ReflectionProbeMode.Custom;
                PrefabUtility.RecordPrefabInstancePropertyModifications(instanceProbe);
            });

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            StringAssert.DoesNotContain("Next step", message);

            ReopenScene(k_ScenePath);
            Assert.AreEqual(exposure + ExposureVolume.k_OffByPiCompensationEV, GameObject.Find("Probe").GetComponent<ReflectionProbe>().exposureValue, k_Tolerance);
        }

        [Test]
        public void EnvironmentConverter_BeforeAndAfterConvert_RestoresActiveScene()
        {
            CreateScene(k_ScenePath, null);
            CreateScene(k_OtherScenePath, null);
            ReopenScene(k_OtherScenePath);

            var converter = new OffByPiEnvironmentConverter();
            converter.BeforeConvert();

            var status = converter.Convert(ItemFor(k_ScenePath), out var message);
            Assert.AreEqual(Status.Success, status, message);
            converter.AfterConvert();

            Assert.AreEqual(k_OtherScenePath, EditorSceneManager.GetActiveScene().path);
        }

        [Test]
        public void EnvironmentConverter_SceneWithBakeOnSceneLoad_DoesNotStartBake()
        {
            // Stored per scene, so it has to be set before the scene is saved.
            CreateScene(k_ScenePath, () => Lightmapping.bakeOnSceneLoad = Lightmapping.BakeOnSceneLoadMode.IfMissingLightingData);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var status = ConvertScene(k_ScenePath, out var message);

            Assert.AreEqual(Status.Success, status, message);
            Assert.IsFalse(Lightmapping.isRunning);
        }

        [TestCase("Skybox/Procedural", false)]
        [TestCase("Skybox/Cubemap", true)]
        [TestCase("Skybox/Panoramic", true)]
        [TestCase("Skybox/6 Sided", true)]
        public void SkyMaterialConverter_SupportedSky_ExposureIsDividedByPI(string shaderName, bool gammaExposure)
        {
            const float exposure = 1.3f;
            var material = CreateMaterial(shaderName, exposure);
            var path = AssetDatabase.GetAssetPath(material);

            var status = new OffByPiSkyMaterialConverter().Convert(ItemFor(path), out var message);

            var expected = gammaExposure ? OffByPiMigrationUtility.MigrateGamma(exposure) : exposure / Mathf.PI;
            Assert.AreEqual(Status.Success, status, message);
            Assert.AreEqual(expected, material.GetFloat("_Exposure"), k_Tolerance);
            Assert.AreEqual($"Sky exposure updated ({exposure:0.##} → {expected:0.##}).", message);
            Assert.IsTrue(OffByPiMigrationUtility.IsMigrated(material));
        }

        [Test]
        public void SkyMaterialConverter_SecondRun_IsSkippedAndChangesNothing()
        {
            var material = CreateMaterial("Skybox/Procedural", 1f);
            var item = ItemFor(AssetDatabase.GetAssetPath(material));
            var converter = new OffByPiSkyMaterialConverter();
            converter.Convert(item, out _);
            var exposureAfterFirstRun = material.GetFloat("_Exposure");

            var status = converter.Convert(item, out var message);

            Assert.AreEqual(Status.Warning, status);
            Assert.AreEqual("Skipped: already updated.", message);
            Assert.AreEqual(exposureAfterFirstRun, material.GetFloat("_Exposure"));
        }

        [Test]
        public void SkyMaterialConverter_Scan_ListsOnlyUnmigratedSupportedSkies()
        {
            var unmigrated = CreateMaterial("Skybox/Procedural", 1f);
            var migrated = CreateMaterial("Skybox/Cubemap", 1f);
            OffByPiMigrationUtility.MarkMigrated(migrated);
            CreateMaterial("Unlit/Color", 1f);

            var paths = new List<string>();
            new OffByPiSkyMaterialConverter().Scan(items =>
            {
                foreach (var item in items)
                {
                    if (item is RenderPipelineConverterAssetItem assetItem && assetItem.assetPath.StartsWith(k_Folder, StringComparison.Ordinal))
                        paths.Add(assetItem.assetPath);
                }
            });

            CollectionAssert.AreEquivalent(new[] { AssetDatabase.GetAssetPath(unmigrated) }, paths);
        }

        [Test]
        public void MigrateGamma_LinearColorSpace_DividesLinearValueByPI()
        {
            var migrated = OffByPiMigrationUtility.MigrateGamma(0.8f, ColorSpace.Linear);

            Assert.AreEqual(Mathf.GammaToLinearSpace(0.8f) / Mathf.PI, Mathf.GammaToLinearSpace(migrated), k_Tolerance);
        }

        [Test]
        public void MigrateGamma_GammaColorSpace_DividesValueByPI()
        {
            Assert.AreEqual(0.8f / Mathf.PI, OffByPiMigrationUtility.MigrateGamma(0.8f, ColorSpace.Gamma), k_Tolerance);
        }

        [Test]
        public void MigrateGammaColor_LinearColorSpace_DividesLinearValueByPI()
        {
            AssertLinearDividedByPI(k_Color, OffByPiMigrationUtility.MigrateGammaColor(k_Color, ColorSpace.Linear));
        }

        [Test]
        public void MigrateGammaColor_GammaColorSpace_DividesValueByPIAndKeepsAlpha()
        {
            var migrated = OffByPiMigrationUtility.MigrateGammaColor(k_Color, ColorSpace.Gamma);

            Assert.AreEqual(k_Color.r / Mathf.PI, migrated.r, k_Tolerance);
            Assert.AreEqual(k_Color.g / Mathf.PI, migrated.g, k_Tolerance);
            Assert.AreEqual(k_Color.b / Mathf.PI, migrated.b, k_Tolerance);
            Assert.AreEqual(k_Color.a, migrated.a);
        }
    }
}
