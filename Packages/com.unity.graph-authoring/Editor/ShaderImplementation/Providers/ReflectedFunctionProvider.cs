using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    [MovedFrom(false, "UnityEditor.ShaderGraph.ProviderSystem", "Unity.ShaderGraph.Editor")]
    internal class ReflectedFunctionProvider : IProvider<IShaderFunction>
    {
        public ProviderInfo Info
        {
            get
            {
                EnsureLoaded();
                return m_definition != null ? m_info : new ProviderInfo(m_providerKey, m_version, null, 0);
            }
        }

        public GUID AssetID => m_sourceAssetId;
        public bool IsValid => Definition is { IsValid: true };

        public IShaderFunction Definition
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
        string m_providerKey;

        [SerializeField]
        string m_version;

        [NonSerialized]
        IShaderFunction m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        bool m_loadAttempted;

        [NonSerialized]
        ProviderInfo m_info;

        internal ReflectedFunctionProvider(GUID assetID, string providerKey, string version = null)
        {
            m_sourceAssetId = assetID;
            m_providerKey = providerKey;
            m_version = version;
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
            m_definition = ShaderReflectionUtils.TryFindReflectedFunction(m_sourceAssetId, m_providerKey, m_version, out var reflected)
                ? ShaderReflectionUtils.ToShaderFunction(reflected, m_sourceAssetId, messages, out m_info)
                : null;
            var requested = string.IsNullOrEmpty(m_version) ? ProviderInfo.kUnversioned : m_version;
            if (m_definition == null)
                messages.Add(ShaderReflectionUtils.NotFound("function", m_providerKey, m_sourceAssetId));
            else if (requested != m_info.Version)
                messages.Add(new Message($"Version '{requested}' of '{m_providerKey}' wasn't found, so version '{m_info.Version}' is used.", MessageSeverity.Warning));
            m_messages = messages;
        }

        public IProvider Clone() => (ReflectedFunctionProvider)MemberwiseClone();
    }
}
