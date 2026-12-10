using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    class GraphNode : IGraphNode
    {
        readonly IGraph m_Graph;
        readonly InputPortCollection m_InputPorts = new InputPortCollection();
        readonly OutputPortCollection m_OutputPorts = new OutputPortCollection();

        public GraphNodeId Id { get; }
        public INodeDeclaration Declaration { get; }
        public IGraphNodeState State { get; }
        public IReadOnlyList<IInputPort> InputPorts => m_InputPorts.Ports;
        public IReadOnlyList<IOutputPort> OutputPorts => m_OutputPorts.Ports;

        public GraphNode(IGraph graph, GraphNodeId id, INodeDeclaration declaration, IGraphNodeState state)
        {
            m_Graph = graph;
            Id = id;
            Declaration = declaration;
            State = state ?? declaration.DefaultState;
            declaration.GetPorts(State, m_InputPorts, m_OutputPorts);
        }

        public IInputPort GetInputPort(string name)
        {
            TryGetInputPort(name, out var port);
            return port;
        }

        public bool TryGetInputPort(string name, out IInputPort port)
        {
            foreach (var inputPort in InputPorts)
            {
                if (inputPort.Name == name)
                {
                    port = inputPort;
                    return true;
                }
            }

            port = null;
            return false;
        }

        public IOutputPort GetOutputPort(string name)
        {
            TryGetOutputPort(name, out var port);
            return port;
        }

        public bool TryGetOutputPort(string name, out IOutputPort port)
        {
            foreach (var outputPort in OutputPorts)
            {
                if (outputPort.Name == name)
                {
                    port = outputPort;
                    return true;
                }
            }

            port = null;
            return false;
        }

        public IReadOnlyList<Edge> GetEdgesForInputPort(string name)
        {
            var edges = new List<Edge>();
            foreach (var edge in m_Graph.Edges)
            {
                if (edge.Target.NodeId == Id && edge.Target.PortName == name)
                    edges.Add(edge);
            }
            return edges;
        }

        public IReadOnlyList<Edge> GetEdgesForOutputPort(string name)
        {
            var edges = new List<Edge>();
            foreach (var edge in m_Graph.Edges)
            {
                if (edge.Source.NodeId == Id && edge.Source.PortName == name)
                    edges.Add(edge);
            }
            return edges;
        }
    }
}
