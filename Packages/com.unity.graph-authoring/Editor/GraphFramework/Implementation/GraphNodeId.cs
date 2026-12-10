using System;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    struct GraphNodeId : IEquatable<GraphNodeId>
    {
        public static readonly GraphNodeId Invalid = default;

        [SerializeField] uint m_Value;

        public bool IsValid => m_Value != 0;

        internal GraphNodeId(uint value)
        {
            m_Value = value;
        }

        public static explicit operator uint(GraphNodeId id) => id.m_Value;

        public bool Equals(GraphNodeId other) => m_Value == other.m_Value;

        public override bool Equals(object obj) => obj is GraphNodeId other && Equals(other);

        public override int GetHashCode() => (int)m_Value;

        public override string ToString() => IsValid ? m_Value.ToString() : "Invalid";

        public static bool operator ==(GraphNodeId left, GraphNodeId right) => left.m_Value == right.m_Value;

        public static bool operator !=(GraphNodeId left, GraphNodeId right) => left.m_Value != right.m_Value;
    }
}
