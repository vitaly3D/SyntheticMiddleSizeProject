using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IProducer
    {
        IDefinition Produce(IDefinition definition, ProducerContext context, out IReadOnlyList<Message> messages);
    }

    internal interface IProducer<in TDefinition, out TProduct> : IProducer
        where TDefinition : IDefinition
        where TProduct : IDefinition
    {
        TProduct Produce(TDefinition definition, ProducerContext context, out IReadOnlyList<Message> messages);

        IDefinition IProducer.Produce(IDefinition definition, ProducerContext context, out IReadOnlyList<Message> messages)
        {
            if (definition is TDefinition typed)
                return Produce(typed, context, out messages);
            messages = ImmutableArray<Message>.Empty;
            return null;
        }
    }

    internal sealed class ProducerContext
    {
        public string NameHint { get; }

        // TODO: ShaderArgument is shader-specific; replace it with a domain-neutral argument.
        public IReadOnlyDictionary<string, ShaderArgument> Arguments { get; }

        internal ProducerContext(string nameHint, IReadOnlyDictionary<string, ShaderArgument> arguments = null)
        {
            NameHint = nameHint;
            Arguments = arguments ?? ImmutableDictionary<string, ShaderArgument>.Empty;
        }
    }
}
