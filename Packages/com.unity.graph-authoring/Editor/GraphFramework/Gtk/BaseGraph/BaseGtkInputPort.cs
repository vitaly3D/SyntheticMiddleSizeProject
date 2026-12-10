using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using AuthoringPortDirection = Unity.GraphAuthoring.Editor.IPort.PortDirection;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    sealed class BaseGtkInputPort : IInputPort
    {
        readonly PortModel m_Port;

        public BaseGtkInputPort(PortModel port)
        {
            m_Port = port;
        }

        public string Name => m_Port.UniqueName;
        public AuthoringPortDirection Direction => AuthoringPortDirection.Input;
        public Type ValueType => m_Port.PortDataType;
        public bool AllowsMultipleLinks => m_Port.Capacity == PortCapacity.Multi;

        public object DefaultValue => m_Port.EmbeddedValue?.ObjectValue;

        public static IReadOnlyList<IInputPort> GetPorts(NodeModel nodeModel)
        {
            var ports = new List<IInputPort>();
            if (nodeModel == null)
                return ports;

            foreach (var port in nodeModel.InputsByDisplayOrder)
            {
                ports.Add(new BaseGtkInputPort(port));
            }
            return ports;
        }

        public static bool TryGetPort(NodeModel nodeModel, string name, out IInputPort port)
        {
            port = null;
            if (nodeModel == null || !nodeModel.InputsById.TryGetValue(name, out var portModel))
                return false;

            port = new BaseGtkInputPort(portModel);
            return true;
        }
    }
}
