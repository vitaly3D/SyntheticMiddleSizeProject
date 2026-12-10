using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers
{
    [SGPropertyDrawer(typeof(AbstractStructNode))]
    class StructNodePropertyDrawer : AbstractProviderNodePropertyDrawer<IShaderStruct>
    {
        private protected override IEnumerable<IShaderField> FieldsOf(AbstractProviderNode<IShaderStruct> node)
            => node.Provider is PartialStructProvider partialStruct ? partialStruct.SourceFields : node.Provider.Definition.Fields;

        private protected override void AddSettings(VisualElement section, AbstractProviderNode<IShaderStruct> node, Action setNodesAsDirtyCallback, Action updateNodeViewsCallback)
        {
            if (!node.isLocal || node.Provider is not PartialStructProvider provider)
                return;

            var graph = node.owner;
            var key = provider.Info.ProviderKey;
            List<PartialStructProvider.CustomField> fields = new(provider.CustomFields);
            var list = new ReorderableListView<PartialStructProvider.CustomField>(fields,
                new GUIContent("Custom Fields", "Name, type and optional semantic of each field the graph adds. A field whose name or semantic is already taken is left out."));

            void Record(string actionName)
            {
                setNodesAsDirtyCallback?.Invoke();
                graph.owner?.RegisterCompleteObjectUndo(actionName);
            }

            // The inspector is rebuilt after the list finishes drawing.
            void Apply()
            {
                graph.SetPartialStructCustomFields(key, fields);
                updateNodeViewsCallback?.Invoke();
                list.schedule.Execute(() => inspectorUpdateDelegate?.Invoke());
            }

            list.OnNewItemCallback = () => new PartialStructProvider.CustomField(NewFieldName(provider.Definition, fields), "float");
            list.OnBeforeChangeCallback = actionType => Record($"{actionType} Custom Field");
            list.OnChangeCallback = _ => Apply();
            list.DrawItemCallback = (rect, index) =>
            {
                var field = fields[index];
                // The list has no column headers, so each input names its column on hover.
                for (int column = 0; column < kColumnTooltips.Length; ++column)
                    GUI.Label(Column(rect, column), kColumnTooltips[column]);
                EditorGUI.BeginChangeCheck();
                var name = EditorGUI.DelayedTextField(Column(rect, 0), field.Name);
                var typeName = TypePopup(Column(rect, 1), field.TypeName);
                var semantic = EditorGUI.DelayedTextField(Column(rect, 2), field.Semantic ?? string.Empty);
                if (EditorGUI.EndChangeCheck())
                {
                    Record("Change Custom Field");
                    fields[index] = new PartialStructProvider.CustomField(name, typeName, semantic);
                    Apply();
                }
            };
            section.Add(list);
        }

        static readonly GUIContent[] kColumnTooltips = { new(string.Empty, "Name"), new(string.Empty, "Type"), new(string.Empty, "Semantic (optional)") };

        // A type outside the allowed ones stays selected, and the node reports it.
        static string TypePopup(Rect rect, string typeName)
        {
            List<string> options = new(PartialStructProvider.kCustomFieldTypes);
            if (!options.Contains(typeName))
                options.Insert(0, typeName ?? string.Empty);
            return options[EditorGUI.Popup(rect, options.IndexOf(typeName ?? string.Empty), options.ToArray())];
        }

        static Rect Column(Rect rect, int column)
        {
            const int kColumns = 3;
            const float kGap = 4;
            float width = (rect.width - kGap * (kColumns - 1)) / kColumns;
            return new Rect(rect.x + column * (width + kGap), rect.y + 1, width, EditorGUIUtility.singleLineHeight);
        }

        static string NewFieldName(IShaderStruct definition, List<PartialStructProvider.CustomField> fields)
        {
            HashSet<string> used = new();
            foreach (var field in definition.Fields)
                used.Add(field.Name);
            foreach (var field in fields)
                used.Add(field.Name);
            for (int i = 1; ; ++i)
            {
                var name = "field" + i;
                if (!used.Contains(name))
                    return name;
            }
        }
    }
}
