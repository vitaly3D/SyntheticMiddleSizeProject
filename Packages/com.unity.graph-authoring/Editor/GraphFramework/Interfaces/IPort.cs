using System;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IPort
    {
        public enum PortDirection
        {
            Input,
            Output
        }

        string Name { get; }
        PortDirection Direction { get; }
        Type ValueType { get; }
        bool AllowsMultipleLinks { get; }
    }

    /*public*/ interface IInputPort : IPort
    {
        object DefaultValue { get; }
    }

    /*public*/ interface IInputPort<T> : IInputPort
    {
        new T DefaultValue { get; }
    }

    /*public*/ interface IOutputPort : IPort
    {
    }
}
