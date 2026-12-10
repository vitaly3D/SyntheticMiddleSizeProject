using System;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IOutputPortCollection
    {
        void Add(string name, Type type, bool allowsMultipleLinks);

        void Add<T>(string name, bool allowsMultipleLinks) => Add(name, typeof(T), allowsMultipleLinks);
    }
}
