using System;
using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IGraph
    {
        IReadOnlyCollection<IGraphNode> Nodes { get; }
        IReadOnlyCollection<Edge> Edges { get; }

        IGraphNode GetNode(GraphNodeId id);
        bool TryGetNode(GraphNodeId id, out IGraphNode node);

        IGraphNode CreateNode<T>() where T : INodeDeclaration;
        IGraphNode CreateNode<T>(IGraphNodeState state) where T : INodeDeclaration;
        IGraphNode CreateNode(Type declarationType);
        IGraphNode CreateNode(Type declarationType, IGraphNodeState state);

        bool DeleteNode(GraphNodeId nodeId);

        bool CanConnect(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName);
        bool CanConnect(in EdgeEndpoint source, in EdgeEndpoint target);

        bool IsConnected(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName);
        bool IsConnected(in EdgeEndpoint source, in EdgeEndpoint target);

        bool Connect(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName);
        bool Connect(in EdgeEndpoint source, in EdgeEndpoint target);

        bool Disconnect(in Edge edge);
        bool Disconnect(in EdgeEndpoint source, in EdgeEndpoint target);
        bool Disconnect(in EdgeEndpoint endpoint);
        bool Disconnect(GraphNodeId nodeId);
    }
}
