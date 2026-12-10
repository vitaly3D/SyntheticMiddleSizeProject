using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    internal abstract class AbstractVirtualFunctionNode : AbstractProviderNode<IVirtualFunction>
    {
        internal const string kNoContextLabel = "No Context";

        private protected abstract SlotLayout slotLayout { get; }

        private protected override string missingProviderMessage => NotDeclaredMessage("virtual function");

        public override bool hasPreview => false;

        public override bool canSetPrecision => false;

        public override string documentationURL => Provider?.Definition?.Presentation.HelpUrl is { Length: > 0 } url ? url : base.documentationURL;

        internal static string ContextOf(IVirtualFunction definition) => definition.Presentation.Context ?? string.Empty;

        internal static string ContextLabel(string context) => string.IsNullOrEmpty(context) ? kNoContextLabel : context;

        internal static bool HasBase(IVirtualFunction definition) => !definition.IsPureVirtual;

        internal static List<AbstractVirtualFunctionNode> NodesFor(IVirtualFunction definition)
        {
            List<AbstractVirtualFunctionNode> nodes = new() { new VirtualFunctionInputNode() };
            if (HasBase(definition))
                nodes.Add(new VirtualFunctionBaseNode());
            return nodes;
        }

        private protected override bool TryFind(ShaderInterfaceProvider shaderInterface, string key, out IProvider<IVirtualFunction> provider)
            => shaderInterface.TryGetVirtualFunctionProvider(key, out provider);

        private protected override string DisplayNameOf(IVirtualFunction definition) => definition.Presentation.DisplayName;

        private protected override void AddSearchTerms(IVirtualFunction definition, List<string> terms)
        {
            terms.Add("virtual function");
            terms.Add(ContextOf(definition));
            terms.AddRange(definition.Presentation.SearchTerms ?? Array.Empty<string>());
        }

        private protected override string TooltipFor(IVirtualFunction definition) => definition.Presentation.Tooltip;

        private protected override void BuildSlots(IVirtualFunction definition) => ProviderSlotUtils.Rebuild(this, definition, slotLayout);

        protected internal override string GetOutputForSlot(SlotReference fromSocketRef, ConcreteSlotValueType valueType, GenerationMode generationMode)
            => ProviderSlotUtils.DefaultValueOf(this, fromSocketRef, generationMode);
    }
}
