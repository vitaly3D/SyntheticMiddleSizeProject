using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    class GraphNodeState : IGraphNodeState, ISerializationCallbackReceiver
    {
        [SerializeField]
        List<string> m_FieldNames = new();

        [SerializeField]
        List<string> m_FieldTypeNames = new();

        [SerializeReference]
        List<object> m_FieldValues = new();

        readonly Dictionary<string, int> m_FieldIndices = new();

        public IEnumerable<(string Name, Type Type)> Fields
        {
            get
            {
                for (int i = 0; i < m_FieldNames.Count; i++)
                {
                    yield return (m_FieldNames[i], Type.GetType(m_FieldTypeNames[i]));
                }
            }
        }

        public IGraphNodeState Copy()
        {
            var copy = new GraphNodeState();
            copy.m_FieldNames.AddRange(m_FieldNames);
            copy.m_FieldTypeNames.AddRange(m_FieldTypeNames);
            copy.m_FieldValues.AddRange(m_FieldValues);

            foreach (var (fieldName, index) in m_FieldIndices)
                copy.m_FieldIndices[fieldName] = index;

            return copy;
        }

        public bool HasField(string fieldName)
        {
            return m_FieldIndices.ContainsKey(fieldName);
        }

        public object GetFieldValue(string fieldName)
        {
            if (m_FieldIndices.TryGetValue(fieldName, out var index))
                return m_FieldValues[index];
            return null;
        }

        public T GetFieldValue<T>(string fieldName) => GetFieldValue(fieldName) is T value ? value : default;

        public bool TryGetFieldValue(string fieldName, out object value)
        {
            if (m_FieldIndices.TryGetValue(fieldName, out var index))
            {
                value = m_FieldValues[index];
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
            if (!m_FieldIndices.TryGetValue(fieldName, out var index))
                return false;

            var fieldType = Type.GetType(m_FieldTypeNames[index]);
            Debug.Assert(fieldType != null, $"Cannot resolve type '{m_FieldTypeNames[index]}' for field '{fieldName}'.");
            Debug.Assert(value == null ? !fieldType.IsValueType : fieldType.IsInstanceOfType(value),
                $"Cannot set field '{fieldName}' of type '{m_FieldTypeNames[index]}' to value '{value ?? "null"}'.");
            m_FieldValues[index] = value;
            return true;
        }

        public bool SetFieldValue<T>(string fieldName, T value) => SetFieldValue(fieldName, (object)value);

        public void AddField(string fieldName, Type type, object value)
        {
            Debug.Assert(!m_FieldIndices.ContainsKey(fieldName), $"Cannot add field '{fieldName}': it already exists.");
            Debug.Assert(type != null, $"Cannot add field '{fieldName}': type is null.");
            m_FieldIndices[fieldName] = m_FieldNames.Count;
            m_FieldNames.Add(fieldName);
            m_FieldTypeNames.Add(type?.AssemblyQualifiedName);
            m_FieldValues.Add(value);
        }

        public void AddField<T>(string fieldName, T value) => AddField(fieldName, typeof(T), value);

        void ISerializationCallbackReceiver.OnBeforeSerialize()
        {
        }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            m_FieldIndices.Clear();
            for (int i = 0; i < m_FieldNames.Count; i++)
                m_FieldIndices[m_FieldNames[i]] = i;
        }
    }
}
