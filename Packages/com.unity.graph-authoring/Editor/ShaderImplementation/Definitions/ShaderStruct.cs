using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderStruct : IFieldCollection
    {
        FunctionPresentationData Presentation { get; }

        string IDefinition.DedupeKey => "struct:" + ShaderObjectUtils.QualifyName(this);
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderStruct shaderStruct && ShaderObjectUtils.AreDuplicates(this, shaderStruct);
    }

    internal interface IShaderStructField : IShaderField
    {
        string Semantic { get; }

        IEnumerable<IShaderPass> Passes => ImmutableArray<IShaderPass>.Empty;

        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderStructField field && field.Name == Name && field.Semantic == Semantic
            && ShaderObjectUtils.QualifyName(field.ShaderType) == ShaderObjectUtils.QualifyName(ShaderType);
    }

    internal readonly struct ShaderStruct : IShaderStruct
    {
        public bool IsValid { get; }
        public string Name { get; }
        public IEnumerable<string> Namespace { get; }
        public IEnumerable<IShaderField> Fields { get; }
        public bool HasExternalDefinition { get; }
        public IEnumerable<IDefinition> Dependencies { get; }
        public FunctionPresentationData Presentation { get; }

        internal ShaderStruct(string name, IEnumerable<string> namespaces, IEnumerable<IShaderField> fields, bool hasExternalDefinition = false,
            IEnumerable<IDefinition> dependencies = null, FunctionPresentationData presentation = default)
        {
            IsValid = true;
            Name = name;
            Namespace = namespaces?.ToImmutableArray() ?? ImmutableArray<string>.Empty;
            Fields = fields?.ToImmutableArray() ?? ImmutableArray<IShaderField>.Empty;
            HasExternalDefinition = hasExternalDefinition;
            Dependencies = dependencies?.ToImmutableArray() ?? ImmutableArray<IDefinition>.Empty;
            // Resolve reads this struct, so every other property is set first.
            Presentation = default;
            Presentation = FunctionPresentationData.Resolve(presentation, this);
        }
    }

    internal readonly struct ShaderStructField : IShaderStructField
    {
        public bool IsValid { get; }
        public string Name { get; }
        public bool IsInput => false;
        public bool IsOutput => false;
        public IShaderType ShaderType { get; }
        public string Semantic { get; }
        public FieldProductionData Production { get; }
        public FieldPresentationData Presentation { get; }
        public IEnumerable<IShaderPass> Passes { get; }

        internal ShaderStructField(string name, IShaderType shaderType, string semantic, IEnumerable<IShaderPass> passes = null, FieldPresentationData presentation = default,
            FieldProductionData production = default)
        {
            IsValid = true;
            Name = name;
            ShaderType = shaderType;
            Semantic = semantic ?? string.Empty;
            Production = production;
            Presentation = FieldPresentationData.Resolve(presentation, name);
            Passes = passes?.ToImmutableArray() ?? ImmutableArray<IShaderPass>.Empty;
        }
    }
}
