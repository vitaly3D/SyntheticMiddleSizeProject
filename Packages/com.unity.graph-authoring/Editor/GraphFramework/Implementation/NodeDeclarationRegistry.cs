using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor
{
    static class NodeDeclarationRegistry
    {
        class NodeDeclarationInfo
        {
            public string Name { get; set; }
            public string Description { get; set; }
            public IReadOnlyList<Type> TypeHierarchy { get; set; }
        }

        const string k_DeclarationSuffix = "NodeDeclaration";

        static readonly Dictionary<Type, INodeDeclaration> s_Declarations = new();
        static readonly Dictionary<INodeDeclaration, NodeDeclarationInfo> s_DeclarationInfos = new();

        public static T GetNodeDeclaration<T>() where T : INodeDeclaration => (T)GetNodeDeclaration(typeof(T));

        public static INodeDeclaration GetNodeDeclaration(string assemblyQualifiedName)
        {
            if (assemblyQualifiedName == null)
                throw new ArgumentNullException(nameof(assemblyQualifiedName));

            var type = Type.GetType(assemblyQualifiedName);
            if (type == null)
                throw new ArgumentException($"Type '{assemblyQualifiedName}' was not found.", nameof(assemblyQualifiedName));

            return GetNodeDeclaration(type);
        }

        public static INodeDeclaration GetNodeDeclaration(Type type)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));

            if (s_Declarations.TryGetValue(type, out var declaration))
                return declaration;

            if (type.IsAbstract || type.IsInterface || !typeof(INodeDeclaration).IsAssignableFrom(type))
                throw new ArgumentException($"Type '{type}' is not a concrete {nameof(INodeDeclaration)}.", nameof(type));

            if (type.GetConstructor(Type.EmptyTypes) == null)
                throw new ArgumentException($"Type '{type}' does not have a parameterless constructor.", nameof(type));

            declaration = (INodeDeclaration)Activator.CreateInstance(type);
            RegisterDeclaration(declaration);

            return declaration;
        }

        public static string GetNodeDeclarationName<T>(IGraphNodeState state = null) where T : INodeDeclaration
            => GetNodeDeclarationName(GetNodeDeclaration(typeof(T)), state);

        public static string GetNodeDeclarationName(Type type, IGraphNodeState state = null)
            => GetNodeDeclarationName(GetNodeDeclaration(type), state);

        public static string GetNodeDeclarationName(INodeDeclaration declaration, IGraphNodeState state = null)
        {
            if (declaration == null)
                throw new ArgumentNullException(nameof(declaration));

            if (declaration is IMultipleNodeDeclaration multipleDeclaration)
                return multipleDeclaration.GetName(state ?? declaration.DefaultState);

            return GetDeclarationInfo(declaration).Name;
        }

        public static string GetNodeDeclarationDescription<T>(IGraphNodeState state = null) where T : INodeDeclaration
            => GetNodeDeclarationDescription(GetNodeDeclaration(typeof(T)), state);

        public static string GetNodeDeclarationDescription(Type type, IGraphNodeState state = null)
            => GetNodeDeclarationDescription(GetNodeDeclaration(type), state);

        public static string GetNodeDeclarationDescription(INodeDeclaration declaration, IGraphNodeState state = null)
        {
            if (declaration == null)
                throw new ArgumentNullException(nameof(declaration));

            if (declaration is IMultipleNodeDeclaration multipleDeclaration)
                return multipleDeclaration.GetDescription(state ?? declaration.DefaultState);

            return GetDeclarationInfo(declaration).Description;
        }

        public static IReadOnlyList<Type> GetTypeHierarchy<T>() where T : INodeDeclaration
            => GetTypeHierarchy(GetNodeDeclaration(typeof(T)));

        public static IReadOnlyList<Type> GetTypeHierarchy(Type type)
            => GetTypeHierarchy(GetNodeDeclaration(type));

        public static IReadOnlyList<Type> GetTypeHierarchy(INodeDeclaration declaration)
        {
            if (declaration == null)
                throw new ArgumentNullException(nameof(declaration));

            return GetDeclarationInfo(declaration).TypeHierarchy;
        }

        static NodeDeclarationInfo GetDeclarationInfo(INodeDeclaration declaration)
        {
            var found = s_DeclarationInfos.TryGetValue(declaration, out var info);
            Debug.Assert(found, $"Declaration '{declaration.GetType()}' was not registered.");

            return info;
        }

        static void RegisterDeclaration(INodeDeclaration declaration)
        {
            var type = declaration.GetType();

            s_Declarations[type] = declaration;

            var displayName = type.GetCustomAttribute<DisplayNameAttribute>();
            var description = type.GetCustomAttribute<DescriptionAttribute>();

            s_DeclarationInfos[declaration] = new NodeDeclarationInfo
            {
                Name = displayName != null ? displayName.DisplayName : GetNameFromType(type),
                Description = description != null ? description.Description : string.Empty,
                TypeHierarchy = BuildTypeHierarchy(type),
            };
        }

        // The declaration types to probe for a node definition provider, most-specific first: the concrete type
        // and its declaration base classes, then the declaration interfaces from most-derived down to INodeDeclaration itself
        static IReadOnlyList<Type> BuildTypeHierarchy(Type declarationType)
        {
            var typeHierarchy = new List<Type>();

            for (var type = declarationType; type != null && typeof(INodeDeclaration).IsAssignableFrom(type); type = type.BaseType)
            {
                typeHierarchy.Add(type);
            }
            var baseTypeCount = typeHierarchy.Count;

            foreach (var candidate in declarationType.GetInterfaces())
            {
                if (typeof(INodeDeclaration).IsAssignableFrom(candidate))
                    typeHierarchy.Add(candidate);
            }
            var interfaceCount = typeHierarchy.Count - baseTypeCount;

            int InterfaceDepth(Type interfaceType)
            {
                var depth = 0;
                foreach (var baseInterface in interfaceType.GetInterfaces())
                {
                    if (typeof(INodeDeclaration).IsAssignableFrom(baseInterface))
                        depth++;
                }
                return depth;
            }

            typeHierarchy.Sort(baseTypeCount, interfaceCount,
                Comparer<Type>.Create((a, b) => InterfaceDepth(b).CompareTo(InterfaceDepth(a))));

            return typeHierarchy;
        }

        static string GetNameFromType(Type type)
        {
            var name = type.Name;
            if (name.EndsWith(k_DeclarationSuffix, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - k_DeclarationSuffix.Length);

            var builder = new StringBuilder(name.Length * 2);
            for (var i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsUpper(name[i]))
                    builder.Append(' ');
                builder.Append(name[i]);
            }

            return builder.ToString();
        }
    }
}
