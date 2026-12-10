namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // An empty name stands for the subshader itself, for things declared outside any pass.
    internal interface IShaderPass : IDefinition
    {
        int SubShaderIndex { get; }

        string IDefinition.DedupeKey => $"pass:{SubShaderIndex}:{Name}";
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderPass pass && pass.SubShaderIndex == SubShaderIndex && pass.Name == Name;
    }

    internal readonly struct ShaderPass : IShaderPass
    {
        public bool IsValid { get; }
        public string Name { get; }
        public int SubShaderIndex { get; }

        internal ShaderPass(string name, int subShaderIndex)
        {
            IsValid = true;
            Name = name ?? string.Empty;
            SubShaderIndex = subShaderIndex;
        }
    }
}
