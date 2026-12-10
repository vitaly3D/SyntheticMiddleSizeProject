using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.Drawing;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    // Hovering what shows a local provider, a node or a row of the blackboard's Shader Interface tab, highlights everything else attached that
    // shows the same one, the way hovering a property highlights its nodes.
    sealed class LocalProviderHighlight
    {
        // Not Shader Graph's "hovered", whose node style adds a border.
        internal const string kHighlightedClass = "sg-local-provider-highlighted";

        readonly List<(VisualElement element, Func<IProvider> providerOf)> m_Attached = new();
        readonly List<VisualElement> m_Highlighted = new();

        internal void Attach(IShaderNodeView view)
        {
            ProviderStyleSheets.Add(view.gvNode, ProviderStyleSheets.kLocalProviderHighlight);
            Attach(view.gvNode, () => view.node is IProviderNode { isLocal: true } node ? node.Provider : null);
        }

        // The element styles its own highlight.
        internal void Attach(VisualElement element, Func<IProvider> providerOf)
        {
            m_Attached.Add((element, providerOf));
            element.RegisterCallback<MouseEnterEvent>(_ => Enter(providerOf(), element));
            element.RegisterCallback<MouseLeaveEvent>(_ => Leave());
        }

        void Enter(IProvider provider, VisualElement hovered)
        {
            Leave();
            // Views and rows that were replaced have left the panel.
            m_Attached.RemoveAll(attached => attached.element.panel == null);
            if (provider == null)
                return;

            foreach (var (element, providerOf) in m_Attached)
            {
                if (element != hovered && ReferenceEquals(providerOf(), provider))
                {
                    element.AddToClassList(kHighlightedClass);
                    m_Highlighted.Add(element);
                }
            }
        }

        void Leave()
        {
            foreach (var element in m_Highlighted)
                element.RemoveFromClassList(kHighlightedClass);
            m_Highlighted.Clear();
        }
    }
}
