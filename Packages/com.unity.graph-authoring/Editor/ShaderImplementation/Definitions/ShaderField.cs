using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderField : IDefinition
    {
        bool IsInput { get; }
        bool IsOutput { get; }
        IShaderType ShaderType { get; }

        FieldProductionData Production => default;
        FieldPresentationData Presentation { get; }

        bool IDefinition.HasExternalDefinition => true;
        string IDefinition.DedupeKey => "field:" + Name;
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderField field && field.Name == Name && ShaderObjectUtils.QualifyName(field.ShaderType) == ShaderObjectUtils.QualifyName(ShaderType);
    }

    internal interface IFieldCollection : IDefinition
    {
        IEnumerable<IShaderField> Fields { get; }
    }

    internal readonly struct ShaderField : IShaderField
    {
        public bool IsValid { get; }
        public string Name { get; }
        public bool IsInput { get; }
        public bool IsOutput { get; }
        public IShaderType ShaderType { get; }
        public FieldProductionData Production { get; }
        public FieldPresentationData Presentation { get; }

        internal ShaderField(string name, bool isInput, bool isOutput, IShaderType shaderType, FieldProductionData production = default, FieldPresentationData presentation = default)
        {
            IsValid = true;
            Name = name;
            IsInput = isInput;
            IsOutput = isOutput;
            ShaderType = shaderType;
            Production = production;
            Presentation = FieldPresentationData.Resolve(presentation, name);
        }
    }
}
