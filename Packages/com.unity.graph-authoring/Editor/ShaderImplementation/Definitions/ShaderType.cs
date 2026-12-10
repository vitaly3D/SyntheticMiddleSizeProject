using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderType : IDefinition
    {
        string IDefinition.DedupeKey => "type:" + ShaderObjectUtils.QualifyName(this);
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderType type && ShaderObjectUtils.QualifyName(type) == ShaderObjectUtils.QualifyName(this);
    }

    // TODO(SVFXG-869): ShaderType to provide more robust typing information and improved type handling.
    internal readonly struct ShaderType : IShaderType
    {
        public bool IsValid { get; }
        public string Name { get; }
        public IEnumerable<string> Namespace { get; }

        internal ShaderType(string name, IEnumerable<string> namespaces = null)
        {
            IsValid = true;
            Name = name;
            Namespace = namespaces?.ToImmutableArray() ?? ImmutableArray<string>.Empty;
        }
    }
}
