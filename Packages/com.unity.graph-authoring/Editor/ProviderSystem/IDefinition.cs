using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // What something is, as immutable data. Providers resolve definitions, producers turn them
    // into new definitions (products), and writers turn products into output.
    internal interface IDefinition
    {
        bool IsValid { get; }
        string Name { get; }
        IEnumerable<string> Namespace => ImmutableArray<string>.Empty;

        IEnumerable<IDefinition> Dependencies => ImmutableArray<IDefinition>.Empty;

        // Defined outside the output, so it's referred to but never written.
        bool HasExternalDefinition => false;

        // Definitions sharing a key must be duplicates of each other; anything else is a conflict.
        string DedupeKey { get; }

        // Whether 'other' can stand in for this definition without changing the output.
        bool IsDuplicateOf(IDefinition other) => Equals(other);
    }
}
