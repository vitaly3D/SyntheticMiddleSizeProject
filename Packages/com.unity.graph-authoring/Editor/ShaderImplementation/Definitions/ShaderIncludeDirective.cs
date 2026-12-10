using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IShaderIncludeDirective : IDefinition
    {
        GUID AssetID { get; }

        string IDefinition.DedupeKey => "include:" + AssetID;
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderIncludeDirective include && include.AssetID == AssetID;
    }

    internal readonly struct ShaderIncludeDirective : IShaderIncludeDirective
    {
        public bool IsValid { get; }
        public string Name { get; }
        public GUID AssetID { get; }

        internal ShaderIncludeDirective(GUID assetID)
        {
            IsValid = assetID != default;
            Name = assetID.ToString();
            AssetID = assetID;
        }
    }
}
