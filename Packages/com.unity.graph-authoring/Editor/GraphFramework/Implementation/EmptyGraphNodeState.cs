using System;
using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    // A stateless node state for declarations that carry no data. It exposes no fields and
    // rejects all reads and writes. It holds nothing, so it serializes trivially through
    // [SerializeReference]; each node keeps its own instance rather than sharing a singleton,
    // which would not survive Unity's managed-reference (de)serialization.
    [Serializable]
    sealed class EmptyGraphNodeState : IGraphNodeState
    {
        public IEnumerable<(string Name, Type Type)> Fields => Array.Empty<(string, Type)>();

        public IGraphNodeState Copy() => new EmptyGraphNodeState();

        public bool HasField(string fieldName) => false;

        public object GetFieldValue(string fieldName) => null;

        public T GetFieldValue<T>(string fieldName) => default;

        public bool TryGetFieldValue(string fieldName, out object value)
        {
            value = null;
            return false;
        }

        public bool TryGetFieldValue<T>(string fieldName, out T value)
        {
            value = default;
            return false;
        }

        public bool SetFieldValue(string fieldName, object value) => false;

        public bool SetFieldValue<T>(string fieldName, T value) => false;
    }
}
