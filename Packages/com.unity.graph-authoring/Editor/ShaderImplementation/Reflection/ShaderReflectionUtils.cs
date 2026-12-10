using System;
using System.Collections.Generic;
using UnityEditor.ShaderApiReflection;
using UnityEditor;
using GUID = UnityEngine.GUID;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection
{
    internal static class ShaderReflectionUtils
    {
        static string DescribeAsset(GUID assetID)
        {
            var path = AssetDatabase.GUIDToAssetPath(assetID);
            return string.IsNullOrEmpty(path) ? assetID.ToString() : path;
        }

        internal static Message NotFound(string kind, string key, GUID assetID)
            => new(key != null
                ? $"No {kind} '{key}' could be loaded from '{DescribeAsset(assetID)}'."
                : $"No {kind} could be loaded from '{DescribeAsset(assetID)}'.", MessageSeverity.Error);

        static string EvaluateProviderKey(IReadOnlyDictionary<string, string> rawHints, IShaderFunction function)
            => HintResolver.ReadProviderKey(rawHints) ?? ShaderObjectUtils.QualifySignature(function);

        static string EvaluateProviderKey(ReflectedFunction reflected)
            => EvaluateProviderKey(reflected.Hints, BuildUnresolvedFunction(reflected));

        static string EvaluateProviderKey(ReflectedStruct reflected)
            => HintResolver.ReadProviderKey(reflected.Hints) ?? ShaderObjectUtils.QualifyName(reflected.EnclosingNamespace, reflected.Name);

        internal static bool TryFindShaderInclude(GUID assetID, out ShaderIncludeReflection include)
        {
            include = AssetDatabase.LoadAssetByGUID<ShaderInclude>(assetID)?.Reflection;
            return include != null;
        }

        internal static List<(string key, string version)> GetReflectedFunctionKeys(ShaderIncludeReflection include)
        {
            List<(string key, string version)> keys = new();
            foreach (var func in include.ReflectedFunctions)
                keys.Add((EvaluateProviderKey(func), HintResolver.ReadVersion(func.Hints)));
            return keys;
        }

        internal static List<(string key, string version)> GetReflectedStructKeys(ShaderIncludeReflection include)
        {
            List<(string key, string version)> keys = new();
            foreach (var reflected in include.ReflectedStructs)
                keys.Add((EvaluateProviderKey(reflected), HintResolver.ReadVersion(reflected.Hints)));
            return keys;
        }

        internal static bool TryFindReflectedFunction(GUID assetID, string providerKey, string version, out ReflectedFunction reflected)
        {
            reflected = default;
            return TryFindShaderInclude(assetID, out var include) && TryFindVersion(include.ReflectedFunctions, EvaluateProviderKey, providerKey, version, out reflected);
        }

        internal static bool TryFindReflectedStruct(GUID assetID, string providerKey, string version, out ReflectedStruct reflected)
        {
            reflected = default;
            return TryFindShaderInclude(assetID, out var include) && TryFindVersion(include.ReflectedStructs, EvaluateProviderKey, providerKey, version, out reflected);
        }

        // Null or empty means unversioned; a version that isn't declared falls back to the key's newest.
        static bool TryFindVersion<T>(IEnumerable<T> declarations, Func<T, string> keyOf, string providerKey, string version, out T found) where T : IHasHints
        {
            found = default;
            var wanted = string.IsNullOrEmpty(version) ? ProviderInfo.kUnversioned : version;
            string newest = null;
            foreach (var declaration in declarations)
            {
                if (keyOf(declaration) != providerKey)
                    continue;

                var declared = HintResolver.ReadVersion(declaration.Hints) ?? ProviderInfo.kUnversioned;
                if (declared == wanted)
                {
                    found = declaration;
                    return true;
                }
                if (newest == null || ProviderInfo.CompareVersion(declared, newest) < 0)
                {
                    found = declaration;
                    newest = declared;
                }
            }
            return newest != null;
        }

        static IShaderFunction BuildUnresolvedFunction(ReflectedFunction reflected)
            => BuildUnresolvedFunction(reflected.Name, reflected.EnclosingNamespace, reflected.ReturnTypeName, reflected.Parameters, reflected.BodyText);

        internal static IShaderFunction BuildUnresolvedFunction(string name, IEnumerable<string> enclosingNamespace, string returnTypeName, IReadOnlyList<ReflectedParameter> parameters, string body, bool ignoreInputRestriction = false)
        {
            var returnType = ToShaderType(returnTypeName);
            List<IShaderField> fields = new();
            foreach (var param in parameters)
                fields.Add(new ShaderField(param.Name, ignoreInputRestriction || IsInput(param), IsOutput(param), ToShaderType(param.TypeName)));
            return new ShaderFunction(name, enclosingNamespace, fields, returnType, body);
        }

        static bool IsInput(ReflectedParameter param)
            => param.DirectionFlags == ReflectedParameter.Direction.In || param.DirectionFlags == ReflectedParameter.Direction.InOut;

        static bool IsOutput(ReflectedParameter param)
            => param.DirectionFlags == ReflectedParameter.Direction.Out || param.DirectionFlags == ReflectedParameter.Direction.InOut;

        static IShaderType ToShaderType(string typeName)
            => new ShaderType(typeName);

        // A struct the same include declares is named as it's declared, so its namespace needn't be hinted.
        static IShaderType ToShaderType(string typeName, IEnumerable<string> scope, IReadOnlyList<ReflectedStruct> declaredStructs)
        {
            if (declaredStructs != null)
            {
                List<string> enclosing = new(scope ?? Array.Empty<string>());
                for (int count = enclosing.Count; count >= 0; --count)
                {
                    var name = ShaderObjectUtils.QualifyName(enclosing.GetRange(0, count), typeName);
                    foreach (var declared in declaredStructs)
                        if (ShaderObjectUtils.QualifyName(declared.EnclosingNamespace, declared.Name) == name)
                            return new ShaderType(declared.Name, declared.EnclosingNamespace);
                }
            }
            return ToShaderType(typeName);
        }

        // Hints are resolved and turned into the definition's typed data here; they're not kept. Their messages go to 'messages'.
        internal static IShaderFunction ToShaderFunction(ReflectedFunction reflected, GUID assetID, List<Message> messages, out ProviderInfo providerInfo)
        {
            messages ??= new List<Message>();
            List<IReadOnlyDictionary<string, string>> parameterHints = new();
            foreach (var param in reflected.Parameters)
                parameterHints.Add(param.Hints);

            if (HintResolver.ReadProviderKey(reflected.Hints) == null)
                messages.Add(new Message($"{Func.kProviderKey}: Expected; but none found for '{reflected.Name}'.", MessageSeverity.Warning));

            var includes = assetID == default ? null : new IDefinition[] { new ShaderIncludeDirective(assetID) };
            var declaredStructs = TryFindShaderInclude(assetID, out var include) ? include.ReflectedStructs : null;
            return ToShaderFunction(reflected.Name, reflected.EnclosingNamespace, reflected.ReturnTypeName, reflected.Parameters, parameterHints, reflected.Hints, reflected.BodyText,
                assetID, includes, messages, out providerInfo, declaredStructs: declaredStructs);
        }

        internal static IShaderStruct ToShaderStruct(ReflectedStruct reflected, GUID assetID, List<Message> messages, out ProviderInfo providerInfo)
        {
            messages ??= new List<Message>();
            var declaredStructs = TryFindShaderInclude(assetID, out var include) ? include.ReflectedStructs : null;
            List<IShaderField> fields = new();
            foreach (var field in reflected.Fields)
            {
                var fieldHints = ResolveStructFieldHints(field.Hints, field.Name, ToShaderType(field.TypeName));
                var externalNamespace = StrongHintAdapter.ToExternalNamespace(fieldHints);
                var type = externalNamespace != null ? new ShaderType(field.TypeName, externalNamespace) : ToShaderType(field.TypeName, reflected.EnclosingNamespace, declaredStructs);
                fields.Add(ToStructField(field.Name, type, field.Semantic, null, fieldHints, messages));
            }

            var unresolved = new ShaderStruct(reflected.Name, reflected.EnclosingNamespace, fields);
            var hints = HintResolver.Resolve(reflected.Hints, unresolved, assetID != default ? new HintResolver.HintContext(assetID, unresolved) : null);
            StrongHintAdapter.CollectMessages(hints, null, messages);
            providerInfo = StrongHintAdapter.ToProviderInfo(hints, EvaluateProviderKey(reflected));
            if (providerInfo.Group != null)
            {
                messages.Add(new Message($"'{Func.kGroupKey}' isn't supported on structs and is ignored.", MessageSeverity.Warning));
                providerInfo = new ProviderInfo(providerInfo.ProviderKey, providerInfo.Version, null, 0);
            }

            var includes = assetID == default ? null : new IDefinition[] { new ShaderIncludeDirective(assetID) };
            return new ShaderStruct(reflected.Name, reflected.EnclosingNamespace, fields, includes != null, includes, StrongHintAdapter.ToFunctionPresentationData(hints));
        }

        // Make nodes take struct fields and Break nodes give them, so their hints resolve as they would on an inout parameter.
        internal static IReadOnlyCollection<IStrongHint> ResolveStructFieldHints(IReadOnlyDictionary<string, string> rawHints, string name, IShaderType type)
            => HintResolver.Resolve(rawHints, new ShaderField(name, true, true, type), null);

        internal static ShaderStructField ToStructField(string name, IShaderType type, string semantic, IEnumerable<IShaderPass> passes, IReadOnlyCollection<IStrongHint> hints, List<Message> messages)
        {
            List<IStrongHint> applicable = new();
            foreach (var hint in hints)
            {
                if (hint is Static or Local or Linkage or Dynamic)
                    messages.Add(new Message($"'{hint.Key}' isn't supported on struct fields and is ignored.", MessageSeverity.Warning, name));
                else
                    applicable.Add(hint);
            }
            StrongHintAdapter.CollectMessages(applicable, name, messages);
            return new ShaderStructField(name, type, semantic, passes, StrongHintAdapter.ToFieldPresentationData(applicable), StrongHintAdapter.ToFieldProductionData(applicable));
        }

        internal static ShaderFunction ToShaderFunction(string name, IEnumerable<string> enclosingNamespace, string returnTypeName,
            IReadOnlyList<ReflectedParameter> parameters, IReadOnlyList<IReadOnlyDictionary<string, string>> parameterHints, IReadOnlyDictionary<string, string> hints, string body,
            GUID assetID, IReadOnlyList<IDefinition> dependencies, List<Message> messages, out ProviderInfo providerInfo, bool ignoreInputRestriction = false,
            IReadOnlyList<ReflectedStruct> declaredStructs = null)
        {
            var returnType = ToShaderType(returnTypeName);

            // Pass 1: unresolved fields — gives cross-parameter hints (e.g. Linkage)
            // a fully populated sibling list to validate against.
            var unresolvedFunc = BuildUnresolvedFunction(name, enclosingNamespace, returnTypeName, parameters, body, ignoreInputRestriction);
            var context = new HintResolver.HintContext(assetID, unresolvedFunc);

            // Pass 2: resolve field hints with the context function available.
            List<IShaderField> resolvedFields = new();
            List<IShaderField> hintContextFields = new();
            for (int i = 0; i < parameters.Count; ++i)
            {
                var param = parameters[i];
                var type = ToShaderType(param.TypeName);
                bool isInput = IsInput(param);
                bool isOutput = IsOutput(param);
                var tempField = new ShaderField(param.Name, ignoreInputRestriction || isInput, isOutput, type);
                var fieldHints = HintResolver.Resolve(parameterHints[i], tempField, context);
                StrongHintAdapter.CollectMessages(fieldHints, param.Name, messages);
                var production = StrongHintAdapter.ToFieldProductionData(fieldHints);
                var presentation = StrongHintAdapter.ToFieldPresentationData(fieldHints);
                hintContextFields.Add(new ShaderField(param.Name, isInput, isOutput, type, production, presentation));

                var externalNamespace = StrongHintAdapter.ToExternalNamespace(fieldHints);
                type = externalNamespace != null ? new ShaderType(param.TypeName, externalNamespace) : ToShaderType(param.TypeName, enclosingNamespace, declaredStructs);
                resolvedFields.Add(new ShaderField(param.Name, isInput, isOutput, type, production, presentation));
            }

            // Function hints see unqualified types, so fallbacks built from the signature match TryFindReflectedFunction's provider key.
            var tempFunc = new ShaderFunction(name, enclosingNamespace, hintContextFields, returnType, body);
            // Without a source asset, hints that need one report what they couldn't resolve.
            var funcHints = HintResolver.Resolve(hints, tempFunc, assetID != default ? context : null);
            StrongHintAdapter.CollectMessages(funcHints, null, messages);
            providerInfo = StrongHintAdapter.ToProviderInfo(funcHints, EvaluateProviderKey(hints, unresolvedFunc));

            return new ShaderFunction(name, enclosingNamespace, resolvedFields, ToShaderType(returnTypeName, enclosingNamespace, declaredStructs), body,
                hasExternalDefinition: dependencies != null, dependencies: dependencies,
                production: StrongHintAdapter.ToFunctionProductionData(funcHints), presentation: StrongHintAdapter.ToFunctionPresentationData(funcHints));
        }
    }
}
