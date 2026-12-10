using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    abstract class BaseGtkGraphObject : GraphObject, IGraph
    {
        public IReadOnlyCollection<IGraphNode> Nodes
        {
            get
            {
                var nodes = new List<IGraphNode>();
                if (GtkGraphModel == null)
                    return nodes;

                foreach (var id in GtkGraphModel.GetNodeIds())
                {
                    if (TryGetNode(id, out var node))
                        nodes.Add(node);
                }
                return nodes;
            }
        }

        public IReadOnlyCollection<Edge> Edges
        {
            get
            {
                var edges = new List<Edge>();
                if (GtkGraphModel == null)
                    return edges;

                foreach (var wire in GtkGraphModel.WireModels)
                {
                    if (GtkGraphModel.TryGetEdge(wire, out var edge))
                        edges.Add(edge);
                }
                return edges;
            }
        }

        BaseGtkGraphModel GtkGraphModel => GraphModel as BaseGtkGraphModel;

        public IGraphNode GetNode(GraphNodeId id)
        {
            TryGetNode(id, out var node);
            return node;
        }

        public bool TryGetNode(GraphNodeId id, out IGraphNode node)
        {
            var found = TryGetNodeModel(id, out _, out var gtkNode);
            node = gtkNode;
            return found;
        }

        public IGraphNode CreateNode<T>() where T : INodeDeclaration => CreateNode(typeof(T), null);

        public IGraphNode CreateNode<T>(IGraphNodeState state) where T : INodeDeclaration => CreateNode(typeof(T), state);

        public IGraphNode CreateNode(Type declarationType) => CreateNode(declarationType, null);

        public IGraphNode CreateNode(Type declarationType, IGraphNodeState state)
        {
            var graphModel = GtkGraphModel;
            if (graphModel?.AuthoringContext == null)
                return null;

            var declaration = NodeDeclarationRegistry.GetNodeDeclaration(declarationType);
            var definitionNode = new GraphNode(null, GraphNodeId.Invalid, declaration, state);
            var info = graphModel.AuthoringContext.DefineAs<BaseGtkNodeModelInfo>(definitionNode)?.Value;
            if (info == null)
                return null;

            var name = NodeDeclarationRegistry.GetNodeDeclarationName(declaration, state);
            return EditGraph("Create Node", () =>
            {
                var nodeModel = graphModel.CreateNode(
                    info.NodeModelType,
                    name,
                    Vector2.zero,
                    initializationCallback: info.InitializeNodeModel);
                return graphModel.TryGetNodeId(nodeModel, out var id) ? GetNode(id) : null;
            });
        }

        public bool DeleteNode(GraphNodeId nodeId)
        {
            if (!TryGetNodeModel(nodeId, out var nodeModel, out _))
                return false;

            return EditGraph("Delete Node", () =>
            {
                GraphModel.DeleteNode(nodeModel, deleteConnections: true);
                return true;
            });
        }

        public bool CanConnect(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName)
        {
            return CanConnect(new EdgeEndpoint(sourceNodeId, sourcePortName), new EdgeEndpoint(targetNodeId, targetPortName));
        }

        public bool CanConnect(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!TryGetNode(source.NodeId, out var sourceNode) || !TryGetNode(target.NodeId, out var targetNode))
                return false;

            if (!sourceNode.TryGetOutputPort(source.PortName, out var sourcePort) ||
                !targetNode.TryGetInputPort(target.PortName, out var targetPort))
                return false;

            if (sourcePort.ValueType != targetPort.ValueType)
                return false;

            return TryGetPortModel(source, isInput: false, out _) && TryGetPortModel(target, isInput: true, out _);
        }

        public bool IsConnected(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName)
        {
            return IsConnected(new EdgeEndpoint(sourceNodeId, sourcePortName), new EdgeEndpoint(targetNodeId, targetPortName));
        }

        public bool IsConnected(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!TryGetPortModel(source, isInput: false, out var sourcePort) ||
                !TryGetPortModel(target, isInput: true, out var targetPort))
                return false;

            foreach (var wire in sourcePort.GetConnectedWires())
            {
                if (wire.ToPort == targetPort)
                    return true;
            }
            return false;
        }

        public bool Connect(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName)
        {
            return Connect(new EdgeEndpoint(sourceNodeId, sourcePortName), new EdgeEndpoint(targetNodeId, targetPortName));
        }

        public bool Connect(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!CanConnect(source, target) || IsConnected(source, target))
                return false;

            var replacedWires = new List<WireModel>();
            if (!GetNode(source.NodeId).GetOutputPort(source.PortName).AllowsMultipleLinks)
                CollectPortWires(source, isInput: false, replacedWires);
            if (!GetNode(target.NodeId).GetInputPort(target.PortName).AllowsMultipleLinks)
                CollectPortWires(target, isInput: true, replacedWires);

            TryGetPortModel(source, isInput: false, out var sourcePort);
            TryGetPortModel(target, isInput: true, out var targetPort);
            return EditGraph("Connect", () =>
            {
                if (replacedWires.Count > 0)
                    GraphModel.DeleteWires(replacedWires);
                GraphModel.CreateWire(targetPort, sourcePort);
                return true;
            });
        }

        public bool Disconnect(in Edge edge)
        {
            return Disconnect(edge.Source, edge.Target);
        }

        public bool Disconnect(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!TryGetPortModel(source, isInput: false, out var sourcePort) ||
                !TryGetPortModel(target, isInput: true, out var targetPort))
                return false;

            var wires = new List<WireModel>();
            foreach (var wire in sourcePort.GetConnectedWires())
            {
                if (wire.ToPort == targetPort)
                    wires.Add(wire);
            }

            return DeleteWires(wires);
        }

        public bool Disconnect(in EdgeEndpoint endpoint)
        {
            var wires = new List<WireModel>();
            CollectPortWires(endpoint, isInput: false, wires);
            CollectPortWires(endpoint, isInput: true, wires);
            return DeleteWires(wires);
        }

        public bool Disconnect(GraphNodeId nodeId)
        {
            if (!TryGetNodeModel(nodeId, out var nodeModel, out _))
                return false;

            return DeleteWires(new List<WireModel>(nodeModel.GetConnectedWires()));
        }

        public bool TryGetNodeModel(GraphNodeId id, out AbstractNodeModel nodeModel, out IBaseGtkNode gtkNode)
        {
            nodeModel = null;
            gtkNode = null;
            return GtkGraphModel != null && GtkGraphModel.TryGetNodeModel(id, out nodeModel, out gtkNode);
        }

        public bool TryGetNode(AbstractNodeModel nodeModel, out IGraphNode node)
        {
            node = null;
            if (GtkGraphModel == null || !GtkGraphModel.TryGetNodeId(nodeModel, out var id))
                return false;

            return TryGetNode(id, out node);
        }

        bool TryGetPortModel(in EdgeEndpoint endpoint, bool isInput, out PortModel port)
        {
            port = null;
            if (!TryGetNodeModel(endpoint.NodeId, out var nodeModel, out _) ||
                nodeModel is not InputOutputPortsNodeModel portsNodeModel)
                return false;

            var ports = isInput ? portsNodeModel.InputsById : portsNodeModel.OutputsById;
            return ports.TryGetValue(endpoint.PortName, out port);
        }

        void CollectPortWires(in EdgeEndpoint endpoint, bool isInput, List<WireModel> wires)
        {
            if (TryGetPortModel(endpoint, isInput, out var port))
                wires.AddRange(port.GetConnectedWires());
        }

        bool DeleteWires(List<WireModel> wires)
        {
            if (wires.Count == 0)
                return false;

            return EditGraph("Disconnect", () =>
            {
                GraphModel.DeleteWires(wires);
                return true;
            });
        }

        T EditGraph<T>(string undoName, Func<T> edit)
        {
            if (GraphModel.CurrentGraphChangeDescription is not NullGraphChangeDescription)
                return edit();

            var window = GetOpenedWindow();
            if (window == null)
            {
                Undo.IncrementCurrentGroup();
                Undo.RegisterCompleteObjectUndo(this, undoName);
                return edit();
            }

            var undoState = window.GraphTool.UndoState;
            var graphModelState = window.GraphView.GraphViewModel.GraphModelState;
            undoState.BeginOperation(undoName);
            try
            {
                using (var undoUpdater = undoState.UpdateScope)
                {
                    undoUpdater.SaveState(graphModelState);
                }

                using var graphUpdater = graphModelState.UpdateScope;
                using var changeScope = GraphModel.ChangeDescriptionScope;
                var result = edit();
                graphUpdater.MarkUpdated(changeScope.ChangeDescription);
                return result;
            }
            finally
            {
                undoState.EndOperation();
            }
        }

        GraphViewEditorWindow GetOpenedWindow()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<GraphViewEditorWindow>())
            {
                if (window.GraphTool?.UndoState != null &&
                    window.GraphTool.ToolState.GraphObject == this &&
                    window.GraphView?.GraphModel == GraphModel)
                    return window;
            }
            return null;
        }
    }

    abstract class BaseGtkGraphObject<TModel, TWindow> : BaseGtkGraphObject
        where TModel : BaseGtkGraphModel
        where TWindow : BaseGtkGraphWindow
    {
        protected static void CreateAsset<TObject>(string path, string name, string extension)
            where TObject : BaseGtkGraphObject<TModel, TWindow>
        {
            var template = new GraphTemplate<TModel>(name, extension);
            GraphObjectCreationHelpers.CreateInProjectWindow<TObject>(
                template,
                path,
                graphObject => GraphViewEditorWindow.ShowGraphInExistingOrNewWindow<TWindow>(graphObject));
        }

        protected static bool TryOpenAsset(EntityId entityId)
        {
            var path = AssetDatabase.GetAssetPath(entityId);
            if (string.IsNullOrEmpty(path))
                return false;

            if (LoadGraphObjectAtPath(path) is not BaseGtkGraphObject<TModel, TWindow> graphObject)
                return false;

            var window = GraphViewEditorWindow.ShowGraphInExistingOrNewWindow<TWindow>(graphObject);
            return window != null;
        }

        internal static TObject CreateInMemory<TObject>()
            where TObject : BaseGtkGraphObject<TModel, TWindow>
        {
            var graphObject = CreateInstance<TObject>();
            graphObject.CreateMainGraph(typeof(TModel));
            return graphObject;
        }
    }

    abstract class BaseGtkGraphObject<TModel> : BaseGtkGraphObject<TModel, BaseGtkGraphWindow>
        where TModel : BaseGtkGraphModel
    {
    }
}
