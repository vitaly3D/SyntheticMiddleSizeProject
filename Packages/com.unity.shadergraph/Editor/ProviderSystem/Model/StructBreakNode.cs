using System;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    [HasDependencies(typeof(ProviderNode.MinimalProviderNode))]
    internal class StructBreakNode : AbstractStructNode
    {
        internal override string shortName => "Break";

        private protected override SlotLayout slotLayout => SlotLayout.FieldsAsOutputs;

        public StructBreakNode()
        {
            name = "Struct Break";
        }
    }
}
