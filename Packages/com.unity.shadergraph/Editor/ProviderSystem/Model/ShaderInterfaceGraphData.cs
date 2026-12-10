using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph
{
    // Serialize Shader Interface mode as a data extension so that the mode doesn't leak into assets that don't use the feature.
    [Serializable]
    [HasDependencies(typeof(ShaderInterfaceGraphData))]
    sealed class ShaderInterfaceGraphData : AbstractShaderGraphDataExtension, IHasDependencies, IHasAssetDependencies
    {
        [SerializeReference]
        IProvider<IShaderInterface> m_ShaderInterface;

        [SerializeField]
        List<VirtualFunctionStackData> m_Stacks = new();

        internal IProvider<IShaderInterface> shaderInterface
        {
            get => m_ShaderInterface;
            set => m_ShaderInterface = (IProvider<IShaderInterface>)value?.Clone();
        }

        internal IReadOnlyList<VirtualFunctionStackData> stacks => m_Stacks;

        internal override string displayName => "Shader Interface";

        ShaderInterfaceProvider loadedShaderInterface => m_ShaderInterface is ShaderInterfaceProvider { IsValid: true } provider ? provider : null;

        internal List<IProvider<IVirtualFunction>> loadedVirtualFunctions => Loaded(loadedShaderInterface?.VirtualFunctionProviders);

        internal List<IProvider<IPartialStruct>> loadedPartialStructs => Loaded(loadedShaderInterface?.PartialStructProviders);

        internal List<IProvider<IShaderProperty>> loadedPropertyReferences => Loaded(loadedShaderInterface?.PropertyReferenceProviders);

        static List<IProvider<T>> Loaded<T>(IEnumerable<IProvider<T>> providers) where T : IDefinition
        {
            List<IProvider<T>> loaded = new();
            if (providers == null)
                return loaded;
            foreach (var provider in providers)
            {
                if (provider.IsValid)
                    loaded.Add(provider);
            }
            return loaded;
        }

        internal bool TryFindStructProvider(string typeName, out IProvider<IShaderStruct> provider)
        {
            foreach (var candidate in loadedPartialStructs)
            {
                if (ShaderObjectUtils.QualifyName(candidate.Definition) == typeName)
                {
                    provider = candidate;
                    return true;
                }
            }
            provider = null;
            return false;
        }

        // Empty outside Shader Interface mode.
        internal override IEnumerable<string> reservedReferenceNames
        {
            get
            {
                List<string> names = new();
                if (!GraphData.isInternalMode())
                    return names;
                foreach (var property in loadedPropertyReferences)
                {
                    names.Add(property.Definition.Name);
                    names.Add(property.Definition.PropertyName);
                }
                return names;
            }
        }

        internal bool SetStacks(List<VirtualFunctionStackData> stacks)
        {
            bool same = stacks.Count == m_Stacks.Count;
            for (int i = 0; same && i < stacks.Count; ++i)
                same = m_Stacks[i].Matches(stacks[i]);
            if (same)
                return false;

            m_Stacks = stacks;
            return true;
        }

        internal bool RemoveFromStack(string providerKey)
        {
            var stack = m_Stacks.Find(s => s.Holds(providerKey));
            if (stack == null)
                return false;
            stack.Remove(providerKey);
            if (stack.providerKeys.Count == 0)
                m_Stacks.Remove(stack);
            return true;
        }

        internal override void OnPropertiesGUI(VisualElement context, Action onChange, Action<string> registerUndo, GraphData owner)
        {
        }

        public bool Reload(HashSet<string> changedAssetGuids)
        {
            if (m_ShaderInterface == null || !changedAssetGuids.Contains(m_ShaderInterface.AssetID.ToString()))
                return false;

            m_ShaderInterface.Reload();
            return true;
        }

        public void GetSourceAssetDependencies(AssetCollection assetCollection)
        {
            if (m_ShaderInterface == null || m_ShaderInterface.AssetID == default)
                return;

            assetCollection.AddAssetDependency(m_ShaderInterface.AssetID,
                AssetCollection.Flags.SourceDependency
                | AssetCollection.Flags.ArtifactDependency
                | AssetCollection.Flags.IncludeInExportPackage);
        }
    }
}
