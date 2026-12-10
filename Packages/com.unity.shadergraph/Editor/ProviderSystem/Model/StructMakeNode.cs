using System;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    [HasDependencies(typeof(ProviderNode.MinimalProviderNode))]
    internal class StructMakeNode : AbstractStructNode
    {
        internal override string shortName => "Make";

        private protected override SlotLayout slotLayout => SlotLayout.FieldsAsInputs;

        public StructMakeNode()
        {
            name = "Struct Make";
        }
    }
}
