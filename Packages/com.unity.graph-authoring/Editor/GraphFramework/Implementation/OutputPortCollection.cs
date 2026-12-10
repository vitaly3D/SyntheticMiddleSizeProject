using System;
using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    class OutputPortCollection : IOutputPortCollection
    {
        readonly List<IOutputPort> m_Ports = new List<IOutputPort>();
        readonly List<bool> m_Matched = new List<bool>();

        public IReadOnlyList<IOutputPort> Ports => m_Ports;
        public IReadOnlyList<bool> Matched => m_Matched;

        public void ResetMatched()
        {
            for (int i = 0; i < m_Matched.Count; i++)
                m_Matched[i] = false;
        }

        public void Add(string name, Type type, bool allowsMultipleLinks)
        {
            for (int i = 0; i < m_Ports.Count; i++)
            {
                if (m_Ports[i].Name == name)
                {
                    m_Matched[i] = true;
                    var port = m_Ports[i];
                    if (port.ValueType != type ||
                        port.AllowsMultipleLinks != allowsMultipleLinks)
                    {
                        m_Ports[i] = new OutputPort(name, type, allowsMultipleLinks);
                    }
                    return;
                }
            }

            m_Ports.Add(new OutputPort(name, type, allowsMultipleLinks));
            m_Matched.Add(true);
        }
    }
}
