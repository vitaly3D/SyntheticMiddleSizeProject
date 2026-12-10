using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal sealed class CallProducer : IProducer<IShaderFunction, IShaderCallSite>
    {
        public IShaderCallSite Produce(IShaderFunction function, ProducerContext context, out IReadOnlyList<Message> messages)
        {
            messages = ImmutableArray<Message>.Empty;
            if (function == null || !function.IsValid)
                return null;

            Dictionary<string, ShaderArgument> arguments = new();
            ShaderManifest upstream = new();

            // A reference brings its upstream along; anything else is a value or the literal default.
            foreach (var param in function.Parameters)
            {
                if (!param.IsInput)
                    continue;
                if (context.Arguments.TryGetValue(param.Name, out var argument) && argument.IsReference)
                {
                    arguments[param.Name] = argument;
                    upstream.Add(argument.Source);
                }
                else
                    arguments[param.Name] = ShaderArgument.Value(argument.Expression ?? LiteralDefault(param));
            }
            upstream.Add(function);

            messages = upstream.Messages;

            return new ShaderCallSite(context.NameHint, function, arguments, upstream.Definitions);
        }

        // A literal default is comma-separated values for now, so it's written as a constructor of the field's type.
        static string LiteralDefault(IShaderField param)
            => param.Production.Default is LiteralDefault literal ? $"{param.ShaderType.Name}({literal.Text})" : null;
    }
}
