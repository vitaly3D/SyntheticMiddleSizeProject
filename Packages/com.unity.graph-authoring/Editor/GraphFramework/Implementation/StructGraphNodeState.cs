using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    class StructGraphNodeState<TState> : IGraphNodeState, ISerializationCallbackReceiver
        where TState : struct
    {
        [SerializeField]
        TState m_State;

        object m_BoxedState;
        Dictionary<string, FieldInfo> m_FieldCache;

        public TState StructState => (TState)BoxedState;

        // The field cache is derived solely from typeof(TState), so it can be (re)built on demand. This
        // guards against access before the constructor or OnAfterDeserialize has run (e.g. when a
        // [SerializeReference] state is iterated during OnDefineNode after a domain reload).
        Dictionary<string, FieldInfo> FieldCache
        {
            get
            {
                if (m_FieldCache == null)
                    BuildFieldCache();
                return m_FieldCache;
            }
        }

        // The boxed copy backs field get/set via reflection; fall back to the serialized struct if it has
        // not been established yet.
        object BoxedState => m_BoxedState ??= m_State;

        public IEnumerable<(string Name, Type Type)> Fields
        {
            get
            {
                foreach (var kvp in FieldCache)
                {
                    yield return (kvp.Key, kvp.Value.FieldType);
                }
            }
        }

        public StructGraphNodeState(TState initialState)
        {
            m_State = initialState;
            m_BoxedState = initialState;
            BuildFieldCache();
        }

        public IGraphNodeState Copy() => new StructGraphNodeState<TState>(StructState);

        public bool HasField(string fieldName)
        {
            return FieldCache.ContainsKey(fieldName);
        }

        public object GetFieldValue(string fieldName)
        {
            if (FieldCache.TryGetValue(fieldName, out var field))
                return field.GetValue(BoxedState);
            return null;
        }

        public T GetFieldValue<T>(string fieldName)
        {
            return GetFieldValue(fieldName) is T value ? value : default;
        }

        public bool TryGetFieldValue(string fieldName, out object value)
        {
            if (FieldCache.TryGetValue(fieldName, out var field))
            {
                value = field.GetValue(BoxedState);
                return true;
            }
            value = null;
            return false;
        }

        public bool TryGetFieldValue<T>(string fieldName, out T value)
        {
            if (TryGetFieldValue(fieldName, out object boxed) && boxed is T typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }

        public bool SetFieldValue(string fieldName, object value)
        {
            if (!FieldCache.TryGetValue(fieldName, out var field))
                return false;

            // BoxedState guarantees m_BoxedState is set; SetValue then mutates that boxed struct in place.
            field.SetValue(BoxedState, value);
            return true;
        }

        public bool SetFieldValue<T>(string fieldName, T value) => SetFieldValue(fieldName, (object)value);

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
            if (m_BoxedState != null)
                m_State = (TState)m_BoxedState;
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            m_BoxedState = m_State;
            BuildFieldCache();
        }

        void BuildFieldCache()
        {
            m_FieldCache ??= new Dictionary<string, FieldInfo>();
            m_FieldCache.Clear();

            var fields = typeof(TState).GetFields(BindingFlags.Public | BindingFlags.Instance);
            foreach (var field in fields)
            {
                m_FieldCache[field.Name] = field;
            }
        }
    }
}
