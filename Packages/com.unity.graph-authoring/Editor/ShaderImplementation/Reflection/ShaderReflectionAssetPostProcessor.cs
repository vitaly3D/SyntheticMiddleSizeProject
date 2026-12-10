using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection
{
    internal class ShaderReflectionAssetPostProcessor : AssetPostprocessor
    {
        [ProviderSource]
        internal static void PopulateFromFiles(ProviderLibrary lib)
        {
            foreach (var guid in AssetDatabase.FindAssetGUIDs("t: ShaderInclude"))
                AnalyzeShaderInclude(lib, guid);

            // TODO: Request that HideInHierarchy is false for ShaderInterfaceReflection.
            foreach (var guid in AssetDatabase.FindAssetGUIDs("t: Shader"))
                AnalyzeShader(lib, guid);
        }

        internal static bool AnalyzeShaderInclude(ProviderLibrary lib, GUID assetID)
        {
            bool wasTracked = lib.IsTracked(assetID);
            lib.ClearByAssetID(assetID);

            if (!ShaderReflectionUtils.TryFindShaderInclude(assetID, out var include))
                return wasTracked;

            foreach (var (key, version) in ShaderReflectionUtils.GetReflectedFunctionKeys(include))
                lib.TryAdd(new ReflectedFunctionProvider(assetID, key, version));
            foreach (var (key, version) in ShaderReflectionUtils.GetReflectedStructKeys(include))
                lib.TryAdd(new ReflectedStructProvider(assetID, key, version));

            return true;
        }

        static bool AnalyzeShader(ProviderLibrary lib, GUID assetID)
        {
            bool wasTracked = lib.IsTracked(assetID);
            lib.ClearByAssetID(assetID);

            if (!ShaderInterfaceReflectionUtils.TryFindShaderInterface(assetID, out _, out var shader))
                return wasTracked;

            if (string.IsNullOrEmpty(shader.name))
            {
                Debug.LogWarning($"The shader interface '{AssetDatabase.GUIDToAssetPath(assetID)}' has no shader name, so it can't be selected.");
                return wasTracked;
            }

            IProvider<IShaderInterface> provider = new ShaderInterfaceProvider(assetID, shader.name);
            if (!provider.IsValid)
                return wasTracked;

            lib.TryAdd(provider);
            return true;
        }

        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths, bool didDomainReload)
        {
            // This asset post processor isn't meaningful unless the ProviderLibrary is already initialized.
            if (!ProviderLibrary.IsInitialized || !ProviderLibrary.TryGetInstance(out var lib))
                return;

            var modifiedFiles = new List<GUID>();

            foreach (string path in deletedAssets)
            {
                var guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.IncludeRecentlyDeletedAssets);
                if (!GUID.TryParse(guid, out var assetID) || !lib.IsTracked(assetID))
                    continue;

                lib.ClearByAssetID(assetID);
                modifiedFiles.Add(assetID);
            }

            foreach (string path in importedAssets)
            {
                // We are really looking for ShaderInclude and Shader assets.
                if (Path.GetExtension(path).ToLower() == ".hlsl")
                {
                    var assetID = AssetDatabase.GUIDFromAssetPath(path);
                    if (AnalyzeShaderInclude(lib, assetID))
                        modifiedFiles.Add(assetID);
                }
                else if (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(Shader))
                {
                    var assetID = AssetDatabase.GUIDFromAssetPath(path);
                    if (AnalyzeShader(lib, assetID))
                        modifiedFiles.Add(assetID);
                }
            }
            if (modifiedFiles.Count > 0)
                ProviderLibrary.NotifyProvidersReloaded(modifiedFiles);
        }
    }
}
