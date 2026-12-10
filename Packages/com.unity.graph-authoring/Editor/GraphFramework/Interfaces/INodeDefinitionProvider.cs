namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface INodeDefinitionProvider<T>
    {
        void Define(IGraphNodeState state, out T result);

        void Define(IGraphNodeState state, out T result, T reuse) => Define(state, out result);
    }
}
