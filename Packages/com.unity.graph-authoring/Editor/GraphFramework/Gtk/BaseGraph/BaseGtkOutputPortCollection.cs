using System;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    class BaseGtkOutputPortCollection : IOutputPortCollection
    {
        readonly Node.IPortDefinitionContext m_Context;
        readonly bool m_IsVertical;

        public BaseGtkOutputPortCollection(Node.IPortDefinitionContext context, bool isVertical = false)
        {
            m_Context = context;
            m_IsVertical = isVertical;
        }

        public void Add(string name, Type type, bool allowsMultipleLinks)
        {
            var builder = m_Context.AddOutputPort(name)
                .WithDisplayName(ObjectNames.NicifyVariableName(name))
                .WithDataType(type)
                .WithCapacity(allowsMultipleLinks ? PortCapacity.Multi : PortCapacity.Single);

            if (m_IsVertical)
                builder = builder.AsVertical();

            builder.Build();
        }
    }
}
