using System;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IInputPortCollection
    {
        void Add(string name, Type type, bool allowsMultipleLinks) => Add(name, type, allowsMultipleLinks, null);

        void Add(string name, Type type, bool allowsMultipleLinks, object defaultValue);

        void Add<T>(string name, bool allowsMultipleLinks) => Add(name, allowsMultipleLinks, default(T));

        void Add<T>(string name, bool allowsMultipleLinks, T defaultValue) => Add(name, typeof(T), allowsMultipleLinks, defaultValue);
    }
}
