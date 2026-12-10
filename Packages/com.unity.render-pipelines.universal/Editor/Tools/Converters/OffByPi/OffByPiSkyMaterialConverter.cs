using System;
using System.Collections.Generic;
using UnityEditor.Rendering.Converter;
using UnityEngine;
using UnityEngine.Categorization;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal
{
    [Serializable]
    [PipelineTools]
    [BatchModeConverterClassInfo("OffByPi", "SkyMaterials")]
    [ElementInfo(Name = "Off-by-Pi: Sky Materials",
                 Order = 200,
                 Description = "Updates the Exposure of Skybox materials so the sky looks the same as before.")]
    internal sealed class OffByPiSkyMaterialConverter : IRenderPipelineConverter
    {
        const string k_ExposureProp = "_Exposure";

        public bool isEnabled => GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset;
        public string isDisabledMessage => "The active Render Pipeline is not URP.";

        public void Scan(Action<List<IRenderPipelineConverterItem>> onScanFinish)
        {
            var items = new List<IRenderPipelineConverterItem>();

            foreach (var guid in AssetDatabase.FindAssets("t:Material"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);

                // URP assets only. Read-only built-ins (e.g. Default-Skybox.mat) are handled
                // by the environment converter's skybox swap, not edited here.
                if (!path.StartsWith("Assets/", StringComparison.Ordinal))
                    continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null)
                    continue;
                if (!OffByPiMigrationUtility.TryGetSkyExposureMigrator(mat.shader, out _))
                    continue;
                if (!mat.HasProperty(k_ExposureProp))
                    continue;

                // Skip already-migrated materials.
                if (OffByPiMigrationUtility.IsMigrated(mat))
                    continue;

                var gid = GlobalObjectId.GetGlobalObjectIdSlow(mat);
                items.Add(new RenderPipelineConverterAssetItem(gid, path)
                {
                    info = $"{mat.shader.name} — Exposure {mat.GetFloat(k_ExposureProp):0.###}"
                });
            }

            onScanFinish?.Invoke(items);
        }

        public Status Convert(IRenderPipelineConverterItem item, out string message)
        {
            message = string.Empty;

            if (item is not RenderPipelineConverterAssetItem assetItem)
            {
                message = "Unexpected converter item type.";
                return Status.Error;
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetItem.assetPath);
            if (mat == null || mat.shader == null)
            {
                message = "Could not load the material.";
                return Status.Error;
            }

            if (OffByPiMigrationUtility.IsMigrated(mat))
            {
                message = "Skipped: already updated.";
                return Status.Warning;
            }

            if (!OffByPiMigrationUtility.TryGetSkyExposureMigrator(mat.shader, out var migrate))
            {
                message = "Skipped: shader not supported. Adjust exposure by hand if needed.";
                return Status.Warning;
            }

            var oldValue = mat.GetFloat(k_ExposureProp);
            var newValue = migrate(oldValue);
            mat.SetFloat(k_ExposureProp, newValue);

            OffByPiMigrationUtility.MarkMigrated(mat);

            EditorUtility.SetDirty(mat);
            message = $"Sky exposure updated ({oldValue:0.##} → {newValue:0.##}).";
            return Status.Success;
        }

        public void AfterConvert() => AssetDatabase.SaveAssets();
    }
}
