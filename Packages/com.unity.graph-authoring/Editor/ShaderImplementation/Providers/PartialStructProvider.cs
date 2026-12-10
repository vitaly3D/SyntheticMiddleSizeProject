using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    internal class PartialStructProvider : IProvider<IPartialStruct>
    {
        [Serializable]
        internal struct CustomField
        {
            public string Name;
            public string TypeName;
            public string Semantic;

            internal CustomField(string name, string typeName, string semantic = null)
            {
                Name = name;
                TypeName = typeName;
                Semantic = semantic ?? string.Empty;
            }
        }

        internal static readonly ImmutableArray<string> kCustomFieldTypes = ImmutableArray.Create("float", "float2", "float3", "float4", "half", "half2", "half3", "half4");

        public ProviderInfo Info => new(m_qualifiedName);

        public GUID AssetID => m_sourceAssetId;
        public bool IsValid => Definition is { IsValid: true };

        public IPartialStruct Definition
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
        string m_qualifiedName;

        [SerializeField]
        List<CustomField> m_customFields = new();

        [NonSerialized]
        IPartialStruct m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        IReadOnlyList<Message> m_sourceMessages;

        [NonSerialized]
        bool m_loadAttempted;

        [NonSerialized]
        IPartialStruct m_source;

        internal PartialStructProvider(GUID assetID, string qualifiedName)
        {
            m_sourceAssetId = assetID;
            m_qualifiedName = qualifiedName;
        }

        internal IReadOnlyList<IShaderField> SourceFields
        {
            get
            {
                EnsureLoaded();
                return m_source != null ? new List<IShaderField>(m_source.Fields) : new List<IShaderField>();
            }
        }

        internal IReadOnlyList<CustomField> CustomFields => new List<CustomField>(m_customFields);

        internal void SetCustomFields(IEnumerable<CustomField> fields)
        {
            EnsureLoaded();
            m_customFields = new List<CustomField>(fields);
            BuildDefinition();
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
            m_source = ShaderInterfaceReflectionUtils.TryFindPartialStruct(m_sourceAssetId, m_qualifiedName, out var reflected, out var reflection)
                ? ShaderInterfaceReflectionUtils.ToPartialStruct(reflected, reflection, m_sourceAssetId, messages)
                : null;
            if (m_source == null)
                messages.Add(ShaderReflectionUtils.NotFound("partial struct", m_qualifiedName, m_sourceAssetId));
            m_sourceMessages = messages;
            BuildDefinition();
        }

        void BuildDefinition()
        {
            List<Message> messages = new(m_sourceMessages);
            m_messages = messages;
            if (m_source == null || !m_source.IsValid)
            {
                m_definition = null;
                return;
            }

            List<IShaderField> fields = new(m_source.Fields);
            foreach (var custom in m_customFields)
            {
                var problem = ProblemWith(custom, fields);
                if (problem != null)
                    messages.Add(new Message($"Custom field '{custom.Name}' {problem}", MessageSeverity.Error));
                else
                    fields.Add(new ShaderStructField(custom.Name, new ShaderType(custom.TypeName), custom.Semantic));
            }

            m_definition = new ShaderPartialStruct(m_source.Name, m_source.Namespace, fields, m_source.Passes, m_source.Presentation);
        }

        static string ProblemWith(CustomField custom, List<IShaderField> fields)
        {
            if (!HLSLIdentifiers.IsIdentifier(custom.Name))
                return "isn't a valid identifier.";
            if (HLSLIdentifiers.IsKeyword(custom.Name))
                return "is an HLSL keyword.";
            if (!kCustomFieldTypes.Contains(custom.TypeName))
                return $"has type '{custom.TypeName}', but custom fields can only be {string.Join(", ", kCustomFieldTypes)}.";
            if (!string.IsNullOrEmpty(custom.Semantic) && !HLSLIdentifiers.IsIdentifier(custom.Semantic))
                return $"has semantic '{custom.Semantic}', which isn't a valid identifier.";
            if (fields.Exists(f => f.Name == custom.Name))
                return "has the same name as another field.";
            if (!string.IsNullOrEmpty(custom.Semantic)
                && fields.Find(f => f is IShaderStructField other && string.Equals(other.Semantic, custom.Semantic, StringComparison.OrdinalIgnoreCase)) is { } clash)
                return $"has the same semantic as field '{clash.Name}'.";
            return null;
        }

        public void CopyStateFrom(IProvider source)
        {
            if (source is not PartialStructProvider other)
                return;
            EnsureLoaded();
            m_customFields = new List<CustomField>(other.m_customFields);
            BuildDefinition();
        }

        public IProvider Clone()
        {
            var clone = (PartialStructProvider)MemberwiseClone();
            clone.m_customFields = new List<CustomField>(m_customFields);
            return clone;
        }
    }
}
