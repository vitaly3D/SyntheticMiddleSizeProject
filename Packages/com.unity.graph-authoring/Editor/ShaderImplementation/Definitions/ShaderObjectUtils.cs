using System;
using System.Collections.Generic;
using System.Text;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal static class ShaderObjectUtils
    {
        // Refers to a function's return value as if it were a parameter.
        internal const string kReturnName = "return";

        internal const string kVoidTypeName = "void";

        internal static bool IsVoid(IShaderType type) => type == null || type.Name == kVoidTypeName;

        internal static IShaderField MakeReturnField(IShaderFunction function, string name = kReturnName)
        {
            var presentation = function.Presentation;
            return new ShaderField(name, false, true, function.ReturnType,
                presentation: new FieldPresentationData(presentation.ReturnDisplayName, presentation.ReturnTooltip));
        }

        internal static bool AreDuplicates(IShaderFunction a, IShaderFunction b)
        {
            if (((IDefinition)a).DedupeKey != ((IDefinition)b).DedupeKey || a.HasExternalDefinition != b.HasExternalDefinition
                || (a is IVirtualFunction) != (b is IVirtualFunction))
                return false;
            if (!a.HasExternalDefinition && a.FunctionBody != b.FunctionBody)
                return false;
            if (!SameNames(a.Parameters, b.Parameters) || !SameDefinitions(a.Dependencies, b.Dependencies))
                return false;
            return SameArguments(a.OutputArguments, b.OutputArguments);
        }

        internal static bool AreDuplicates(IShaderCallSite a, IShaderCallSite b)
            => a.Name == b.Name && SameDefinition(a.Function, b.Function) && SameArguments(a.Arguments, b.Arguments);

        internal static bool AreDuplicates(IShaderStruct a, IShaderStruct b)
            => ((IDefinition)a).DedupeKey == ((IDefinition)b).DedupeKey && a.HasExternalDefinition == b.HasExternalDefinition
                && (a is IPartialStruct) == (b is IPartialStruct) && SameDefinitions(a.Fields, b.Fields) && SameDefinitions(a.Dependencies, b.Dependencies);

        internal static bool AreDuplicates(IVirtualFunction a, IVirtualFunction b)
            => AreDuplicates((IShaderFunction)a, b) && a.IsPureVirtual == b.IsPureVirtual && SameDefinitions(a.Passes, b.Passes);

        internal static bool AreDuplicates(IShaderInterface a, IShaderInterface b)
            => ((IDefinition)a).DedupeKey == ((IDefinition)b).DedupeKey && a.BaseShaderAssetID == b.BaseShaderAssetID
                && SameDefinitions(a.Passes, b.Passes) && SameDefinitions(a.VirtualFunctions, b.VirtualFunctions)
                && SameDefinitions(a.PartialStructs, b.PartialStructs) && SameDefinitions(a.Fields, b.Fields);

        // Shared upstream arrives as the same object, so the deep comparison only runs for genuine collisions.
        internal static bool SameDefinition(IDefinition a, IDefinition b)
            => ReferenceEquals(a, b) || (a != null && b != null && a.IsDuplicateOf(b));

        // Null counts as empty.
        internal static bool SameSequence<T>(IEnumerable<T> a, IEnumerable<T> b)
        {
            using var left = (a ?? Array.Empty<T>()).GetEnumerator();
            using var right = (b ?? Array.Empty<T>()).GetEnumerator();
            while (left.MoveNext())
                if (!right.MoveNext() || !EqualityComparer<T>.Default.Equals(left.Current, right.Current))
                    return false;
            return !right.MoveNext();
        }

        static bool SameNames(IEnumerable<IShaderField> a, IEnumerable<IShaderField> b)
        {
            using var left = (a ?? Array.Empty<IShaderField>()).GetEnumerator();
            using var right = (b ?? Array.Empty<IShaderField>()).GetEnumerator();
            while (left.MoveNext())
                if (!right.MoveNext() || left.Current.Name != right.Current.Name)
                    return false;
            return !right.MoveNext();
        }

        static bool SameDefinitions(IEnumerable<IDefinition> a, IEnumerable<IDefinition> b)
        {
            using var left = (a ?? Array.Empty<IDefinition>()).GetEnumerator();
            using var right = (b ?? Array.Empty<IDefinition>()).GetEnumerator();
            while (left.MoveNext())
                if (!right.MoveNext() || !SameDefinition(left.Current, right.Current))
                    return false;
            return !right.MoveNext();
        }

        static bool SameArguments(IReadOnlyDictionary<string, ShaderArgument> a, IReadOnlyDictionary<string, ShaderArgument> b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            if (a.Count != b.Count)
                return false;
            foreach (var pair in a)
                if (!b.TryGetValue(pair.Key, out var other) || !pair.Value.IsDuplicateOf(other))
                    return false;
            return true;
        }

        internal static string QualifyName(IDefinition obj, string separator = "::")
        {
            if (obj == null || !obj.IsValid)
                return null;
            return QualifyName(obj.Namespace, obj.Name, separator);
        }

        internal static string QualifyName(IEnumerable<string> enclosingNamespace, string name, string separator = "::")
        {
            StringBuilder builder = new();
            if (enclosingNamespace != null)
                foreach (var part in enclosingNamespace)
                    builder.Append($"{part}{separator}");
            builder.Append(name);
            return builder.ToString();
        }

        internal static string QualifySignature(IShaderFunction obj, bool includeNamespace = true)
        {
            if (obj == null || !obj.IsValid)
                return null;

            StringBuilder builder = new();
            builder.Append($"{QualifyName(obj.ReturnType)} ");
            builder.Append(includeNamespace ? QualifyName(obj) : obj.Name);
            builder.Append("(");

            bool first = true;
            if (obj.Parameters != null)
            {
                foreach (var param in obj.Parameters)
                {
                    if (!first) builder.Append(", ");
                    first = false;
                    var direction = param.IsInput && param.IsOutput ? "inout" : param.IsOutput ? "out" : "in";
                    builder.Append($"{direction} {QualifyName(param.ShaderType)}");
                }
            }
            builder.Append(")");

            return builder.ToString();
        }

        private static string DeclareField(IShaderField a)
        {
            (string typeName, string arraySpec) SplitTypeName(string typeName)
            {
                int i = typeName.IndexOf('[');
                return i == -1 ? (typeName, "") : (typeName.Substring(0, i).TrimEnd(), typeName.Substring(i));
            }

            var t = SplitTypeName(a.ShaderType.Name);
            string access = a.IsInput && a.IsOutput ? "inout " : a.IsOutput ? "out " : "";
            return $"{access}{t.typeName} {a.Name}{t.arraySpec}";
        }

        internal static string GenerateCode(IShaderFunction func, bool export = true, bool generateNamespace = true)
        {
            StringBuilder sb = new();

            if (generateNamespace)
                foreach (var name in func.Namespace)
                    sb.Append($"namespace {name} {{\n");

            if (export)
                sb.Append("UNITY_EXPORT_REFLECTION ");
            sb.Append($"{func.ReturnType.Name} {func.Name}(");

            bool first = true;
            foreach (var param in func.Parameters)
            {
                if (!first) sb.Append(", ");
                first = false;
                sb.Append(DeclareField(param));
            }
            sb.Append(")\n{\n");
            foreach (var line in Dedent(func.FunctionBody))
                sb.Append(line.Length > 0 ? "    " : string.Empty).Append(line).Append('\n');
            sb.Append('}');

            if (generateNamespace)
                foreach (var name in func.Namespace)
                    sb.Append($"\n}} /*{name}*/");

            return sb.ToString().Replace("\r\n", "\n");
        }

        // The body's lines without the indentation they share, or surrounding blank lines.
        static List<string> Dedent(string body)
        {
            var lines = (body ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            int start = 0, end = lines.Length;
            while (start < end && string.IsNullOrWhiteSpace(lines[start]))
                ++start;
            while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
                --end;

            int indent = int.MaxValue;
            for (int i = start; i < end; ++i)
                if (!string.IsNullOrWhiteSpace(lines[i]))
                    indent = Math.Min(indent, lines[i].Length - lines[i].TrimStart(' ', '\t').Length);

            List<string> result = new();
            for (int i = start; i < end; ++i)
                result.Add(string.IsNullOrWhiteSpace(lines[i]) ? string.Empty : lines[i].Substring(indent).TrimEnd());
            return result;
        }
    }
}
