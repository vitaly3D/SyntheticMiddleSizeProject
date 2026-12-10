using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.Drawing;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    sealed class StructPortDragger : GhostDragger
    {
        readonly GraphData m_Graph;

        MaterialSlot m_Slot;
        IProvider<IShaderStruct> m_Provider;
        AbstractStructNode m_Node;

        internal StructPortDragger(MaterialGraphView graphView)
            : base(graphView)
        {
            m_Graph = graphView.graph;
        }

        // Before the port's edge connector and the graph view's selection see the press.
        private protected override TrickleDown pressPhase => TrickleDown.TrickleDown;

        private protected override bool TryStart(MouseDownEvent evt)
        {
            if (!evt.actionKey || evt.target is not VisualElement picked || picked.GetFirstOfType<ShaderPort>() is not { slot: { } slot }
                || !m_Graph.TryGetStructProviderOf(slot, out m_Provider))
                return false;

            m_Slot = slot;
            m_Node = AbstractStructNode.NodeConnectingTo(slot);
            return true;
        }

        private protected override string DropTitle(bool actionKey) => m_Node.TitleFor(m_Provider.Definition);

        private protected override void Drop(Vector2 position, bool actionKey)
        {
            m_Graph.owner?.RegisterCompleteObjectUndo("Add " + DropTitle(actionKey));
            m_Graph.AddStructNodeConnectedTo(m_Slot, m_Node, m_Provider, position);
        }

        private protected override void Reset()
        {
            m_Slot = null;
            m_Provider = null;
            m_Node = null;
        }
    }
}
