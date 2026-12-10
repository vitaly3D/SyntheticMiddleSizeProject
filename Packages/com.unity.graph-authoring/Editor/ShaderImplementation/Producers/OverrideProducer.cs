using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Produces an override definition for a virtual function from a call stack.
    internal sealed class OverrideProducer : IProducer<IVirtualFunction, IShaderFunction>
    {
        public IShaderFunction Produce(IVirtualFunction virtualFunction, ProducerContext context, out IReadOnlyList<Message> messages)
        {
            messages = ImmutableArray<Message>.Empty;
            if (virtualFunction == null || !virtualFunction.IsValid)
                return null;

            Dictionary<string, ShaderArgument> outputArguments = new();
            ShaderManifest body = new();

            // An unconnected output gets no argument.
            void Connect(string name)
            {
                if (!context.Arguments.TryGetValue(name, out var argument))
                    return;
                outputArguments[name] = argument;
                if (argument.IsReference)
                    body.Add(argument.Source);
            }

            foreach (var param in virtualFunction.Parameters)
                if (param.IsOutput)
                    Connect(param.Name);
            if (!ShaderObjectUtils.IsVoid(virtualFunction.ReturnType))
                Connect(ShaderObjectUtils.kReturnName);

            messages = body.Messages;

            var returnType = virtualFunction.ReturnType ?? new ShaderType(ShaderObjectUtils.kVoidTypeName);
            return new ShaderFunction(virtualFunction.Name, virtualFunction.Namespace, virtualFunction.Parameters, returnType, null, false, GetBodyDependencies(body), outputArguments);
        }

        // The calls become the override's body; the rest is what the body needs.
        static List<IDefinition> GetBodyDependencies(ShaderManifest body)
        {
            List<IDefinition> dependencies = new();
            foreach (var definition in body.Definitions)
                if (definition is not IShaderCallSite)
                    dependencies.Add(definition);
            return dependencies;
        }
    }
}
