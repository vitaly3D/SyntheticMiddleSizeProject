using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Merges what a set of definitions needs, in dependency order.
    internal sealed class ShaderManifest
    {
        public List<IDefinition> Definitions { get; } = new();

        public List<Message> Messages { get; } = new();
        public bool HasMessages => Messages.Count > 0;

        public IEnumerable<IShaderIncludeDirective> Includes => OfKind<IShaderIncludeDirective>();
        public IEnumerable<IShaderFunction> Functions => OfKind<IShaderFunction>();
        public IEnumerable<IShaderCallSite> CallSites => OfKind<IShaderCallSite>();

        readonly Dictionary<string, IDefinition> m_byKey = new();
        readonly HashSet<Message> m_reported = new();

        public void Add(IDefinition definition)
        {
            if (definition == null || !TryAdd(definition))
                return;

            foreach (var dependency in definition.Dependencies)
                Add(dependency);
            if (!definition.HasExternalDefinition)
                Definitions.Add(definition);
        }

        IEnumerable<T> OfKind<T>()
        {
            foreach (var definition in Definitions)
                if (definition is T kind)
                    yield return kind;
        }

        // A different definition with the same dedupe key is reported as a conflict.
        bool TryAdd(IDefinition definition)
        {
            if (!definition.IsValid)
            {
                AddMessage(new Message($"'{definition.Name}' is invalid and was left out.", MessageSeverity.Error));
                return false;
            }

            var key = definition.DedupeKey;
            if (m_byKey.TryAdd(key, definition))
                return true;

            var existing = m_byKey[key];
            if (!ReferenceEquals(existing, definition) && !existing.IsDuplicateOf(definition))
                AddMessage(new Message($"'{definition.Name}' is defined more than once with different contents.", MessageSeverity.Error));
            return false;
        }

        void AddMessage(Message message)
        {
            if (m_reported.Add(message))
                Messages.Add(message);
        }
    }
}
