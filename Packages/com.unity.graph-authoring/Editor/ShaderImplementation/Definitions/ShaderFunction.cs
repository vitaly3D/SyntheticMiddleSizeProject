using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderFunction : IFieldCollection
    {
        IShaderType ReturnType { get; }
        string FunctionBody { get; }
        IEnumerable<IShaderField> Parameters { get; }

        // The body of a generated function: the value each output receives, keyed by output name.
        IReadOnlyDictionary<string, ShaderArgument> OutputArguments => null;
        IEnumerable<IShaderField> IFieldCollection.Fields => Parameters;

        FunctionProductionData Production => default;
        FunctionPresentationData Presentation { get; }

        string IDefinition.DedupeKey => "function:" + ShaderObjectUtils.QualifySignature(this);
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderFunction function && ShaderObjectUtils.AreDuplicates(this, function);
    }

    internal readonly struct ShaderFunction : IShaderFunction
    {
        public bool IsValid { get; }
        public string Name { get; }
        public IShaderType ReturnType { get; }
        public string FunctionBody { get; }
        public IEnumerable<string> Namespace { get; }
        public IEnumerable<IShaderField> Parameters { get; }
        public bool HasExternalDefinition { get; }
        public IEnumerable<IDefinition> Dependencies { get; }
        public IReadOnlyDictionary<string, ShaderArgument> OutputArguments { get; }
        public FunctionProductionData Production { get; }
        public FunctionPresentationData Presentation { get; }

        internal ShaderFunction(string name, IEnumerable<string> namespaces, IEnumerable<IShaderField> parameters, IShaderType returnType, string functionBody, bool hasExternalDefinition = false, IEnumerable<IDefinition> dependencies = null, IReadOnlyDictionary<string, ShaderArgument> outputArguments = null, FunctionProductionData production = default, FunctionPresentationData presentation = default)
        {
            IsValid = true;
            Name = name;
            ReturnType = returnType;
            FunctionBody = functionBody;

            Parameters = parameters?.ToImmutableArray() ?? ImmutableArray<IShaderField>.Empty;
            Namespace = namespaces?.ToImmutableArray() ?? ImmutableArray<string>.Empty;
            HasExternalDefinition = hasExternalDefinition;
            Dependencies = dependencies?.ToImmutableArray() ?? ImmutableArray<IDefinition>.Empty;
            OutputArguments = outputArguments?.ToImmutableDictionary();
            Production = production;
            // Resolve reads this function, so every other property is set first.
            Presentation = default;
            Presentation = FunctionPresentationData.Resolve(presentation, this);
        }
    }
}
