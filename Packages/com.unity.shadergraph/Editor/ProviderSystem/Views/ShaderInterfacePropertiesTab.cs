using System;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Experimental.GraphView;
using UnityEditor.ShaderGraph.Drawing;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    sealed class ShaderInterfacePropertiesTab
    {
        const string kClass = "sg-shader-interface-properties";
        internal const string kHiddenClass = kClass + "--hidden";

        readonly MaterialGraphView m_GraphView;
        readonly GraphData m_Graph;
        readonly LocalProviderHighlight m_Highlight;
        readonly ScrollView m_List = new();
        readonly SGBlackboard m_Blackboard;
        readonly VisualElement m_AddButton;
        bool m_ShowsInterface;

        internal ShaderInterfacePropertiesTab(SGBlackboard blackboard, MaterialGraphView graphView, GraphData graph, LocalProviderHighlight highlight)
        {
            m_GraphView = graphView;
            m_Graph = graph;
            m_Highlight = highlight;
            m_Blackboard = blackboard;
            m_AddButton = blackboard.Q("addButton");

            var tabs = new TabView();
            tabs.AddToClassList(kClass);
            var interfaceTab = new Tab("Shader Interface");
            tabs.Add(new Tab("Graph"));
            tabs.Add(interfaceTab);

            // The list sits outside the tabs: an active tab is :checked, and pills inside it would draw as selected.
            var content = blackboard.Q("content");
            content.Insert(content.IndexOf(blackboard.Q("header")) + 1, tabs);
            // On the blackboard, so the hidden class also reaches its add button.
            ProviderStyleSheets.Add(blackboard, ProviderStyleSheets.kShaderInterfacePropertiesTab);
            ProviderStyleSheets.Add(m_List, ProviderStyleSheets.kInterfaceToken);
            m_List.AddToClassList($"{kClass}__list");
            m_List.AddToClassList(kHiddenClass);
            content.Insert(content.IndexOf(tabs) + 1, m_List);
            tabs.activeTabChanged += (_, active) =>
            {
                m_ShowsInterface = active == interfaceTab;
                ShowActiveTab();
            };

            Refresh();
        }

        // The blackboard's own list is shown and hidden inline whenever its window is, which a class can't override, so it's set inline too,
        // and again each time the window is shown.
        internal void ShowActiveTab()
        {
            m_Blackboard.scrollView.style.display = m_ShowsInterface ? DisplayStyle.None : DisplayStyle.Flex;
            m_AddButton.EnableInClassList(kHiddenClass, m_ShowsInterface);
            m_List.EnableInClassList(kHiddenClass, !m_ShowsInterface);
        }

        internal void Refresh()
        {
            m_List.Query<PropertyRow>().ForEach(row =>
            {
                if (row.selected)
                    m_GraphView.RemoveFromSelection(row);
            });
            m_List.Clear();
            var properties = m_Graph.loadedPropertyReferences;
            if (properties.Count == 0)
            {
                var empty = new Label(EmptyText());
                empty.AddToClassList($"{kClass}__empty");
                m_List.Add(empty);
                return;
            }

            foreach (var provider in properties)
            {
                var row = new PropertyRow(provider);
                m_Highlight?.Attach(row, () => row.provider);
                row.AddManipulator(new RowDragger(m_GraphView, m_Graph, provider));
                m_List.Add(row);
            }
        }

        string EmptyText()
        {
            if (m_Graph.shaderInterface == null)
                return "Select a shader interface in the Graph Inspector.";
            if (!m_Graph.shaderInterface.IsValid)
                return "The shader interface can't be loaded. The Graph Inspector shows why.";
            return "The shader interface declares no uniform properties. Add [Uniform(...)] properties to it to reference them here.";
        }

        sealed class PropertyRow : GraphElement, IInspectable
        {
            readonly IProvider<IShaderProperty> m_Provider;

            [Inspectable("Shader Interface Property", null)]
            internal IProvider<IShaderProperty> provider => m_Provider;

            internal PropertyRow(IProvider<IShaderProperty> provider)
            {
                m_Provider = provider;
                capabilities |= Capabilities.Selectable;
                var definition = provider.Definition;
                tooltip = string.IsNullOrEmpty(definition.Presentation.Tooltip) ? provider.Info.ProviderKey : definition.Presentation.Tooltip;

                // Drops the graph element's padding, as blackboard rows do.
                ClearClassList();
                AddToClassList($"{kClass}__row");
                AddToClassList(PropertyReferenceNodeView.kTokenClass);

                Add(new Pill { text = definition.Presentation.DisplayName, icon = EditorGUIUtility.IconContent("Shader Icon").image });
                var type = new Label(ShaderObjectUtils.QualifyName(definition.ShaderType));
                type.AddToClassList($"{kClass}__type");
                Add(type);
            }

            public string inspectorTitle => $"{m_Provider.Definition.Presentation.DisplayName} (Shader Interface Property)";

            public object GetObjectToInspect() => m_Provider;

            public void SupplyDataToPropertyDrawer(IPropertyDrawer propertyDrawer, Action inspectorUpdateDelegate)
            {
            }
        }

        sealed class RowDragger : GhostDragger
        {
            readonly GraphData m_Graph;
            readonly IProvider<IShaderProperty> m_Provider;

            internal RowDragger(GraphView graphView, GraphData graph, IProvider<IShaderProperty> provider)
                : base(graphView)
            {
                m_Graph = graph;
                m_Provider = provider;
            }

            private protected override bool TryStart(MouseDownEvent evt) => true;

            private protected override string DropTitle(bool actionKey) => m_Provider.Definition.Presentation.DisplayName;

            private protected override void Drop(Vector2 position, bool actionKey)
            {
                m_Graph.owner?.RegisterCompleteObjectUndo("Add " + DropTitle(actionKey));
                m_Graph.AddLocalProviderNode(new PropertyReferenceNode(), m_Provider, position);
            }
        }
    }
}
