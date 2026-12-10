using UnityEngine.Rendering;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderProperty : IShaderField
    {
        // Differs from Name when [Uniform] names the uniform.
        string PropertyName { get; }
        ShaderPropertyType PropertyType { get; }
        string ConstantBuffer { get; }

        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderProperty property && property.Name == Name && property.ConstantBuffer == ConstantBuffer
            && ShaderObjectUtils.QualifyName(property.ShaderType) == ShaderObjectUtils.QualifyName(ShaderType)
            && property.PropertyName == PropertyName && property.PropertyType == PropertyType;
    }

    internal readonly struct ShaderProperty : IShaderProperty
    {
        public bool IsValid { get; }
        public string Name { get; }
        public bool IsInput => false;
        public bool IsOutput => false;
        public IShaderType ShaderType { get; }
        public string PropertyName { get; }
        public ShaderPropertyType PropertyType { get; }
        public string ConstantBuffer { get; }
        public FieldProductionData Production { get; }
        public FieldPresentationData Presentation { get; }

        internal ShaderProperty(string name, IShaderType shaderType, string propertyName, ShaderPropertyType propertyType, string constantBuffer,
            FieldProductionData production = default, FieldPresentationData presentation = default)
        {
            IsValid = true;
            Name = name;
            ShaderType = shaderType;
            PropertyName = propertyName;
            PropertyType = propertyType;
            ConstantBuffer = constantBuffer ?? string.Empty;
            Production = production;
            Presentation = FieldPresentationData.Resolve(presentation, name);
        }
    }
}
