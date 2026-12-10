using System;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface INodeDefinition
    {
        GraphNodeId Id { get; }
        Type NodeDeclarationType { get; }
        object Value { get; }
    }

    /*public*/ interface INodeDefinition<T> : INodeDefinition
    {
        new T Value { get; }

        object INodeDefinition.Value => Value;
    }
}
