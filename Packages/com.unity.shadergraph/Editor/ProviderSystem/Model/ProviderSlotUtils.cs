using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    // An unconnected input that has an incoming value (a Base argument, an Output inout, a Composite field) passes it through.
    internal enum SlotLayout
    {
        AsDeclared,
        AsDeclaredPassthrough,

        // Out and inout parameters and the return value, as inputs.
        OutputsAsInputs,

        // In and inout parameters, as outputs.
        InputsAsOutputs,

        // Struct fields, plus the struct itself.
        FieldsAsInputs,
        FieldsAsOutputs,
        FieldsAsInputsAndOutputs,
    }

    static class ProviderSlotUtils
    {
        internal const int kReturnSlotId = 0;

        // Not an identifier, so no field shares it.
        internal const string kStructSlotName = "(struct)";

        internal static void Rebuild(AbstractMaterialNode node, IFieldCollection definition, SlotLayout layout = SlotLayout.AsDeclared)
        {
            var previousIds = PreviousSlotIds(node);
            HashSet<int> usedIds = new();
            List<MaterialSlot> slots = new();

            // Return type is a special case.
            if (layout != SlotLayout.InputsAsOutputs && definition is IShaderFunction function && !ShaderObjectUtils.IsVoid(function.ReturnType))
            {
                usedIds.Add(kReturnSlotId);
                var direction = layout == SlotLayout.OutputsAsInputs ? SlotType.Input : SlotType.Output;
                slots.Add(HeaderUtils.MakeSlotFromField(ShaderObjectUtils.MakeReturnField(function, HeaderUtils.kReturnSlotName), kReturnSlotId, direction));
            }

            List<IShaderField> fields = new();
            if (StructFieldFor(definition, layout) is { } structField)
                fields.Add(structField);
            fields.AddRange(definition.Fields);

            // A new field never takes the id of a field that's gone, which would hand it that field's edges.
            foreach (var (input, output) in previousIds.Values)
            {
                usedIds.Add(input);
                usedIds.Add(output);
            }

            int nextId = kReturnSlotId;
            int NewId()
            {
                while (usedIds.Contains(++nextId));
                usedIds.Add(nextId);
                return nextId;
            }

            foreach (var field in fields)
            {
                if (!previousIds.TryGetValue(field.Name, out var ids))
                    ids = (-1, -1);

                var (asInput, asOutput) = Sides(field, layout);
                if (asInput)
                {
                    var slot = HeaderUtils.MakeSlotFromField(field, ids.input > -1 ? ids.input : NewId(), SlotType.Input);
                    // Instead of a value, an input that passes the incoming value shows its direction.
                    if (PassesIncomingValue(field, layout))
                        slot.CustomBinding = field.IsOutput ? "inout" : "in";
                    slots.Add(slot);
                }
                if (asOutput)
                    slots.Add(HeaderUtils.MakeSlotFromField(field, ids.output > -1 ? ids.output : NewId(), SlotType.Output));
            }

            Apply(node, slots);
        }

        static bool IsStruct(IShaderField field) => field.Name == kStructSlotName;

        static (bool asInput, bool asOutput) Sides(IShaderField field, SlotLayout layout) => layout switch
        {
            SlotLayout.OutputsAsInputs => (field.IsOutput, false),
            SlotLayout.InputsAsOutputs => (false, field.IsInput),
            SlotLayout.FieldsAsInputs => (!IsStruct(field), IsStruct(field)),
            SlotLayout.FieldsAsOutputs => (IsStruct(field), !IsStruct(field)),
            SlotLayout.FieldsAsInputsAndOutputs => (true, true),
            _ => (field.IsInput, field.IsOutput),
        };

        static bool PassesIncomingValue(IShaderField field, SlotLayout layout) => layout switch
        {
            SlotLayout.AsDeclaredPassthrough or SlotLayout.OutputsAsInputs => field.IsInput,
            SlotLayout.FieldsAsInputsAndOutputs => !IsStruct(field),
            _ => false,
        };

        static IShaderField StructFieldFor(IFieldCollection definition, SlotLayout layout)
        {
            if (layout is not (SlotLayout.FieldsAsInputs or SlotLayout.FieldsAsOutputs or SlotLayout.FieldsAsInputsAndOutputs) || definition is not IShaderStruct shaderStruct)
                return null;
            return new ShaderField(kStructSlotName, true, true, new ShaderType(shaderStruct.Name, shaderStruct.Namespace),
                presentation: FieldPresentationData.Resolve(default, shaderStruct.Name));
        }

        // Until a node generates code, nodes downstream read the default values of its outputs.
        internal static string DefaultValueOf(AbstractMaterialNode node, SlotReference slot, GenerationMode generationMode)
            => node.FindOutputSlot<MaterialSlot>(slot.slotId)?.GetDefaultValue(generationMode) ?? string.Empty;

        internal static void Apply(AbstractMaterialNode node, IReadOnlyList<MaterialSlot> slots)
        {
            List<int> order = new();
            foreach (var slot in slots)
            {
                if (slot == null)
                    continue;

                // Space slots are rebuilt rather than updated.
                var kept = node.AddSlot(slot, slot is not SpaceMaterialSlot, slot is not SpaceMaterialSlot);
                // A kept slot doesn't take the new slot's custom binding by itself.
                if (kept != slot && kept.CustomBinding != slot.CustomBinding)
                {
                    kept.CustomBinding = slot.CustomBinding;
                    node.Dirty(ModificationScope.Topological);
                }
                // Outputs hold no user value, so a kept output takes the new default as its value.
                if (kept != slot && kept.isOutputSlot)
                    kept.CopyValuesFrom(slot);
                order.Add(slot.id);
            }

            node.RemoveSlotsNameNotMatching(order, true);
            node.SetSlotOrder(order);
        }

        static Dictionary<string, (int input, int output)> PreviousSlotIds(AbstractMaterialNode node)
        {
            List<MaterialSlot> slots = new();
            node.GetSlots(slots);

            // build a map of parameter names to old slot ids (tuple is to support inout params).
            Dictionary<string, (int input, int output)> ids = new();
            foreach (var slot in slots)
            {
                if (!ids.TryGetValue(slot.shaderOutputName, out var pair))
                    pair = (-1, -1);
                if (slot.isInputSlot)
                    pair.input = slot.id;
                if (slot.isOutputSlot)
                    pair.output = slot.id;
                ids[slot.shaderOutputName] = pair;
            }
            return ids;
        }
    }
}
