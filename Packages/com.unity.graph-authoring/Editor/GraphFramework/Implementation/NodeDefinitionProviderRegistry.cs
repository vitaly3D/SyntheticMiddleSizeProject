using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    abstract class NodeDefinitionProviderRegistry
    {
        public abstract bool RegisterNodeDefinitionProvider(MethodInfo method);
    }

    class NodeDefinitionProviderRegistry<T> : NodeDefinitionProviderRegistry
    {
        public delegate T Provider(INodeDeclaration declaration, IGraphNodeState state, T reuse);

        public delegate void ProviderExtension<TDeclaration>(TDeclaration declaration, IGraphNodeState state, out T result, T reuse)
            where TDeclaration : INodeDeclaration;

        static NodeDefinitionProviderRegistry<T> Default { get; } = new();

        readonly Dictionary<Type, Provider> m_Providers = new();

        public Provider GetNodeDefinitionProvider<TDeclaration>() where TDeclaration : INodeDeclaration
        {
            return GetNodeDefinitionProvider(typeof(TDeclaration));
        }

        public Provider GetNodeDefinitionProvider(Type declarationType)
        {
            if (!typeof(INodeDeclaration).IsAssignableFrom(declarationType))
            {
                Debug.Assert(false, $"Type '{declarationType}' is not an {nameof(INodeDeclaration)}.");
                return null;
            }

            return m_Providers.TryGetValue(declarationType, out var provider) ? provider : null;
        }

        public static Provider GetDefaultNodeDefinitionProvider<TDeclaration>() where TDeclaration : INodeDeclaration
        {
            return GetDefaultNodeDefinitionProvider(typeof(TDeclaration));
        }

        public static Provider GetDefaultNodeDefinitionProvider(Type declarationType)
        {
            if (!typeof(INodeDeclaration).IsAssignableFrom(declarationType))
            {
                Debug.Assert(false, $"Type '{declarationType}' is not an {nameof(INodeDeclaration)}.");
                return null;
            }

            var provider = Default.GetNodeDefinitionProvider(declarationType);
            if (provider != null)
                return provider;

            if (typeof(INodeDefinitionProvider<T>).IsAssignableFrom(declarationType))
            {
                Default.RegisterNodeDefinitionProvider(declarationType, (declaration, state, reuse) =>
                {
                    ((INodeDefinitionProvider<T>)declaration).Define(state, out var result, reuse);
                    return result;
                });
                return Default.GetNodeDefinitionProvider(declarationType);
            }

            foreach (var method in TypeCache.GetMethodsWithAttribute<NodeDefinitionProviderAttribute>())
            {
                var methodNamespace = method.DeclaringType?.Namespace;
                if (methodNamespace != null && methodNamespace != declarationType.Namespace)
                    continue;

                var parameters = method.GetParameters();
                if (parameters.Length > 0 && parameters[0].ParameterType == declarationType)
                    Default.RegisterNodeDefinitionProvider(method);
            }

            return Default.GetNodeDefinitionProvider(declarationType);
        }

        public bool RegisterNodeDefinitionProvider<TDeclaration>() where TDeclaration : INodeDeclaration, INodeDefinitionProvider<T>
        {
            return RegisterNodeDefinitionProvider<TDeclaration>((declaration, state, reuse) =>
            {
                ((TDeclaration)declaration).Define(state, out var result, reuse);
                return result;
            });
        }

        public bool RegisterNodeDefinitionProvider<TDeclaration>(ProviderExtension<TDeclaration> providerExtension) where TDeclaration : INodeDeclaration
        {
            if (providerExtension == null)
            {
                Debug.Assert(false, $"Provider for '{typeof(TDeclaration)}' must not be null.");
                return false;
            }

            return RegisterNodeDefinitionProvider<TDeclaration>((declaration, state, reuse) =>
            {
                providerExtension((TDeclaration)declaration, state, out var result, reuse);
                return result;
            });
        }

        public bool RegisterNodeDefinitionProvider<TDeclaration>(MethodInfo method) where TDeclaration : INodeDeclaration
        {
            if (method == null)
            {
                Debug.Assert(false, "Provider method must not be null.");
                return false;
            }

            var parameters = method.GetParameters();
            if (parameters.Length == 0 || parameters[0].ParameterType != typeof(TDeclaration))
                return false;

            return RegisterNodeDefinitionProvider(method);
        }

        public override bool RegisterNodeDefinitionProvider(MethodInfo method)
        {
            if (method == null)
            {
                Debug.Assert(false, "Provider method must not be null.");
                return false;
            }

            var parameters = method.GetParameters();
            var hasReuse = parameters.Length == 4;
            var matchesSignature = method.IsDefined(typeof(ExtensionAttribute), false)
                && method.ReturnType == typeof(void)
                && (parameters.Length == 3 || hasReuse)
                && typeof(INodeDeclaration).IsAssignableFrom(parameters[0].ParameterType)
                && parameters[1].ParameterType == typeof(IGraphNodeState)
                && parameters[2].IsOut
                && parameters[2].ParameterType == typeof(T).MakeByRefType()
                && (!hasReuse || parameters[3].ParameterType == typeof(T));

            if (!matchesSignature)
                return false;

            return RegisterNodeDefinitionProvider(parameters[0].ParameterType, (declaration, state, reuse) =>
            {
                var args = hasReuse
                    ? new object[] { declaration, state, null, reuse }
                    : new object[] { declaration, state, null };
                method.Invoke(null, args);
                return (T)args[2];
            });
        }

        public bool RegisterNodeDefinitionProvider<TDeclaration>(Provider provider) where TDeclaration : INodeDeclaration
        {
            return RegisterNodeDefinitionProvider(typeof(TDeclaration), provider);
        }

        public bool RegisterNodeDefinitionProvider(Type declarationType, Provider provider)
        {
            if (provider == null)
            {
                Debug.Assert(false, $"Provider for '{declarationType}' must not be null.");
                return false;
            }

            var added = m_Providers.TryAdd(declarationType, provider);
            Debug.Assert(added, $"A provider for '{declarationType}' is already registered.");
            return added;
        }

        public void UnregisterNodeDefinitionProvider<TDeclaration>() where TDeclaration : INodeDeclaration
        {
            UnregisterNodeDefinitionProvider(typeof(TDeclaration));
        }

        public void UnregisterNodeDefinitionProvider(Type declarationType)
        {
            m_Providers.Remove(declarationType);
        }

        public void Clear()
        {
            m_Providers.Clear();
        }
    }
}
