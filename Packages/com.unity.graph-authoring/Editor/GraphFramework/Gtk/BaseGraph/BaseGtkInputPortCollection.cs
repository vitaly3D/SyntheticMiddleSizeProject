using System;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor;
using UnityEditor;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    class BaseGtkInputPortCollection : IInputPortCollection
    {
        readonly Node.IPortDefinitionContext m_Context;
        readonly bool m_IsVertical;

        public BaseGtkInputPortCollection(Node.IPortDefinitionContext context, bool isVertical = false)
        {
            m_Context = context;
            m_IsVertical = isVertical;
        }

        public void Add(string name, Type type, bool allowsMultipleLinks, object defaultValue)
        {
            var builder = m_Context.AddInputPort(name)
                .WithDisplayName(ObjectNames.NicifyVariableName(name))
                .WithDataType(type)
                .WithCapacity(allowsMultipleLinks ? PortCapacity.Multi : PortCapacity.Single);

            if (defaultValue != null)
                builder = builder.WithDefaultValue(defaultValue);

            if (m_IsVertical)
                builder = builder.AsVertical();

            builder.Build();
        }
    }
}
