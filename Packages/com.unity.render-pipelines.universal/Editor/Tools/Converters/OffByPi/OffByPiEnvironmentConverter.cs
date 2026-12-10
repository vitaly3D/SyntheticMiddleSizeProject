using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor.Rendering.Converter;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Categorization;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal
{
    [Serializable]
    [PipelineTools]
    [BatchModeConverterClassInfo("OffByPi", "EnvironmentSettings")]
    [ElementInfo(Name = "Off-by-Pi: Environment Lighting",
                 Order = 201,
                 Description = "Updates each scene's environment lighting, fog, reflection probes, area lights and lens flares so the scene looks the same as before.")]
    internal sealed class OffByPiEnvironmentConverter : IRenderPipelineConverter
    {
        const string k_UrpDefaultSkyMaterialGuid = "5cccfcdcbd63c4ee7a30e3e47d74169a";

        // Shared by everything in Unity's built-in resources, Default-Skybox included.
        const string k_BuiltInResourcesGuid = "0000000000000000f000000000000000";

        SceneSetup[] m_SceneSetupBefore;
        bool m_HasStateToRestore;
        bool m_Cancelled;

        public bool isEnabled => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
        public string isDisabledMessage => "The active Render Pipeline is not URP.";

        sealed class MigrationLog
        {
            readonly StringBuilder m_Changes = new();
            readonly StringBuilder m_NextSteps = new();

            public bool hasNextSteps => m_NextSteps.Length > 0;

            public void AddChange(string change) => Append(m_Changes, ", ", change);
            public void AddNextStep(string step) => Append(m_NextSteps, "; ", step);
            public static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

            public override string ToString()
            {
                var summary = m_Changes.Length > 0 ? $"Lighting updated: {m_Changes}." : "No changes needed.";
                return hasNextSteps ? $"{summary} Next step: {m_NextSteps}." : summary;
            }

            static void Append(StringBuilder builder, string separator, string entry)
            {
                if (builder.Length > 0)
                    builder.Append(separator);
                builder.Append(entry);
            }
        }

        public void Scan(Action<List<IRenderPipelineConverterItem>> onScanFinish)
        {
            var items = new List<IRenderPipelineConverterItem>();

            foreach (var guid in AssetDatabase.FindAssets("t:SceneAsset"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/", StringComparison.Ordinal))
                    continue;

                var sceneAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                if (sceneAsset == null || OffByPiMigrationUtility.IsMigrated(sceneAsset))
                    continue;

                var gid = GlobalObjectId.GetGlobalObjectIdSlow(sceneAsset);
                items.Add(new RenderPipelineConverterAssetItem(gid, path) { info = path });
            }

            onScanFinish?.Invoke(items);
        }

        public void BeforeConvert()
        {
            m_HasStateToRestore = false;

            m_Cancelled = !Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            if (m_Cancelled)
                return;

            m_SceneSetupBefore = EditorSceneManager.GetSceneManagerSetup();
            m_HasStateToRestore = true;
        }

        public Status Convert(IRenderPipelineConverterItem item, out string message)
        {
            message = string.Empty;

            if (m_Cancelled)
            {
                message = "Not run: unsaved scenes. Save them and try again.";
                return Status.Error;
            }

            if (item is not RenderPipelineConverterAssetItem assetItem)
            {
                message = "Unexpected converter item type.";
                return Status.Error;
            }

            try
            {
                return ConvertScene(assetItem, out message);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                message = "Update failed. See the Console for details.";
                return Status.Error;
            }
        }

        Status ConvertScene(RenderPipelineConverterAssetItem assetItem, out string message)
        {
            var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(assetItem.assetPath);
            if (OffByPiMigrationUtility.IsMigrated(sceneAsset))
            {
                message = "Skipped: already updated.";
                return Status.Warning;
            }

            var scene = EditorSceneManager.OpenScene(assetItem.assetPath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                message = "Could not open the scene.";
                return Status.Error;
            }

            // A scene with Bake On Scene Load set to IfMissingLightingData and no lighting data starts a bake when opened.
            if (Lightmapping.isRunning)
                Lightmapping.Cancel();

            var log = new MigrationLog();

            // The sky material carries the ÷PI once we swap in the URP default, or if users material already migrated.
            bool changed = TrySwapDefaultSkybox(log);
            bool skyMaterialCarriesInvPi = changed || SkyMaterialAlreadyMigrated(RenderSettings.skybox);

            // If the scene has his own LightingDataAsset the fix will come rebaking,
            // without one the scene keeps the shared built-in environment and we will need to compensate using ambient and reflections multipliers
            bool ownsBakedEnvironment = SceneOwnsBakedEnvironment();
            bool skyCarriesInvPi = skyMaterialCarriesInvPi && ownsBakedEnvironment;

            // Ambient and reflections:
            // Color, Gradient and a Custom reflection cubemap are independent of sky, always need the ÷PI.
            bool ambientFromSky = RenderSettings.ambientMode == AmbientMode.Skybox && RenderSettings.skybox != null;
            if (!(ambientFromSky && skyMaterialCarriesInvPi))
                changed |= MigrateAmbient(log);

            bool reflectionFromSky = RenderSettings.defaultReflectionMode == UnityEngine.Rendering.DefaultReflectionMode.Skybox;
            if (!(reflectionFromSky && skyCarriesInvPi))
                changed |= MigrateReflection(log);

            changed |= MigrateFog(log);
            changed |= MigrateReflectionProbes(log);
            changed |= MigrateAreaLights(log);
            changed |= MigrateLensFlares(log);

            // Nothing changed, nothing written. Still labelled, so re-runs skip it.
            if (!changed)
            {
                OffByPiMigrationUtility.MarkMigrated(sceneAsset);
                message = log.ToString();
                return log.hasNextSteps ? Status.Warning : Status.Success;
            }

            // Rebuild the in-memory ambient probe / default reflection from the sky so the editor shows what the scene will render.
            DynamicGI.UpdateEnvironment();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                message = "Could not save the scene. Make sure the file is not read-only or locked.";
                return Status.Error;
            }

            OffByPiMigrationUtility.MarkMigrated(sceneAsset);

            // Scene migrated but the baked lighting is still pre-migration, so user needs to rebake it.
            if (ownsBakedEnvironment && BakedLightingIsStale())
                log.AddNextStep("generate lighting again (Lighting window > Generate Lighting)");

            message = log.ToString();
            return log.hasNextSteps ? Status.Warning : Status.Success;
        }


        static bool BakedLightingIsStale()
        {
            var lightingData = Lightmapping.lightingDataAsset;
            return lightingData != null && LightingDataAssetBridge.GetBakedOutputDividedByPI(lightingData);
        }

        static bool SceneOwnsBakedEnvironment()
        {
            var lightingData = Lightmapping.lightingDataAsset;
            if (lightingData == null)
                return false;

            var path = AssetDatabase.GetAssetPath(lightingData);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        static bool SkyMaterialAlreadyMigrated(Material sky)
        {
            if (sky == null)
                return false;

            // The URP default replacement ships pre-divided but is a package asset, so it carries no label.
            // Without this a scene already referencing it looks unmigrated and gets scaled a second time.
            if (GuidOf(sky) == k_UrpDefaultSkyMaterialGuid)
                return true;

            return OffByPiMigrationUtility.IsMigrated(sky);
        }

        static string GuidOf(UnityEngine.Object asset)
            => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out var guid, out long _) ? guid : null;

        bool TrySwapDefaultSkybox(MigrationLog log)
        {
            var sky = RenderSettings.skybox;
            if (sky == null)
                return false;

            // By guid, not by name
            if (GuidOf(sky) != k_BuiltInResourcesGuid)
                return false;

            var replacement = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(k_UrpDefaultSkyMaterialGuid));
            if (replacement == null)
            {
                log.AddNextStep("replace the built-in Default-Skybox with your own sky material (URP default sky not found)");
                return false;
            }

            RenderSettings.skybox = replacement;
            log.AddChange("sky");
            return true;
        }

        bool MigrateReflection(MigrationLog log)
        {
            RenderSettings.reflectionIntensity = OffByPiMigrationUtility.MigrateGamma(RenderSettings.reflectionIntensity);
            log.AddChange("reflections");
            return true;
        }

        bool MigrateAmbient(MigrationLog log)
        {
            switch (RenderSettings.ambientMode)
            {
                // Ambient flows through m_AmbientProbe × GammaToLinear(ambientIntensity)
                // With no skybox assigned it falls back to the flat Ambient Color instead.
                case AmbientMode.Skybox when RenderSettings.skybox != null:
                    RenderSettings.ambientIntensity = OffByPiMigrationUtility.MigrateAmbientIntensity(RenderSettings.ambientIntensity);
                    break;

                case AmbientMode.Skybox:
                case AmbientMode.Trilight: // "Gradient" - the three colors are the ambient directly
                    RenderSettings.ambientSkyColor = OffByPiMigrationUtility.MigrateAmbientColor(RenderSettings.ambientSkyColor);
                    RenderSettings.ambientEquatorColor = OffByPiMigrationUtility.MigrateAmbientColor(RenderSettings.ambientEquatorColor);
                    RenderSettings.ambientGroundColor = OffByPiMigrationUtility.MigrateAmbientColor(RenderSettings.ambientGroundColor);
                    break;

                case AmbientMode.Flat: // "Color" - single color, no multiplier
                    RenderSettings.ambientLight = OffByPiMigrationUtility.MigrateAmbientColor(RenderSettings.ambientLight);
                    break;

                case AmbientMode.Custom: // SH probe in unknown units - manual review
                    log.AddNextStep("divide the custom ambient probe by PI in the script");
                    return false;

                default:
                    return false;
            }

            log.AddChange("ambient");
            return true;
        }

        bool MigrateFog(MigrationLog log)
        {
            if (!RenderSettings.fog)
                return false;

            // unity_FogColor is pre-exposed but never BRDF-normalized, so the ×PI compensation would brighten it.
            RenderSettings.fogColor = OffByPiMigrationUtility.MigrateGammaColor(RenderSettings.fogColor);
            log.AddChange("fog");
            return true;
        }

        bool MigrateReflectionProbes(MigrationLog log)
        {
            int migrated = 0;
            var prefabProbes = new SortedDictionary<string, float>(StringComparer.Ordinal);

            foreach (var probe in UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include))
            {
                // Baked/Realtime probes record their exposure from Volume: only Custom to migrate.
                if (probe.mode != ReflectionProbeMode.Custom)
                    continue;

                Undo.RecordObject(probe, "Off-by-pi: migrate reflection probe exposure");
                probe.exposureValue = MigrateProbeExposure(probe.exposureValue);
                EditorUtility.SetDirty(probe);
                migrated++;

                if (TryGetPrefabSource(probe, out var source, out var key) && source.mode == ReflectionProbeMode.Custom)
                    prefabProbes[key] = source.exposureValue;
            }

            if (migrated > 0)
                log.AddChange(MigrationLog.Count(migrated, "reflection probe"));

            AddPrefabNextSteps(log, prefabProbes, "Exposure", MigrateProbeExposure);

            return migrated > 0;
        }

        bool MigrateAreaLights(MigrationLog log)
        {
            int migrated = 0;
            // Only the scene area lights get migrated; the prefab assets keep the old intensity and need fixing by hand.
            // Same structure used in LensFlare and ReflectionProbe
            var prefabAreaLights = new SortedDictionary<string, float>(StringComparer.Ordinal);

            foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (light.type != LightType.Rectangle && light.type != LightType.Disc)
                    continue;

                Undo.RecordObject(light, "Off-by-pi: migrate area light intensity");
                light.intensity = OffByPiMigrationUtility.MigrateLinear(light.intensity);
                EditorUtility.SetDirty(light);
                migrated++;

                if (TryGetPrefabSource(light, out var source, out var key))
                    prefabAreaLights[key] = source.intensity;
            }

            if (migrated > 0)
                log.AddChange(MigrationLog.Count(migrated, "area light"));

            AddPrefabNextSteps(log, prefabAreaLights, "Intensity", OffByPiMigrationUtility.MigrateLinear);

            return migrated > 0;
        }

        bool MigrateLensFlares(MigrationLog log)
        {
            int migrated = 0;
            var prefabLensFlares = new SortedDictionary<string, float>(StringComparer.Ordinal);

            foreach (var flare in UnityEngine.Object.FindObjectsByType<LensFlareComponentSRP>(FindObjectsInactive.Include))
            {
                // Flares get the pre-exposure but never go through the BRDF, so the exposure would make them PI times too bright.
                Undo.RecordObject(flare, "Off-by-pi: migrate lens flare intensity");
                flare.intensity = OffByPiMigrationUtility.MigrateLinear(flare.intensity);
                EditorUtility.SetDirty(flare);
                migrated++;

                if (TryGetPrefabSource(flare, out var source, out var key))
                    prefabLensFlares[key] = source.intensity;
            }

            if (migrated > 0)
                log.AddChange(MigrationLog.Count(migrated, "lens flare"));

            AddPrefabNextSteps(log, prefabLensFlares, "Intensity", OffByPiMigrationUtility.MigrateLinear);

            return migrated > 0;
        }

        static bool TryGetPrefabSource<T>(T component, out T source, out string key)
            where T : Component
        {
            key = null;
            source = PrefabUtility.GetCorrespondingObjectFromSource(component);
            if (source == null)
                return false;

            var sourcePath = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(sourcePath))
                return false;

            key = $"{sourcePath} ({source.name})";
            return true;
        }

        static float MigrateProbeExposure(float exposureValue)
            => exposureValue + ExposureVolume.k_OffByPiCompensationEV;

        static void AddPrefabNextSteps(MigrationLog log, SortedDictionary<string, float> prefabValues, string property, Func<float, float> migrate)
        {
            foreach (var entry in prefabValues)
                log.AddNextStep($"set {property} in {entry.Key} to {migrate(entry.Value):0.####}");
        }

        public void AfterConvert()
        {
            if (!m_HasStateToRestore)
                return;

            m_HasStateToRestore = false;
            RestoreSceneSetup(m_SceneSetupBefore);
        }

        static void RestoreSceneSetup(SceneSetup[] sceneSetup)
        {
            var setup = Array.FindAll(sceneSetup ?? Array.Empty<SceneSetup>(), s => !string.IsNullOrEmpty(s.path));
            var active = Array.Find(setup, s => s.isActive && s.isLoaded) ?? Array.Find(setup, s => s.isLoaded);
            if (active == null)
            {
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                return;
            }

            foreach (var s in setup)
            {
                s.isActive = s == active;
            }

            EditorSceneManager.RestoreSceneManagerSetup(setup);
        }
    }
}
