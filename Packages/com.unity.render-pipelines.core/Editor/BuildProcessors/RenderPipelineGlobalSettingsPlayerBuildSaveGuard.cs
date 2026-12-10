using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering
{
    class RenderPipelineGlobalSettingsPlayerBuildSaveGuard : AssetModificationProcessor
    {
        static string[] OnWillSaveAssets(string[] paths)
            => ExcludeGlobalSettingsWhileBuildingPlayer(paths, BuildPipeline.isBuildingPlayer);

        internal static string[] ExcludeGlobalSettingsWhileBuildingPlayer(string[] paths, bool isBuildingPlayer)
        {
            if (!isBuildingPlayer || paths == null || paths.Length == 0)
                return paths;

            using (UnityEngine.Pool.ListPool<string>.Get(out var pathsToSave))
            {
                foreach (var path in paths)
                {
                    if (!typeof(RenderPipelineGlobalSettings).IsAssignableFrom(AssetDatabase.GetMainAssetTypeAtPath(path)))
                        pathsToSave.Add(path);
                }

                return pathsToSave.ToArray();
            }
        }

        internal static void SaveDirtyGlobalSettings()
        {
            foreach (var globalSettings in Resources.FindObjectsOfTypeAll<RenderPipelineGlobalSettings>())
            {
                if (EditorUtility.IsPersistent(globalSettings))
                    AssetDatabase.SaveAssetIfDirty(globalSettings);
            }
        }

        class SaveBeforePlayerBuild : BuildPlayerProcessor
        {
            public override void PrepareForBuild(BuildPlayerContext buildPlayerContext) => SaveDirtyGlobalSettings();
        }
    }
}
