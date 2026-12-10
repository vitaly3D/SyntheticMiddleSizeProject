using System.Collections.Generic;
using System.Collections.Immutable;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Graphs serialize the provider, not the definition; the provider builds the definition from its state and source asset.
    internal interface IProvider
    {
        ProviderInfo Info { get; }
        bool IsValid { get; }
        GUID AssetID => default;
        void Reload() { }

        IReadOnlyList<Message> Messages => ImmutableArray<Message>.Empty;

        void CopyStateFrom(IProvider source) { }

        IProvider Clone();
    }

    internal interface IProvider<out T> : IProvider where T : IDefinition
    {
        T Definition { get; }
        bool IProvider.IsValid => Definition?.IsValid ?? false;
    }
}
