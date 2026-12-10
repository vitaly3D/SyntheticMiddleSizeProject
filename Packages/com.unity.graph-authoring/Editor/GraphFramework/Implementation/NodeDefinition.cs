using System;

namespace Unity.GraphAuthoring.Editor
{
    class NodeDefinition<T> : INodeDefinition<T>
    {
        public GraphNodeId Id { get; }
        public Type NodeDeclarationType { get; }
        public T Value { get; set; }

        public NodeDefinition(GraphNodeId id, Type nodeDeclarationType, T value = default)
        {
            Id = id;
            NodeDeclarationType = nodeDeclarationType;
            Value = value;
        }
    }
}
