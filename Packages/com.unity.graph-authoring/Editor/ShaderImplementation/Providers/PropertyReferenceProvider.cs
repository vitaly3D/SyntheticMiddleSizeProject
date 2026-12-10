using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    internal class PropertyReferenceProvider : IProvider<IShaderProperty>
    {
        public ProviderInfo Info => new(m_uniformName);

        public GUID AssetID => m_sourceAssetId;
        public bool IsValid => Definition is { IsValid: true };

        public IShaderProperty Definition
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

        [SerializeField]
        GUID m_sourceAssetId;

        [SerializeField]
        string m_uniformName;

        [NonSerialized]
        IShaderProperty m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        bool m_loadAttempted;

        internal PropertyReferenceProvider(GUID assetID, string uniformName)
        {
            m_sourceAssetId = assetID;
            m_uniformName = uniformName;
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
            m_definition = ShaderInterfaceReflectionUtils.TryFindProperty(m_sourceAssetId, m_uniformName, out var index, out var shader)
                ? ShaderInterfaceReflectionUtils.ToShaderProperty(index, shader, messages)
                : null;
            if (m_definition == null)
                messages.Add(ShaderReflectionUtils.NotFound("property", m_uniformName, m_sourceAssetId));
            m_messages = messages;
        }

        public IProvider Clone() => (PropertyReferenceProvider)MemberwiseClone();
    }
}
