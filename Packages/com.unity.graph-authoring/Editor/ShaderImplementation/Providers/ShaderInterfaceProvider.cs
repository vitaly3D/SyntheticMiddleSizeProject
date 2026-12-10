using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    internal class ShaderInterfaceProvider : IProvider<IShaderInterface>
    {
        public ProviderInfo Info
        {
            get
            {
                EnsureLoaded();
                return m_definition != null ? m_info : new ProviderInfo(m_providerKey);
            }
        }

        public GUID AssetID => m_sourceAssetId;
        public bool IsValid => Definition is { IsValid: true };

        public IShaderInterface Definition
        {
            get
            {
                EnsureLoaded();
                return m_definition;
            }
        }

        public IReadOnlyList<Message> Messages
        {
            get
            {
                EnsureLoaded();
                return m_messages;
            }
        }

        // Owned by the interface, which keeps their state across reloads and clones: refer to them, don't clone them.
        internal IReadOnlyList<IProvider<IVirtualFunction>> VirtualFunctionProviders
        {
            get
            {
                EnsureLoaded();
                return m_virtualFunctionProviders;
            }
        }

        internal IReadOnlyList<IProvider<IPartialStruct>> PartialStructProviders
        {
            get
            {
                EnsureLoaded();
                return m_partialStructProviders;
            }
        }

        internal IReadOnlyList<IProvider<IShaderProperty>> PropertyReferenceProviders
        {
            get
            {
                EnsureLoaded();
                return m_propertyReferenceProviders;
            }
        }

        internal bool TryGetVirtualFunctionProvider(string key, out IProvider<IVirtualFunction> provider) => TryGet(VirtualFunctionProviders, key, out provider);
        internal bool TryGetPartialStructProvider(string key, out IProvider<IPartialStruct> provider) => TryGet(PartialStructProviders, key, out provider);
        internal bool TryGetPropertyReferenceProvider(string key, out IProvider<IShaderProperty> provider) => TryGet(PropertyReferenceProviders, key, out provider);

        static bool TryGet<T>(IReadOnlyList<IProvider<T>> providers, string key, out IProvider<T> provider) where T : IDefinition
        {
            provider = null;
            if (string.IsNullOrEmpty(key))
                return false;

            foreach (var candidate in providers)
            {
                if (candidate != null && candidate.Info.ProviderKey == key)
                {
                    provider = candidate;
                    return true;
                }
            }
            return false;
        }

        [SerializeField]
        GUID m_sourceAssetId;

        [SerializeField]
        string m_providerKey;

        [SerializeReference]
        List<IProvider<IVirtualFunction>> m_virtualFunctionProviders = new();

        [SerializeReference]
        List<IProvider<IPartialStruct>> m_partialStructProviders = new();

        [SerializeReference]
        List<IProvider<IShaderProperty>> m_propertyReferenceProviders = new();

        [NonSerialized]
        IShaderInterface m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        bool m_loadAttempted;

        [NonSerialized]
        ProviderInfo m_info;

        internal ShaderInterfaceProvider(GUID assetID, string providerKey)
        {
            m_sourceAssetId = assetID;
            m_providerKey = providerKey;
        }

        void EnsureLoaded()
        {
            if (!m_loadAttempted)
                Reload();
        }

        public void Reload()
        {
            m_loadAttempted = true;
            List<Message> messages = new();
            m_info = default;
            m_definition = ShaderInterfaceReflectionUtils.TryFindShaderInterface(m_sourceAssetId, out var reflection, out var shader)
                ? ShaderInterfaceReflectionUtils.ToShaderInterface(reflection, shader, m_sourceAssetId, messages, out m_info)
                : null;
            if (m_definition == null)
                messages.Add(ShaderReflectionUtils.NotFound("shader interface", m_providerKey, m_sourceAssetId));
            m_messages = messages;

            bool loaded = m_definition != null;
            m_virtualFunctionProviders = ReloadLocalProviders(m_virtualFunctionProviders, loaded ? ShaderInterfaceReflectionUtils.GetVirtualFunctionKeys(reflection) : null,
                key => new VirtualFunctionProvider(m_sourceAssetId, key));
            m_partialStructProviders = ReloadLocalProviders(m_partialStructProviders, loaded ? ShaderInterfaceReflectionUtils.GetPartialStructKeys(reflection) : null,
                key => new PartialStructProvider(m_sourceAssetId, key));
            m_propertyReferenceProviders = ReloadLocalProviders(m_propertyReferenceProviders, loaded ? ShaderInterfaceReflectionUtils.GetPropertyKeys(shader) : null,
                key => new PropertyReferenceProvider(m_sourceAssetId, key));
        }

        static List<IProvider<T>> ReloadLocalProviders<T>(List<IProvider<T>> providers, List<string> keys, Func<string, IProvider<T>> create) where T : IDefinition
        {
            List<IProvider<T>> remaining = providers != null ? new(providers) : new();
            if (keys == null)
            {
                foreach (var provider in remaining)
                    provider.Reload();
                return remaining;
            }

            List<IProvider<T>> reconciled = new();
            foreach (var key in keys)
            {
                var index = remaining.FindIndex(p => p.Info.ProviderKey == key);
                if (index < 0)
                {
                    reconciled.Add(create(key));
                    continue;
                }
                var kept = remaining[index];
                remaining.RemoveAt(index);
                kept.Reload();
                reconciled.Add(kept);
            }
            return reconciled;
        }

        public void CopyStateFrom(IProvider source)
        {
            if (source is not ShaderInterfaceProvider other)
                return;
            EnsureLoaded();
            CopyStates(m_virtualFunctionProviders, other.VirtualFunctionProviders);
            CopyStates(m_partialStructProviders, other.PartialStructProviders);
            CopyStates(m_propertyReferenceProviders, other.PropertyReferenceProviders);
        }

        static void CopyStates<T>(List<IProvider<T>> providers, IReadOnlyList<IProvider<T>> sources) where T : IDefinition
        {
            foreach (var provider in providers)
            {
                foreach (var source in sources)
                {
                    if (source.Info.ProviderKey == provider.Info.ProviderKey)
                    {
                        provider.CopyStateFrom(source);
                        break;
                    }
                }
            }
        }

        public IProvider Clone()
        {
            var clone = (ShaderInterfaceProvider)MemberwiseClone();
            clone.m_virtualFunctionProviders = CloneAll(m_virtualFunctionProviders);
            clone.m_partialStructProviders = CloneAll(m_partialStructProviders);
            clone.m_propertyReferenceProviders = CloneAll(m_propertyReferenceProviders);
            return clone;
        }

        static List<IProvider<T>> CloneAll<T>(List<IProvider<T>> providers) where T : IDefinition
        {
            List<IProvider<T>> clones = new();
            if (providers != null)
                foreach (var provider in providers)
                    clones.Add((IProvider<T>)provider.Clone());
            return clones;
        }
    }
}
