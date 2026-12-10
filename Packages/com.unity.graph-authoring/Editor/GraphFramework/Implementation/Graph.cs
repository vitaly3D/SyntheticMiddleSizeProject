using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    class Graph : IGraph, ISerializationCallbackReceiver
    {
        [Serializable]
        struct SerializedNode
        {
            [SerializeField] uint m_Id;
            [SerializeField] string m_Declaration;
            [SerializeReference] IGraphNodeState m_State;

            public GraphNodeId Id => new GraphNodeId(m_Id);
            public string Declaration => m_Declaration;
            public IGraphNodeState State => m_State;

            public SerializedNode(GraphNodeId id, string declaration, IGraphNodeState state)
            {
                m_Id = (uint)id;
                m_Declaration = declaration;
                m_State = state;
            }
        }

        [SerializeField] List<SerializedNode> m_SerializedNodes = new();
        [SerializeField] List<Edge> m_Edges = new();
        uint m_NextNodeId = 1;

        readonly Dictionary<GraphNodeId, IGraphNode> m_Nodes = new();
        // An input and an output can share a name, so each side of an edge is looked up separately
        readonly Dictionary<EdgeEndpoint, List<EdgeEndpoint>> m_TargetsBySource = new();
        readonly Dictionary<EdgeEndpoint, List<EdgeEndpoint>> m_SourcesByTarget = new();
        readonly List<EdgeEndpoint> m_TempEndpoints = new();

        public IReadOnlyCollection<IGraphNode> Nodes => m_Nodes.Values;
        public IReadOnlyCollection<Edge> Edges => m_Edges;

        public IGraphNode GetNode(GraphNodeId id)
        {
            TryGetNode(id, out var node);
            return node;
        }

        public bool TryGetNode(GraphNodeId id, out IGraphNode node)
        {
            return m_Nodes.TryGetValue(id, out node);
        }

        public IGraphNode CreateNode<T>() where T : INodeDeclaration
        {
            var declaration = NodeDeclarationRegistry.GetNodeDeclaration<T>();
            return CreateNode(declaration, declaration.DefaultState);
        }

        public IGraphNode CreateNode<T>(IGraphNodeState state) where T : INodeDeclaration
        {
            var declaration = NodeDeclarationRegistry.GetNodeDeclaration<T>();
            return CreateNode(declaration, state);
        }

        public IGraphNode CreateNode(Type declarationType)
        {
            var declaration = NodeDeclarationRegistry.GetNodeDeclaration(declarationType);
            return CreateNode(declaration, declaration.DefaultState);
        }

        public IGraphNode CreateNode(Type declarationType, IGraphNodeState state)
        {
            var declaration = NodeDeclarationRegistry.GetNodeDeclaration(declarationType);
            return CreateNode(declaration, state);
        }

        IGraphNode CreateNode(INodeDeclaration declaration, IGraphNodeState state)
        {
            var id = GenerateNodeId();
            var node = new GraphNode(this, id, declaration, state);
            m_Nodes[id] = node;
            return node;
        }

        public bool DeleteNode(GraphNodeId nodeId)
        {
            if (!m_Nodes.ContainsKey(nodeId))
                return false;

            Disconnect(nodeId);
            m_Nodes.Remove(nodeId);
            return true;
        }

        GraphNodeId GenerateNodeId()
        {
            return new GraphNodeId(m_NextNodeId++);
        }

        public bool CanConnect(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName)
        {
            return CanConnect(new EdgeEndpoint(sourceNodeId, sourcePortName), new EdgeEndpoint(targetNodeId, targetPortName));
        }

        public bool CanConnect(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!TryGetNode(source.NodeId, out var sourceNode) || !TryGetNode(target.NodeId, out var targetNode))
                return false;

            if (!sourceNode.TryGetOutputPort(source.PortName, out var sourcePort) || !targetNode.TryGetInputPort(target.PortName, out var targetPort))
                return false;

            if (sourcePort.ValueType != targetPort.ValueType)
                return false;

            return true;
        }

        public bool IsConnected(GraphNodeId sourceNodeId, string sourcePortName, GraphNodeId targetNodeId, string targetPortName)
        {
            return IsConnected(new EdgeEndpoint(sourceNodeId, sourcePortName), new EdgeEndpoint(targetNodeId, targetPortName));
        }

        public bool IsConnected(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            if (!m_TargetsBySource.TryGetValue(source, out var list))
                return false;

            foreach (var endpoint in list)
            {
                if (endpoint.Equals(target))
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
            if (!CanConnect(source, target))
                return false;

            if (IsConnected(source, target))
                return false;

            if (!GetNode(source.NodeId).GetOutputPort(source.PortName).AllowsMultipleLinks)
                DisconnectOutput(source);
            if (!GetNode(target.NodeId).GetInputPort(target.PortName).AllowsMultipleLinks)
                DisconnectInput(target);

            AddToEndpointCache(m_TargetsBySource, source, target);
            AddToEndpointCache(m_SourcesByTarget, target, source);
            m_Edges.Add(new Edge(source, target));
            return true;
        }

        public bool Disconnect(in Edge edge)
        {
            int index = m_Edges.IndexOf(edge);
            if (index < 0)
                return false;

            m_Edges.RemoveAt(index);
            RemoveFromEndpointCache(m_TargetsBySource, edge.Source, edge.Target);
            RemoveFromEndpointCache(m_SourcesByTarget, edge.Target, edge.Source);
            return true;
        }

        public bool Disconnect(in EdgeEndpoint source, in EdgeEndpoint target)
        {
            return Disconnect(new Edge(source, target));
        }

        // Removes the edges of both the input and the output with that name
        public bool Disconnect(in EdgeEndpoint endpoint)
        {
            bool removedOutput = DisconnectOutput(endpoint);
            bool removedInput = DisconnectInput(endpoint);
            return removedOutput || removedInput;
        }

        public bool Disconnect(GraphNodeId nodeId)
        {
            if (!TryGetNode(nodeId, out var node))
                return false;

            bool removed = false;
            foreach (var port in node.InputPorts)
                removed |= DisconnectInput(new EdgeEndpoint(nodeId, port.Name));
            foreach (var port in node.OutputPorts)
                removed |= DisconnectOutput(new EdgeEndpoint(nodeId, port.Name));
            return removed;
        }

        bool DisconnectOutput(in EdgeEndpoint source)
        {
            m_TempEndpoints.Clear();
            if (m_TargetsBySource.TryGetValue(source, out var targets))
                m_TempEndpoints.AddRange(targets);

            bool removed = false;
            foreach (var target in m_TempEndpoints)
                removed |= Disconnect(source, target);
            return removed;
        }

        bool DisconnectInput(in EdgeEndpoint target)
        {
            m_TempEndpoints.Clear();
            if (m_SourcesByTarget.TryGetValue(target, out var sources))
                m_TempEndpoints.AddRange(sources);

            bool removed = false;
            foreach (var source in m_TempEndpoints)
                removed |= Disconnect(source, target);
            return removed;
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
            SerializeNodes();
            SerializeEdges();
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            DeserializeNodes();
            DeserializeEdges();
        }

        void SerializeNodes()
        {
            m_SerializedNodes.Clear();
            foreach (var node in m_Nodes.Values)
            {
                m_SerializedNodes.Add(new SerializedNode(
                    node.Id,
                    node.Declaration.GetType().AssemblyQualifiedName,
                    node.State));
            }
        }

        void DeserializeNodes()
        {
            m_Nodes.Clear();
            uint maxId = 0;
            foreach (var serializedNode in m_SerializedNodes)
            {
                var type = Type.GetType(serializedNode.Declaration);
                if (type == null)
                {
                    Debug.LogError($"Could not resolve node declaration type '{serializedNode.Declaration}'.");
                    continue;
                }

                var declaration = NodeDeclarationRegistry.GetNodeDeclaration(type);
                m_Nodes[serializedNode.Id] = new GraphNode(this, serializedNode.Id, declaration, serializedNode.State);
                maxId = Math.Max(maxId, (uint)serializedNode.Id);
            }

            m_NextNodeId = maxId + 1;
        }

        void SerializeEdges()
        {
            // Edges are stored directly in m_Edges, so there is nothing to do here.
            // This exists to mirror DeserializeEdges and keep the serialization flow symmetric.
        }

        void DeserializeEdges()
        {
            m_TargetsBySource.Clear();
            m_SourcesByTarget.Clear();
            foreach (var edge in m_Edges)
            {
                AddToEndpointCache(m_TargetsBySource, edge.Source, edge.Target);
                AddToEndpointCache(m_SourcesByTarget, edge.Target, edge.Source);
            }
        }

        static void AddToEndpointCache(Dictionary<EdgeEndpoint, List<EdgeEndpoint>> cache, in EdgeEndpoint key, in EdgeEndpoint connected)
        {
            if (!cache.TryGetValue(key, out var list))
            {
                list = new List<EdgeEndpoint>();
                cache[key] = list;
            }
            list.Add(connected);
        }

        static void RemoveFromEndpointCache(Dictionary<EdgeEndpoint, List<EdgeEndpoint>> cache, in EdgeEndpoint key, in EdgeEndpoint connected)
        {
            if (cache.TryGetValue(key, out var list))
            {
                list.Remove(connected);
                if (list.Count == 0)
                    cache.Remove(key);
            }
        }
    }
}
