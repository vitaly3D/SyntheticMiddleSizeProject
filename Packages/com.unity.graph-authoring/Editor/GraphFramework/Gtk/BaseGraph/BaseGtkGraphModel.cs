using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using Unity.GraphToolkit.Editor.Implementation; // IUserNodeModelImp
using UnityEngine;
using AuthoringContext = Unity.GraphAuthoring.Editor.GraphContext;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    [Serializable]
    abstract class BaseGtkGraphModel : GraphModel
    {
        [SerializeField]
        uint m_NextNodeId = 1;

        readonly Dictionary<GraphNodeId, AbstractNodeModel> m_NodeModelsById = new();

        public abstract AuthoringContext AuthoringContext { get; }

        public BaseGtkGraphObject GtkGraphObject => GraphObject as BaseGtkGraphObject;

        public virtual BaseGtkGraphDatabaseProvider CreateItemDatabaseProvider() => new(this);

        public override bool CanPasteNode(AbstractNodeModel originalModel) => (originalModel as IUserNodeModelImp)?.Node is IBaseGtkNode;

        public override bool CanPasteVariable(VariableDeclarationModelBase originalModel) => true;

        public IReadOnlyCollection<GraphNodeId> GetNodeIds() => GetNodeModelsById().Keys;

        public bool TryGetNodeModel(GraphNodeId id, out AbstractNodeModel nodeModel, out IBaseGtkNode gtkNode)
        {
            gtkNode = null;
            return GetNodeModelsById().TryGetValue(id, out nodeModel) && TryGetGtkNode(nodeModel, out gtkNode);
        }

        public bool TryGetNodeId(AbstractNodeModel nodeModel, out GraphNodeId id)
        {
            id = TryGetGtkNode(nodeModel, out var gtkNode) ? gtkNode.Id : GraphNodeId.Invalid;
            return GetNodeModelsById().TryGetValue(id, out var registeredModel) && ReferenceEquals(registeredModel, nodeModel);
        }

        public bool TryGetEdge(WireModel wire, out Edge edge)
        {
            edge = default;
            if (!TryGetEndpoint(wire.FromPort, out var source) || !TryGetEndpoint(wire.ToPort, out var target))
                return false;

            edge = new Edge(source, target);
            return true;
        }

        protected override void BuildElementByGuidDictionary()
        {
            m_NodeModelsById.Clear();
            base.BuildElementByGuidDictionary();
        }

        protected override void RegisterElement(GraphElementModel model)
        {
            base.RegisterElement(model);

            if (model is AbstractNodeModel nodeModel && TryGetGtkNode(nodeModel, out var gtkNode))
                RegisterNodeId(nodeModel, gtkNode);
        }

        protected override void UnregisterElement(GraphElementModel model)
        {
            base.UnregisterElement(model);

            if (TryGetGtkNode(model, out var gtkNode) &&
                m_NodeModelsById.TryGetValue(gtkNode.Id, out var registeredModel) &&
                ReferenceEquals(registeredModel, model))
                m_NodeModelsById.Remove(gtkNode.Id);
        }

        public static bool TryGetGtkNode(GraphElementModel model, out IBaseGtkNode gtkNode)
        {
            gtkNode = (model as IUserNodeModelImp)?.Node as IBaseGtkNode;
            return gtkNode != null;
        }

        Dictionary<GraphNodeId, AbstractNodeModel> GetNodeModelsById()
        {
            GetElementsByGuid();
            return m_NodeModelsById;
        }

        bool TryGetEndpoint(PortModel port, out EdgeEndpoint endpoint)
        {
            endpoint = default;
            if (port == null || !TryGetNodeId(port.NodeModel, out var id))
                return false;

            endpoint = new EdgeEndpoint(id, port.UniqueName);
            return true;
        }

        void RegisterNodeId(AbstractNodeModel nodeModel, IBaseGtkNode gtkNode)
        {
            var id = gtkNode.Id;
            if (m_NodeModelsById.TryGetValue(id, out var registeredModel) && ReferenceEquals(registeredModel, nodeModel))
                return;

            if (!id.IsValid || registeredModel != null)
            {
                id = new GraphNodeId(m_NextNodeId);
                gtkNode.Backing.NodeId = id;
            }

            m_NextNodeId = Math.Max(m_NextNodeId, (uint)id + 1);
            m_NodeModelsById[id] = nodeModel;
        }
    }

    [Serializable]
    class BaseGtkGraphModel<TAuthoringContext> : BaseGtkGraphModel where TAuthoringContext : AuthoringContext, new()
    {
        readonly TAuthoringContext m_AuthoringContext = new();

        public override AuthoringContext AuthoringContext => m_AuthoringContext;
    }
}
