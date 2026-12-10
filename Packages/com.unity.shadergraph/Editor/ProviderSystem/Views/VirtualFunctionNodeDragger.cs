using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    sealed class VirtualFunctionNodeDragger : GhostDragger
    {
        readonly VirtualFunctionOutputNode m_Output;

        AbstractVirtualFunctionNode m_Input;
        AbstractVirtualFunctionNode m_Base;

        internal VirtualFunctionNodeDragger(GraphView graphView, VirtualFunctionOutputNode output)
            : base(graphView)
        {
            m_Output = output;
        }

        private protected override bool TryStart(MouseDownEvent evt)
        {
            // Inline input fields sit outside the node's bounds, so presses on them don't start a drag.
            if (evt.altKey || target is not GraphElement node || !node.HitTest(node.WorldToLocal(evt.mousePosition)))
                return false;

            // Non-movable nodes must stop the click, or GraphView's rectangle selector clears the selection.
            evt.StopPropagation();
            return !m_Output.isOrphaned;
        }

        // The Input node, or with the action key its Base node when it has one; each is created once per drag.
        AbstractVirtualFunctionNode NodeFor(bool actionKey)
        {
            if (m_Input == null)
            {
                m_Input = new VirtualFunctionInputNode();
                m_Base = AbstractVirtualFunctionNode.HasBase(m_Output.Provider.Definition) ? new VirtualFunctionBaseNode() : null;
            }
            return actionKey && m_Base != null ? m_Base : m_Input;
        }

        private protected override string DropTitle(bool actionKey) => NodeFor(actionKey).TitleFor(m_Output.Provider.Definition);

        private protected override bool AcceptsDropOn(VisualElement picked) => picked?.GetFirstOfType<VirtualFunctionStackView>() == null;

        private protected override void Drop(Vector2 position, bool actionKey)
        {
            if (m_Output.isOrphaned)
                return;

            var graph = m_Output.owner;
            graph.owner?.RegisterCompleteObjectUndo("Add " + DropTitle(actionKey));
            graph.AddLocalProviderNode(NodeFor(actionKey), m_Output.Provider, position);
        }

        private protected override void Reset()
        {
            m_Input = null;
            m_Base = null;
        }
    }
}
