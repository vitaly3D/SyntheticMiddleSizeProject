using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IGraphNode
    {
        GraphNodeId Id { get; }
        INodeDeclaration Declaration { get; }
        IGraphNodeState State { get; }
        IReadOnlyList<IInputPort> InputPorts { get; }
        IReadOnlyList<IOutputPort> OutputPorts { get; }

        IInputPort GetInputPort(string name);
        bool TryGetInputPort(string name, out IInputPort port);
        IOutputPort GetOutputPort(string name);
        bool TryGetOutputPort(string name, out IOutputPort port);
        IReadOnlyList<Edge> GetEdgesForInputPort(string name);
        IReadOnlyList<Edge> GetEdgesForOutputPort(string name);
    }
}
