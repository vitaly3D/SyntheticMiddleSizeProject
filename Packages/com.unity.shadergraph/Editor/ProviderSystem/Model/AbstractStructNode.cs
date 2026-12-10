using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    [Serializable]
    internal abstract class AbstractStructNode : AbstractProviderNode<IShaderStruct>, IGeneratesBodyCode, IGeneratesFunction
    {
        private protected abstract SlotLayout slotLayout { get; }

        private protected override string missingProviderMessage => isLocal ? NotDeclaredMessage("struct") : base.missingProviderMessage;

        public override bool hasPreview => false;

        public override bool canSetPrecision => false;

        public override string documentationURL => Provider?.Definition?.Presentation.HelpUrl is { Length: > 0 } url ? url : base.documentationURL;

        internal static List<AbstractStructNode> CreateNodes()
            => new() { new StructMakeNode(), new StructBreakNode(), new StructCompositeNode() };

        internal override IEnumerable<AbstractMaterialNode> ConversionTargets()
        {
            List<AbstractMaterialNode> targets = new();
            if (isOrphaned)
                return targets;
            foreach (var node in CreateNodes())
            {
                if (node.GetType() == GetType())
                    continue;
                node.InitializeFromNode(this);
                targets.Add(node);
            }
            return targets;
        }

        internal static AbstractStructNode NodeConnectingTo(MaterialSlot slot) => slot.isOutputSlot ? new StructBreakNode() : new StructMakeNode();

        private protected override bool TryFind(ShaderInterfaceProvider shaderInterface, string key, out IProvider<IShaderStruct> provider)
        {
            var found = shaderInterface.TryGetPartialStructProvider(key, out var partialStruct);
            provider = partialStruct;
            return found;
        }

        private protected override string DisplayNameOf(IShaderStruct definition) => definition.Presentation.DisplayName;

        private protected override string TooltipFor(IShaderStruct definition) => definition.Presentation.Tooltip;

        private protected override void AddSearchTerms(IShaderStruct definition, List<string> terms)
        {
            if (definition is IPartialStruct)
                terms.Add("partial struct");
            terms.Add("struct");
            if (definition.Presentation.SearchTerms != null)
                terms.AddRange(definition.Presentation.SearchTerms);
        }

        private protected override void BuildSlots(IShaderStruct definition) => ProviderSlotUtils.Rebuild(this, definition, slotLayout);

        // A struct starts at zero where no struct comes in, which a struct with textures, samplers or buffers can't do.
        private protected override void AddNodeMessages(IProvider<IShaderStruct> provider, List<NodeMessage> messages)
        {
            if (owner == null || provider is not { IsValid: true } || StructInput() is { isConnected: true })
                return;
            List<string> found = new();
            AddFieldsThatCantBeZeroed(provider.Definition, string.Empty, found, new HashSet<string>());
            if (found.Count == 0)
                return;
            var remedy = StructInput() != null ? "Connect a struct to its struct input." : "Use a Composite node with a struct connected instead.";
            messages.Add(new NodeMessage(null, $"'{ShaderObjectUtils.QualifyName(provider.Definition)}' can't start at zero, since {string.Join(", ", found)} can't be zeroed. {remedy}",
                MessageType.Error));
        }

        MaterialSlot StructInput()
        {
            foreach (var slot in this.GetSlots<MaterialSlot>())
            {
                if (slot.isInputSlot && slot.shaderOutputName == ProviderSlotUtils.kStructSlotName)
                    return slot;
            }
            return null;
        }

        // Through the structs the interface or the library declares; HLSL's own types aren't looked up, and other types are left to the compiler.
        void AddFieldsThatCantBeZeroed(IShaderStruct definition, string path, List<string> found, HashSet<string> visited)
        {
            if (!visited.Add(ShaderObjectUtils.QualifyName(definition)))
                return;
            foreach (var field in definition.Fields)
            {
                var typeName = ShaderObjectUtils.QualifyName(field.ShaderType);
                if (HeaderUtils.IsResourceType(field.ShaderType.Name))
                    found.Add($"'{path}{field.Name}' ({typeName})");
                else if (!HLSLIdentifiers.IsKeyword(field.ShaderType.Name) && owner.TryGetStructProvider(typeName, out var nested) && nested.IsValid)
                    AddFieldsThatCantBeZeroed(nested.Definition, path + field.Name + ".", found, visited);
            }
        }

        // Local structs don't generate code yet.
        protected internal override string GetOutputForSlot(SlotReference fromSocketRef, ConcreteSlotValueType valueType, GenerationMode generationMode)
            => isLocal ? ProviderSlotUtils.DefaultValueOf(this, fromSocketRef, generationMode) : base.GetOutputForSlot(fromSocketRef, valueType, generationMode);

        public void GenerateNodeCode(ShaderStringBuilder sb, GenerationMode generationMode)
        {
            if (isOrphaned || isLocal)
                return;

            MaterialSlot structInput = null;
            MaterialSlot structOutput = null;
            List<MaterialSlot> fieldInputs = new();
            List<MaterialSlot> fieldOutputs = new();
            foreach (var slot in this.GetSlots<MaterialSlot>())
            {
                bool isStruct = slot.shaderOutputName == ProviderSlotUtils.kStructSlotName;
                if (slot.isInputSlot && isStruct)
                    structInput = slot;
                else if (slot.isInputSlot)
                    fieldInputs.Add(slot);
                else if (isStruct)
                    structOutput = slot;
                else
                    fieldOutputs.Add(slot);
            }

            var typeName = ShaderObjectUtils.QualifyName(Provider.Definition);
            var value = structOutput != null ? GetVariableNameForSlot(structOutput.id) : GetVariableNameForNode();
            var initialValue = structInput != null ? GetSlotValue(structInput.id, generationMode) : $"({typeName})0";
            sb.AppendLine($"{typeName} {value} = {initialValue};");
            foreach (var slot in fieldInputs)
            {
                // An unconnected field keeps the incoming struct's value.
                if (structInput != null && !slot.isConnected)
                    continue;
                var fieldValue = GetSlotValue(slot.id, generationMode);
                if (slot.bareResource) // Texture/Sampler slots are normally 'Unity' wrapper structures
                    fieldValue += slot is SamplerStateMaterialSlot ? ".samplerstate" : ".tex";
                sb.AppendLine($"{value}.{slot.shaderOutputName} = {fieldValue};");
            }
            foreach (var slot in fieldOutputs)
                sb.AppendLine($"{slot.ToShaderType()} {GetVariableNameForSlot(slot.id)} = {value}.{slot.shaderOutputName};");
        }

        // A library struct is defined by its include.
        public void GenerateNodeFunction(FunctionRegistry registry, GenerationMode generationMode)
        {
            if (isOrphaned || isLocal)
                return;
            foreach (var include in ShaderWriter.Collect(new IDefinition[] { Provider.Definition }).Includes)
                registry.RequiresIncludePath(ShaderWriter.GetIncludePath(include), false);
        }
    }
}
