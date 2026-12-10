using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    internal class PropertyReferenceNode : AbstractProviderNode<IShaderProperty>
    {
        internal const int kOutputSlotId = 0;

        private protected override string missingProviderMessage => NotDeclaredMessage("property");

        public override bool hasPreview => false;

        public override bool canSetPrecision => false;

        public PropertyReferenceNode()
        {
            name = "Property Reference";
        }

        private protected override bool TryFind(ShaderInterfaceProvider shaderInterface, string key, out IProvider<IShaderProperty> provider)
            => shaderInterface.TryGetPropertyReferenceProvider(key, out provider);

        private protected override string DisplayNameOf(IShaderProperty definition) => definition.Presentation.DisplayName;

        private protected override void AddSearchTerms(IShaderProperty definition, List<string> terms)
        {
            terms.Add("property");
            terms.Add("reference");
            terms.Add("uniform");
            terms.Add(definition.Name);
        }

        private protected override string TooltipFor(IShaderProperty definition) => definition.Presentation.Tooltip;

        private protected override void BuildSlots(IShaderProperty definition)
            => ProviderSlotUtils.Apply(this, new[] { HeaderUtils.MakeSlotFromField(definition, kOutputSlotId, SlotType.Output) });

        internal override IShaderField FieldOf(MaterialSlot slot) => Provider is { IsValid: true } provider ? provider.Definition : null;

        protected internal override string GetOutputForSlot(SlotReference fromSocketRef, ConcreteSlotValueType valueType, GenerationMode generationMode)
            => ProviderSlotUtils.DefaultValueOf(this, fromSocketRef, generationMode);
    }
}
