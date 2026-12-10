namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface INodeDeclaration
    {
        IGraphNodeState DefaultState { get; }
        bool IsValidState(IGraphNodeState state) => true;
        void GetPorts(IGraphNodeState state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts);
    }

    /*public*/ interface INodeDeclaration<TState> : INodeDeclaration
        where TState : IGraphNodeState
    {
        new TState DefaultState { get; }
        void GetPorts(TState state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts);

        IGraphNodeState INodeDeclaration.DefaultState => DefaultState;
        bool INodeDeclaration.IsValidState(IGraphNodeState state) => state is TState;
        void INodeDeclaration.GetPorts(IGraphNodeState state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts)
        {
            GetPorts((TState)state, inputPorts, outputPorts);
        }
    }
}
