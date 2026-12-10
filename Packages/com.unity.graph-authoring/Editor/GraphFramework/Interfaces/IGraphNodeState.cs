using System;
using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IGraphNodeState
    {
        IEnumerable<(string Name, Type Type)> Fields { get; }

        IGraphNodeState Copy();

        bool HasField(string fieldName);

        object GetFieldValue(string fieldName);
        T GetFieldValue<T>(string fieldName);

        bool TryGetFieldValue(string fieldName, out object value);
        bool TryGetFieldValue<T>(string fieldName, out T value);

        bool SetFieldValue(string fieldName, object value);
        bool SetFieldValue<T>(string fieldName, T value);
    }
}
