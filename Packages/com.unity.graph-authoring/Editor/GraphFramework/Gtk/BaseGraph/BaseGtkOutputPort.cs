using System;
using System.Collections.Generic;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using AuthoringPortDirection = Unity.GraphAuthoring.Editor.IPort.PortDirection;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    sealed class BaseGtkOutputPort : IOutputPort
    {
        readonly PortModel m_Port;

        public BaseGtkOutputPort(PortModel port)
        {
            m_Port = port;
        }

        public string Name => m_Port.UniqueName;
        public AuthoringPortDirection Direction => AuthoringPortDirection.Output;
        public Type ValueType => m_Port.PortDataType;
        public bool AllowsMultipleLinks => m_Port.Capacity == PortCapacity.Multi;

        public static IReadOnlyList<IOutputPort> GetPorts(NodeModel nodeModel)
        {
            var ports = new List<IOutputPort>();
            if (nodeModel == null)
                return ports;

            foreach (var port in nodeModel.OutputsByDisplayOrder)
            {
                ports.Add(new BaseGtkOutputPort(port));
            }
            return ports;
        }

        public static bool TryGetPort(NodeModel nodeModel, string name, out IOutputPort port)
        {
            port = null;
            if (nodeModel == null || !nodeModel.OutputsById.TryGetValue(name, out var portModel))
                return false;

            port = new BaseGtkOutputPort(portModel);
            return true;
        }
    }
}
