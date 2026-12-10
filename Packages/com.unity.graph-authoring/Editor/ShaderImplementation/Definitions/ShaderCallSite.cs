using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // A call to a function in generated code. Its name identifies it, so it must be unique among the calls merged together.
    internal interface IShaderCallSite : IDefinition
    {
        IShaderFunction Function { get; }

        // Keyed by input parameter name; the order comes from the function's parameters.
        IReadOnlyDictionary<string, ShaderArgument> Arguments { get; }

        // Preceding calls, in order.
        IReadOnlyList<IShaderCallSite> CallStack { get; }

        string IDefinition.DedupeKey => "call:" + Name;
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IShaderCallSite callSite && ShaderObjectUtils.AreDuplicates(this, callSite);
    }

    // Either a reference to another definition's output, written as its variable, or an inline value.
    internal readonly struct ShaderArgument
    {
        public IDefinition Source { get; }

        // Member field, output parameter, or null for a function return or the field itself.
        public string Member { get; }

        public string Expression { get; }

        public bool IsReference => Source != null;

        ShaderArgument(IDefinition source, string member, string value)
        {
            Source = source;
            Member = member;
            Expression = value;
        }

        internal bool IsDuplicateOf(ShaderArgument other)
        {
            if (IsReference != other.IsReference)
                return false;
            if (!IsReference)
                return Expression == other.Expression;
            return Member == other.Member && ShaderObjectUtils.SameDefinition(Source, other.Source);
        }

        internal static ShaderArgument Reference(IDefinition source, string member = null) => new(source, member, null);
        internal static ShaderArgument Value(string value) => new(null, null, value);
    }

    internal readonly struct ShaderCallSite : IShaderCallSite
    {
        public bool IsValid { get; }
        public string Name { get; }
        public IShaderFunction Function { get; }
        public IReadOnlyDictionary<string, ShaderArgument> Arguments { get; }
        public IReadOnlyList<IShaderCallSite> CallStack { get; }
        public IEnumerable<IDefinition> Dependencies { get; }

        internal ShaderCallSite(string name, IShaderFunction function, IReadOnlyDictionary<string, ShaderArgument> arguments,
            IEnumerable<IDefinition> dependencies = null)
        {
            IsValid = !string.IsNullOrEmpty(name) && (function?.IsValid ?? false);
            Name = name;
            Function = function;
            Arguments = arguments?.ToImmutableDictionary() ?? ImmutableDictionary<string, ShaderArgument>.Empty;
            var allDependencies = dependencies?.ToImmutableArray() ?? ImmutableArray<IDefinition>.Empty;
            Dependencies = allDependencies;
            List<IShaderCallSite> callStack = new();
            foreach (var dependency in allDependencies)
                if (dependency is IShaderCallSite callSite)
                    callStack.Add(callSite);
            CallStack = callStack.ToImmutableArray();
        }
    }
}
