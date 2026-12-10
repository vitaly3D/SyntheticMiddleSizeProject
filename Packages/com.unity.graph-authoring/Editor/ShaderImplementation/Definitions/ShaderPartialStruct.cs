using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IPartialStruct : IShaderStruct
    {
        IEnumerable<IShaderPass> Passes => ImmutableArray<IShaderPass>.Empty;
    }

    internal readonly struct ShaderPartialStruct : IPartialStruct
    {
        public bool IsValid { get; }
        public string Name { get; }
        public IEnumerable<string> Namespace { get; }
        public IEnumerable<IShaderField> Fields { get; }
        public IEnumerable<IShaderPass> Passes { get; }
        public FunctionPresentationData Presentation { get; }

        internal ShaderPartialStruct(string name, IEnumerable<string> namespaces, IEnumerable<IShaderField> fields, IEnumerable<IShaderPass> passes = null,
            FunctionPresentationData presentation = default)
        {
            IsValid = true;
            Name = name;
            Namespace = namespaces?.ToImmutableArray() ?? ImmutableArray<string>.Empty;
            Fields = fields?.ToImmutableArray() ?? ImmutableArray<IShaderField>.Empty;
            Passes = passes?.ToImmutableArray() ?? ImmutableArray<IShaderPass>.Empty;
            // Resolve reads this struct, so every other property is set first.
            Presentation = default;
            Presentation = FunctionPresentationData.Resolve(presentation, this);
        }
    }
}
