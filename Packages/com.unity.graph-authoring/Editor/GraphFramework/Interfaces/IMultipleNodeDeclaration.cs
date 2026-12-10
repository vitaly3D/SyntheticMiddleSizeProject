using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor
{
    /*public*/ interface IMultipleNodeDeclaration : INodeDeclaration
    {
        IReadOnlyCollection<IGraphNodeState> Presets { get; }

        string GetName(IGraphNodeState state);
        string GetDescription(IGraphNodeState state) => null;
    }

    /*public*/ interface IMultipleNodeDeclaration<TState> : IMultipleNodeDeclaration, INodeDeclaration<TState>
        where TState : class, IGraphNodeState
    {
        new IReadOnlyCollection<TState> Presets { get; }

        string GetName(TState state);
        string GetDescription(TState state) => null;

        IReadOnlyCollection<IGraphNodeState> IMultipleNodeDeclaration.Presets => Presets;
        string IMultipleNodeDeclaration.GetName(IGraphNodeState state) => GetName((TState)state);
        string IMultipleNodeDeclaration.GetDescription(IGraphNodeState state) => GetDescription((TState)state);
    }
}
