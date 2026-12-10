using System;
using UnityEditor;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    internal sealed class ScriptedProviderAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class ProviderSourceAttribute : Attribute { }

    internal static class ProviderDiscovery
    {
        internal static void PopulateLibrary(ProviderLibrary lib)
        {
            foreach (var type in TypeCache.GetTypesWithAttribute<ScriptedProviderAttribute>())
            {
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(IProvider).IsAssignableFrom(type))
                {
                    Debug.LogError($"'{type}' is marked as a scripted provider but isn't a concrete IProvider.");
                    continue;
                }

                try
                {
                    if (!lib.TryAdd((IProvider)Activator.CreateInstance(type, true)))
                        Debug.LogError($"Scripted provider '{type}' wasn't added to the library: it has no provider key, or its key and version are already taken.");
                }
                catch (Exception e)
                {
                    Debug.LogError($"Scripted provider '{type}' couldn't be created.");
                    Debug.LogException(e.InnerException ?? e);
                }
            }

            foreach (var method in TypeCache.GetMethodsWithAttribute<ProviderSourceAttribute>())
            {
                var source = $"{method.DeclaringType}.{method.Name}";
                var parameters = method.GetParameters();
                if (!method.IsStatic || method.ContainsGenericParameters || parameters.Length != 1 || parameters[0].ParameterType != typeof(ProviderLibrary))
                {
                    Debug.LogError($"'{source}' is marked as a provider source but isn't a static method taking a ProviderLibrary.");
                    continue;
                }

                try
                {
                    method.Invoke(null, new object[] { lib });
                }
                catch (Exception e)
                {
                    Debug.LogError($"Provider source '{source}' failed.");
                    Debug.LogException(e.InnerException ?? e);
                }
            }
        }
    }
}
