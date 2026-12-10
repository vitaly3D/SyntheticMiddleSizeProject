using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal sealed class ShaderWriter : IWriter<string>
    {
        const string kReturnSuffix = "Out";

        // Includes, then functions, then the call sites' statements.
        public string Write(IEnumerable<IDefinition> products)
        {
            var manifest = Collect(products);
            if (manifest.HasMessages)
                throw new InvalidOperationException(string.Join(" ", manifest.Messages));

            StringBuilder sb = new();
            foreach (var include in manifest.Includes)
                sb.AppendLine($"#include \"{GetIncludePath(include)}\"");
            foreach (var function in manifest.Functions)
                sb.AppendLine(GetCode(function));
            sb.AppendLine(WriteCallSites(manifest.CallSites));
            return Normalize(sb);
        }

        internal static ShaderManifest Collect(IEnumerable<IDefinition> definitions)
        {
            ShaderManifest contents = new();
            foreach (var definition in definitions)
                contents.Add(definition);
            return contents;
        }

        internal static string WriteCallSites(IEnumerable<IShaderCallSite> callSites, Func<IShaderCallSite, string, IShaderField> getOutputVariable = null)
        {
            BodyWriter writer = new(null, getOutputVariable);
            StringBuilder sb = new();
            foreach (var callSite in callSites)
                writer.Write(callSite, sb);
            return Normalize(sb);
        }

        internal static string GetIncludePath(IShaderIncludeDirective include)
        {
            var path = AssetDatabase.GUIDToAssetPath(include.AssetID);
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException($"No asset found for the include {include.AssetID}.");
            return path;
        }

        internal static string GetCode(IShaderFunction function)
        {
            if (function.OutputArguments != null)
                function = new ShaderFunction(function.Name, function.Namespace, function.Parameters, function.ReturnType, WriteBody(function));
            return ShaderObjectUtils.GenerateCode(function, false, true);
        }

        // Output always uses '\n' line endings.
        static string Normalize(StringBuilder sb) => sb.ToString().Replace("\r\n", "\n").TrimEnd();

        static string WriteBody(IShaderFunction function)
        {
            List<(string name, IShaderType type, bool isInput)> outputs = new();
            foreach (var param in function.Parameters)
                if (param.IsOutput)
                    outputs.Add((param.Name, param.ShaderType, param.IsInput));
            if (!ShaderObjectUtils.IsVoid(function.ReturnType))
                outputs.Add((ShaderObjectUtils.kReturnName, function.ReturnType, false));

            ShaderManifest body = new();
            foreach (var output in outputs)
                if (function.OutputArguments.TryGetValue(output.name, out var argument) && argument.IsReference)
                    body.Add(argument.Source);
            if (body.HasMessages)
                throw new InvalidOperationException($"'{function.Name}' can't be written: {string.Join(" ", body.Messages)}");

            BodyWriter writer = new(function.Parameters);
            StringBuilder sb = new();
            foreach (var callSite in body.CallSites)
                writer.Write(callSite, sb);

            // An inout parameter without a value keeps its input.
            foreach (var output in outputs)
            {
                function.OutputArguments.TryGetValue(output.name, out var argument);
                if (output.name == ShaderObjectUtils.kReturnName)
                    sb.AppendLine($"return {writer.Argument(argument, output.type)};");
                else if (argument.IsReference || argument.Expression != null || !output.isInput)
                    sb.AppendLine($"{output.name} = {writer.Argument(argument, output.type)};");
            }
            return Normalize(sb);
        }

        sealed class BodyWriter
        {
            readonly HashSet<string> m_names = new();
            readonly Dictionary<string, Dictionary<string, string>> m_locals = new();
            readonly Dictionary<string, IShaderCallSite> m_written = new();
            readonly Func<IShaderCallSite, string, IShaderField> m_getOutputVariable;

            public BodyWriter(IEnumerable<IShaderField> parameters, Func<IShaderCallSite, string, IShaderField> getOutputVariable = null)
            {
                m_getOutputVariable = getOutputVariable;
                if (parameters == null)
                    return;
                foreach (var param in parameters)
                    m_names.Add(param.Name);
            }

            public void Write(IShaderCallSite callSite, StringBuilder sb)
            {
                var function = callSite.Function;
                Dictionary<string, string> locals = new();
                m_locals[callSite.Name] = locals;
                m_written[callSite.Name] = callSite;

                List<string> arguments = new();
                foreach (var param in function.Parameters)
                {
                    callSite.Arguments.TryGetValue(param.Name, out var argument);
                    var input = param.IsInput ? Argument(argument, param.ShaderType) : null;
                    if (!param.IsOutput)
                    {
                        arguments.Add(input);
                        continue;
                    }

                    var (local, typeName) = Declare(callSite, param.Name, param.ShaderType);
                    locals[param.Name] = local;
                    sb.AppendLine(param.IsInput ? $"{typeName} {local} = {input};" : $"{typeName} {local};");
                    arguments.Add(local);
                }

                var call = Call(function, arguments);
                if (ShaderObjectUtils.IsVoid(function.ReturnType))
                {
                    sb.AppendLine($"{call};");
                    return;
                }

                var (result, resultType) = Declare(callSite, ShaderObjectUtils.kReturnName, function.ReturnType, kReturnSuffix);
                locals[ShaderObjectUtils.kReturnName] = result;
                sb.AppendLine($"{resultType} {result} = {call};");
            }

            (string name, string typeName) Declare(IShaderCallSite callSite, string output, IShaderType type, string suffix = null)
            {
                var variable = m_getOutputVariable?.Invoke(callSite, output);
                if (variable == null)
                    return (Reserve($"{callSite.Name}_{suffix ?? output}"), type.Name);
                if (!m_names.Add(variable.Name))
                    throw new InvalidOperationException($"'{variable.Name}' is supplied for more than one output.");
                return (variable.Name, variable.ShaderType?.Name ?? type.Name);
            }

            public string Argument(ShaderArgument argument, IShaderType type)
            {
                switch (argument.Source)
                {
                    case IShaderCallSite source:
                        if (m_written.TryGetValue(source.Name, out var written) && !ReferenceEquals(written, source) && !written.IsDuplicateOf(source))
                            throw new InvalidOperationException($"'{source.Name}' is referenced, but a different call site with that name was written.");
                        if (m_locals.TryGetValue(source.Name, out var locals) && locals.TryGetValue(argument.Member ?? ShaderObjectUtils.kReturnName, out var local))
                            return local;
                        throw new InvalidOperationException($"'{source.Name}' is referenced but wasn't written before the call sites that use it.");

                    case IShaderField field:
                        return argument.Member == null ? field.Name : $"{field.Name}.{argument.Member}";
                }

                return argument.Expression ?? $"({type.Name})0";
            }

            string Reserve(string name)
            {
                var unique = name;
                for (int i = 1; !m_names.Add(unique); ++i)
                    unique = $"{name}_{i}";
                return unique;
            }

            static string Call(IShaderFunction function, List<string> arguments)
            {
                StringBuilder call = new();
                foreach (var name in function.Namespace)
                    call.Append(name).Append("::");
                call.Append(function.Name).Append('(').Append(string.Join(", ", arguments)).Append(')');
                return call.ToString();
            }
        }
    }
}
