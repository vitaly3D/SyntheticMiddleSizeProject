using System;

namespace Unity.GraphAuthoring.Editor
{
    abstract class InputPort : IInputPort
    {
        public string Name { get; }
        public IPort.PortDirection Direction => IPort.PortDirection.Input;
        public abstract Type ValueType { get; }
        public bool AllowsMultipleLinks { get; }
        public object DefaultValue { get; }

        protected InputPort(string name, bool allowsMultipleLinks, object defaultValue)
        {
            Name = name;
            AllowsMultipleLinks = allowsMultipleLinks;
            DefaultValue = defaultValue;
        }
    }

    sealed class InputPort<T> : InputPort, IInputPort<T>
    {
        public override Type ValueType => typeof(T);
        public new T DefaultValue => (T)base.DefaultValue;

        public InputPort(string name, T defaultValue, bool allowsMultipleLinks)
            : base(name, allowsMultipleLinks, defaultValue)
        {
        }
    }
}
