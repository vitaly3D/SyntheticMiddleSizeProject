using System;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    [HasDependencies(typeof(ProviderNode.MinimalProviderNode))]
    internal class StructCompositeNode : AbstractStructNode
    {
        internal override string shortName => "Composite";

        private protected override SlotLayout slotLayout => SlotLayout.FieldsAsInputsAndOutputs;

        public StructCompositeNode()
        {
            name = "Struct Composite";
        }
    }
}
