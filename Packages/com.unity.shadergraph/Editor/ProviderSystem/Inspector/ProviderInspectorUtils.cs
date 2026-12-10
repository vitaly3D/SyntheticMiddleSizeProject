using System;
using System.Collections.Generic;
using System.Text;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.Drawing;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    static class ProviderInspectorUtils
    {
        const string kClass = "sg-provider-inspector";

        internal static VisualElement AddSection(VisualElement parentElement, string title)
        {
            var section = new VisualElement();
            ProviderStyleSheets.Add(section, ProviderStyleSheets.kProviderInspector);
            var header = new Label(title);
            header.AddToClassList($"{kClass}__header");
            section.Add(header);

            var rows = new VisualElement();
            rows.AddToClassList($"{kClass}__rows");
            section.Add(rows);
            parentElement.Add(section);
            return rows;
        }

        internal static void AddValue(VisualElement section, string label, string value)
        {
            var row = new PropertyRow(new Label(label));
            row.Add(SelectableText(value, "value"));
            section.Add(row);
        }

        internal static void AddFields(VisualElement parentElement, string title, IEnumerable<IShaderField> fields)
        {
            VisualElement section = null;
            foreach (var field in fields)
            {
                section ??= AddSection(parentElement, title);
                var value = new VisualElement();
                value.AddToClassList($"{kClass}__field");
                value.Add(SelectableText(DeclarationOf(field), "value"));
                if (!string.IsNullOrEmpty(field.Presentation.Tooltip))
                    value.Add(SelectableText(field.Presentation.Tooltip, "detail"));
                var row = new PropertyRow(new Label(field.Presentation.DisplayName));
                row.AddToClassList($"{kClass}__field-row");
                row.Add(value);
                section.Add(row);
            }
        }

        internal static IEnumerable<IShaderField> FieldsOf(IShaderFunction function)
        {
            if (!ShaderObjectUtils.IsVoid(function.ReturnType))
                yield return ShaderObjectUtils.MakeReturnField(function);
            foreach (var parameter in function.Parameters)
                yield return parameter;
        }

        static string DeclarationOf(IShaderField field)
        {
            var type = ShaderObjectUtils.QualifyName(field.ShaderType);
            if (field is IShaderStructField structField)
                return string.IsNullOrEmpty(structField.Semantic) ? type : $"{type} : {structField.Semantic}";
            if (field.Name == ShaderObjectUtils.kReturnName)
                return "return " + type;
            return (field.IsInput && field.IsOutput ? "inout " : field.IsOutput ? "out " : "in ") + type;
        }

        internal static void AddPropertyDeclaration(VisualElement section, IShaderProperty property)
        {
            AddValue(section, "Display Name", property.Presentation.DisplayName);
            AddValue(section, "Type", ShaderObjectUtils.QualifyName(property.ShaderType));
            AddValue(section, "Property", PropertyLabel(property));
            if (property.Production.Default is LiteralDefault value)
                AddValue(section, "Default", value.Text);
            if (!string.IsNullOrEmpty(property.ConstantBuffer))
                AddValue(section, "Constant Buffer", property.ConstantBuffer);
            if (property.PropertyName != property.Name)
                AddValue(section, "Material Property", property.PropertyName);
        }

        static string PropertyLabel(IShaderProperty property) => property.PropertyType switch
        {
            ShaderPropertyType.Range when property.Presentation.Editor is RangeEditorData range => FormattableString.Invariant($"Range ({range.Min}, {range.Max})"),
            ShaderPropertyType.Int => "Integer",
            _ => property.PropertyType.ToString(),
        };

        static Label SelectableText(string text, string element)
        {
            var label = new Label(text);
            label.selection.isSelectable = true;
            label.AddToClassList($"{kClass}__{element}");
            return label;
        }

        internal static void AddBlock(VisualElement section, string label, string value)
        {
            var caption = new Label(label);
            caption.AddToClassList($"{kClass}__caption");
            section.Add(caption);
            section.Add(new HelpBoxRow(value, MessageType.None));
        }

        internal static void AddSetting(VisualElement section, string label, string tooltip, VisualElement field)
        {
            var row = new PropertyRow(new Label(label) { tooltip = tooltip });
            row.Add(field);
            section.Add(row);
        }

        internal static void AddMessages(VisualElement parentElement, IReadOnlyList<NodeMessage> messages)
        {
            if (messages.Count == 0)
                return;

            var section = AddSection(parentElement, "Messages");
            StringBuilder sb = new();
            for (int i = 0; i < messages.Count;)
            {
                var subject = messages[i].subject;
                var worstSeverity = messages[i].severity;
                sb.Clear();
                for (; i < messages.Count && messages[i].subject == subject; i++)
                {
                    sb.AppendLine(messages[i].ToString());
                    if (messages[i].severity > worstSeverity)
                        worstSeverity = messages[i].severity;
                }
                section.Add(new HelpBoxRow(sb.ToString().TrimEnd(), worstSeverity));
            }
        }
    }
}
