using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    internal class VirtualFunctionProvider : IProvider<IVirtualFunction>
    {
        public ProviderInfo Info => new(m_providerKey);

        public GUID AssetID => m_sourceAssetId;
        public bool IsValid => Definition is { IsValid: true };

        public IVirtualFunction Definition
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

        internal bool CanCallBase => IsValid && !m_definition.IsPureVirtual;

        internal bool EnsureBaseCall
        {
            get => m_ensureBaseCall;
            set
            {
                EnsureLoaded();
                m_ensureBaseCall = value;
                BuildDefinition();
            }
        }

        [SerializeField]
        GUID m_sourceAssetId;

        [SerializeField]
        string m_providerKey;

        [SerializeField]
        bool m_ensureBaseCall = true;

        [NonSerialized]
        IVirtualFunction m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        bool m_loadAttempted;

        [NonSerialized]
        IVirtualFunction m_source;

        internal VirtualFunctionProvider(GUID assetID, string providerKey)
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
            m_source = ShaderInterfaceReflectionUtils.TryFindVirtualFunction(m_sourceAssetId, m_providerKey, out var reflected, out var reflection)
                ? ShaderInterfaceReflectionUtils.ToVirtualFunction(reflected, reflection, m_sourceAssetId, messages)
                : null;
            if (m_source == null)
                messages.Add(ShaderReflectionUtils.NotFound("virtual function", m_providerKey, m_sourceAssetId));
            m_messages = messages;
            BuildDefinition();
        }

        void BuildDefinition()
        {
            m_definition = m_source != null ? new ShaderVirtualFunction(m_source, m_source.IsPureVirtual, m_source.Passes, m_ensureBaseCall && !m_source.IsPureVirtual) : null;
        }

        public void CopyStateFrom(IProvider source)
        {
            if (source is VirtualFunctionProvider other)
                EnsureBaseCall = other.m_ensureBaseCall;
        }

        public IProvider Clone() => (VirtualFunctionProvider)MemberwiseClone();
    }
}
