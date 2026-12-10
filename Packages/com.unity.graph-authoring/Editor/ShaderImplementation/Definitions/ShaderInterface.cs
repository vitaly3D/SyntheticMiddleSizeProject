using System.Collections.Generic;
using System.Collections.Immutable;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Its Fields are the interface's properties.
    internal interface IShaderInterface : IFieldCollection
    {
        GUID BaseShaderAssetID { get; }
        IEnumerable<IShaderPass> Passes { get; }
        IEnumerable<IVirtualFunction> VirtualFunctions { get; }
        IEnumerable<IPartialStruct> PartialStructs { get; }

        string IDefinition.DedupeKey => "interface:" + ShaderObjectUtils.QualifyName(this);
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderInterface shaderInterface && ShaderObjectUtils.AreDuplicates(this, shaderInterface);
    }

    internal readonly struct ShaderInterface : IShaderInterface
    {
        public bool IsValid { get; }
        public string Name { get; }
        public GUID BaseShaderAssetID { get; }
        public IEnumerable<IShaderPass> Passes { get; }
        public IEnumerable<IVirtualFunction> VirtualFunctions { get; }
        public IEnumerable<IPartialStruct> PartialStructs { get; }
        public IEnumerable<IShaderField> Fields { get; }

        internal ShaderInterface(string name, GUID baseShaderAssetID, IEnumerable<IShaderPass> passes, IEnumerable<IVirtualFunction> virtualFunctions,
            IEnumerable<IPartialStruct> partialStructs, IEnumerable<IShaderField> fields)
        {
            IsValid = true;
            Name = name;
            BaseShaderAssetID = baseShaderAssetID;
            Passes = passes?.ToImmutableArray() ?? ImmutableArray<IShaderPass>.Empty;
            VirtualFunctions = virtualFunctions?.ToImmutableArray() ?? ImmutableArray<IVirtualFunction>.Empty;
            PartialStructs = partialStructs?.ToImmutableArray() ?? ImmutableArray<IPartialStruct>.Empty;
            Fields = fields?.ToImmutableArray() ?? ImmutableArray<IShaderField>.Empty;
        }
    }
}
