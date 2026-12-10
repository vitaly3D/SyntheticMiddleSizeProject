using System;
using System.Collections.Generic;
using System.Reflection;

namespace Unity.GraphAuthoring.Editor
{
    class InputPortCollection : IInputPortCollection
    {
        static readonly MethodInfo s_AddMethod = typeof(InputPortCollection).GetMethod(nameof(Add), 1, new[] { typeof(string), typeof(bool), Type.MakeGenericMethodParameter(0) });
        static readonly object[] s_AddArgs = new object[3];

        readonly List<IInputPort> m_Ports = new List<IInputPort>();
        readonly List<bool> m_Matched = new List<bool>();

        public IReadOnlyList<IInputPort> Ports => m_Ports;
        public IReadOnlyList<bool> Matched => m_Matched;

        public void ResetMatched()
        {
            for (int i = 0; i < m_Matched.Count; i++)
                m_Matched[i] = false;
        }

        public void Add<T>(string name, bool allowsMultipleLinks, T defaultValue)
        {
            for (int i = 0; i < m_Ports.Count; i++)
            {
                if (m_Ports[i].Name == name)
                {
                    m_Matched[i] = true;
                    var port = m_Ports[i];
                    if (port.ValueType != typeof(T) ||
                        !Equals(port.DefaultValue, defaultValue) ||
                        port.AllowsMultipleLinks != allowsMultipleLinks)
                    {
                        m_Ports[i] = new InputPort<T>(name, defaultValue, allowsMultipleLinks);
                    }
                    return;
                }
            }

            m_Ports.Add(new InputPort<T>(name, defaultValue, allowsMultipleLinks));
            m_Matched.Add(true);
        }

        public void Add(string name, Type type, bool allowsMultipleLinks)
        {
            Add(name, type, allowsMultipleLinks, null);
        }

        // The default value must be of exactly `type`, as it is passed to Add<T> where T is `type`. A null
        // default value means the type's own default.
        public void Add(string name, Type type, bool allowsMultipleLinks, object defaultValue)
        {
            s_AddArgs[0] = name;
            s_AddArgs[1] = allowsMultipleLinks;
            s_AddArgs[2] = defaultValue ?? (type.IsValueType ? Activator.CreateInstance(type) : null);
            s_AddMethod.MakeGenericMethod(type).Invoke(this, s_AddArgs);
        }
    }
}
