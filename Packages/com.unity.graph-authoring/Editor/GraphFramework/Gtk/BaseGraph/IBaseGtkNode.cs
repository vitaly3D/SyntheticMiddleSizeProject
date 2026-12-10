using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    interface IBaseGtkNode : IGraphNode
    {
        BaseGtkBackingNode Backing { get; }

        NodeModel NodeModel => (this as Node)?.m_Implementation;

        GraphNodeId IGraphNode.Id => Backing.NodeId;
        INodeDeclaration IGraphNode.Declaration => Backing.Declaration;
        IGraphNodeState IGraphNode.State => Backing.State;

        IReadOnlyList<IInputPort> IGraphNode.InputPorts => BaseGtkInputPort.GetPorts(NodeModel);
        IReadOnlyList<IOutputPort> IGraphNode.OutputPorts => BaseGtkOutputPort.GetPorts(NodeModel);

        void Initialize(Type declarationType, IGraphNodeState state) => Backing.Initialize(declarationType, state);

        IInputPort IGraphNode.GetInputPort(string name) => BaseGtkInputPort.TryGetPort(NodeModel, name, out var port) ? port : null;
        bool IGraphNode.TryGetInputPort(string name, out IInputPort port) => BaseGtkInputPort.TryGetPort(NodeModel, name, out port);
        IOutputPort IGraphNode.GetOutputPort(string name) => BaseGtkOutputPort.TryGetPort(NodeModel, name, out var port) ? port : null;
        bool IGraphNode.TryGetOutputPort(string name, out IOutputPort port) => BaseGtkOutputPort.TryGetPort(NodeModel, name, out port);

        IReadOnlyList<Edge> IGraphNode.GetEdgesForInputPort(string name) => GetEdgesForPort(NodeModel, NodeModel?.InputsById, name);
        IReadOnlyList<Edge> IGraphNode.GetEdgesForOutputPort(string name) => GetEdgesForPort(NodeModel, NodeModel?.OutputsById, name);

        void DefineOptions(Node.IOptionDefinitionContext context)
        {
            var state = Backing.State;

            foreach (var (fieldName, type) in state.Fields)
            {
                var option = context.AddOption(fieldName, type)
                    .WithDisplayName(ObjectNames.NicifyVariableName(fieldName))
                    .WithDefaultValue(state.GetFieldValue(fieldName))
                    .Delayed()
                    .Build();

                if (option.TryGetValue(out object value))
                {
                    state.SetFieldValue(fieldName, value);
                }
            }
        }

        void DefinePorts(Node.IPortDefinitionContext context)
        {
            if (this is Node node)
                node.Title = Backing.GetName();

            Backing.Declaration.GetPorts(Backing.State, new BaseGtkInputPortCollection(context), new BaseGtkOutputPortCollection(context));
        }

        static IReadOnlyList<Edge> GetEdgesForPort(NodeModel nodeModel, IReadOnlyDictionary<string, PortModel> ports, string name)
        {
            var edges = new List<Edge>();
            if (nodeModel?.GraphModel is not BaseGtkGraphModel graphModel || !ports.TryGetValue(name, out var port))
                return edges;

            foreach (var wire in port.GetConnectedWires())
            {
                if (graphModel.TryGetEdge(wire, out var edge))
                    edges.Add(edge);
            }
            return edges;
        }
    }
}
