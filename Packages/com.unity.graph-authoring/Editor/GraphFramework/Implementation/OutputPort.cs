using System;

namespace Unity.GraphAuthoring.Editor
{
    sealed class OutputPort : IOutputPort
    {
        public string Name { get; }
        public IPort.PortDirection Direction => IPort.PortDirection.Output;
        public Type ValueType { get; }
        public bool AllowsMultipleLinks { get; }

        public OutputPort(string name, Type type, bool allowsMultipleLinks)
        {
            Name = name;
            ValueType = type;
            AllowsMultipleLinks = allowsMultipleLinks;
        }
    }
}
