using System;
using System.Collections.Generic;
using UnityEditor;

namespace Unity.GraphAuthoring.Editor
{
    internal class GraphContext
    {
        readonly Dictionary<Type, NodeDefinitionProviderRegistry> m_ContextProviders = new();
        readonly Dictionary<Type, NodeDefinitionProviderRegistry> m_Overrides = new();

        public GraphContext()
        {
            var contextNamespace = GetType().Namespace;

            if (string.IsNullOrEmpty(contextNamespace))
                return;

            foreach (var method in TypeCache.GetMethodsWithAttribute<NodeDefinitionProviderAttribute>())
            {
                if (method.DeclaringType?.Namespace != contextNamespace)
                    continue;

                var parameters = method.GetParameters();
                if ((parameters.Length != 3 && parameters.Length != 4) || !parameters[2].IsOut)
                    continue;

                // Ignore methods that are directly visible to the declaration, because they are already in default registry
                var declarationType = parameters[0].ParameterType;
                if (declarationType.Namespace == contextNamespace)
                    continue;

                var valueType = parameters[2].ParameterType.GetElementType();
                GetOrCreateRegistry(m_ContextProviders, valueType).RegisterNodeDefinitionProvider(method);
            }
        }

        public virtual bool IsDeclarationSupported(INodeDeclaration declaration) => true;

        public virtual INodeDefinition<T> DefineAs<T>(IGraphNode node, T reuse = default)
        {
            var provider = ResolveNodeDefinitionProvider<T>(node.Declaration);
            return provider == null ? null : CreateDefinition(node, provider(node.Declaration, node.State, reuse));
        }

        public virtual bool CanDefineAs<T>(INodeDeclaration declaration) => ResolveNodeDefinitionProvider<T>(declaration) != null;

        public void OverrideNodeDefinitionProvider<TDeclaration, T>(NodeDefinitionProviderRegistry<T>.Provider provider)
            where TDeclaration : INodeDeclaration
        {
            var overrides = GetOverrideDefinitionProviders<T>();
            overrides.UnregisterNodeDefinitionProvider<TDeclaration>();
            overrides.RegisterNodeDefinitionProvider<TDeclaration>(provider);
        }

        protected virtual INodeDefinition<T> CreateDefinition<T>(IGraphNode node, T value) => new NodeDefinition<T>(node.Id, node.Declaration.GetType(), value);

        protected NodeDefinitionProviderRegistry<T> GetContextDefinitionProviders<T>() => GetOrCreateRegistry<T>(m_ContextProviders);

        protected NodeDefinitionProviderRegistry<T> GetOverrideDefinitionProviders<T>() => GetOrCreateRegistry<T>(m_Overrides);

        protected NodeDefinitionProviderRegistry<T>.Provider GetNodeDefinitionProviderForType<T>(Type declarationType)
        {
            var provider = GetOverrideDefinitionProviders<T>().GetNodeDefinitionProvider(declarationType);
            provider ??= GetContextDefinitionProviders<T>().GetNodeDefinitionProvider(declarationType);
            provider ??= NodeDefinitionProviderRegistry<T>.GetDefaultNodeDefinitionProvider(declarationType);
            return provider;
        }

        protected NodeDefinitionProviderRegistry<T>.Provider ResolveNodeDefinitionProvider<T>(INodeDeclaration declaration)
        {
            foreach (var declarationType in NodeDeclarationRegistry.GetTypeHierarchy(declaration))
            {
                var provider = GetNodeDefinitionProviderForType<T>(declarationType);
                if (provider != null)
                    return provider;
            }

            return null;
        }

        protected static NodeDefinitionProviderRegistry<T> GetOrCreateRegistry<T>(Dictionary<Type, NodeDefinitionProviderRegistry> registries)
        {
            return (NodeDefinitionProviderRegistry<T>)GetOrCreateRegistry(registries, typeof(T));
        }

        protected static NodeDefinitionProviderRegistry GetOrCreateRegistry(Dictionary<Type, NodeDefinitionProviderRegistry> registries, Type valueType)
        {
            if (!registries.TryGetValue(valueType, out var registry))
            {
                registry = (NodeDefinitionProviderRegistry)Activator.CreateInstance(typeof(NodeDefinitionProviderRegistry<>).MakeGenericType(valueType));
                registries.Add(valueType, registry);
            }

            return registry;
        }
    }
}
