using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.ShaderApiReflection;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints;
using GUID = UnityEngine.GUID;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection
{
    internal static partial class ShaderInterfaceReflectionUtils
    {
        internal static List<string> GetVirtualFunctionKeys(ShaderInterfaceReflection reflection)
        {
            List<string> keys = new();
            foreach (var reflected in GroupVirtualFunctions(reflection))
                keys.Add(EvaluateProviderKey(reflected));
            return keys;
        }

        internal static bool TryFindVirtualFunction(GUID assetID, string providerKey, out List<VirtualFunction> reflected, out ShaderInterfaceReflection reflection)
        {
            if (TryFindShaderInterface(assetID, out reflection, out _))
            {
                foreach (var group in GroupVirtualFunctions(reflection))
                {
                    if (EvaluateProviderKey(group) == providerKey)
                    {
                        reflected = group;
                        return true;
                    }
                }
            }
            reflected = null;
            reflection = null;
            return false;
        }

        internal static IVirtualFunction ToVirtualFunction(List<VirtualFunction> reflected, ShaderInterfaceReflection reflection, GUID assetID, List<Message> messages)
        {
            var first = reflected[0].Declaration;
            var key = HintResolver.ReadProviderKey(first.Hints);
            var subject = key ?? first.Name;
            var signature = SignatureOf(first);
            if (key == null)
                messages.Add(new Message($"'{Func.kProviderKey}' is missing, so the virtual function is matched by its signature and passes instead.", MessageSeverity.Warning, subject));

            List<VirtualFunction> merged = new();
            foreach (var entry in reflected)
            {
                var other = SignatureOf(entry.Declaration);
                if (other == signature)
                    merged.Add(entry);
                else
                    messages.Add(new Message($"'{subject}' is declared as both '{signature}' and '{other}'; '{other}' is left out.", MessageSeverity.Error, subject));
            }

            Dictionary<string, string> hints = new();
            List<Dictionary<string, string>> parameterHints = new();
            for (int i = 0; i < first.Parameters.Count; ++i)
                parameterHints.Add(new Dictionary<string, string>());
            List<IShaderPass> passes = new();
            int pureCount = 0;
            var chain = InterfaceChain(reflection);
            foreach (var entry in merged)
            {
                // The declaration stays pure virtual in derived interfaces; an override anywhere in the chain implements it.
                var declaration = entry.Declaration;
                if (declaration.VirtualAttribute == VirtualFunctionDeclaration.Attribute.PureVirtual && !entry.HasDefinition)
                    ++pureCount;
                HintResolver.Merge(hints, InheritedHints(declaration, chain, subject, messages), null, subject, messages);
                for (int i = 0; i < declaration.Parameters.Count; ++i)
                    HintResolver.Merge(parameterHints[i], declaration.Parameters[i].Hints, declaration.Parameters[i].Name, subject, messages);
                AddPass(passes, declaration.Scope);
            }

            List<Message> functionMessages = new();
            // The declaration comes with the interface, so it has no dependencies of its own.
            var function = ShaderReflectionUtils.ToShaderFunction(first.Name, first.EnclosingNamespace, first.ReturnTypeName, first.Parameters, parameterHints, hints, string.Empty,
                assetID, null, functionMessages, out var providerInfo, ignoreInputRestriction: true);
            foreach (var message in functionMessages)
                messages.Add(new Message(message.Subject != null ? $"'{message.Subject}': {message.Text}" : message.Text, message.Severity, subject));

            if (providerInfo.Group != null)
                messages.Add(new Message($"'{Func.kGroupKey}' isn't supported on virtual functions and is ignored.", MessageSeverity.Warning, subject));
            if (providerInfo.HasVersion)
                messages.Add(new Message($"'{Func.kVersion}' isn't supported on virtual functions and is ignored.", MessageSeverity.Warning, subject));
            function = WithoutUnsupportedHints(function, subject, messages);
            bool isPureVirtual = pureCount > 0;
            if (isPureVirtual && pureCount < merged.Count)
                messages.Add(new Message($"'{subject}' has no implementation in some of its passes, so it's treated as pure virtual.", MessageSeverity.Warning, subject));
            return new ShaderVirtualFunction(function, isPureVirtual, passes);
        }

        static List<ShaderInterfaceReflection> InterfaceChain(ShaderInterfaceReflection reflection)
        {
            List<ShaderInterfaceReflection> chain = new();
            for (var current = reflection; current != null && !chain.Contains(current);
                current = current.BaseShader != null ? ShaderUtil.GetShaderInterfaceReflection(current.BaseShader) : null)
                chain.Add(current);
            chain.Reverse();
            return chain;
        }

        // Override hints apply from the farthest base to the nearest, so the nearest override wins.
        static Dictionary<string, string> InheritedHints(VirtualFunctionDeclaration declaration, List<ShaderInterfaceReflection> chain, string subject, List<Message> messages)
        {
            Dictionary<string, string> hints = declaration.Hints != null ? new(declaration.Hints) : new();
            foreach (var reflection in chain)
            {
                foreach (var function in reflection.VirtualFunctions)
                {
                    if (!IsSameDeclaration(function.Declaration, declaration))
                        continue;
                    foreach (var functionOverride in function.LocalOverrides)
                    {
                        Dictionary<string, string> overrideHints = new(functionOverride.Hints);
                        if (overrideHints.Remove(Func.kProviderKey))
                            messages.Add(new Message($"'{Func.kProviderKey}' on an override is ignored; a virtual function's key comes from its declaration.", MessageSeverity.Warning, subject));
                        HintResolver.Override(hints, overrideHints);
                    }
                }
            }
            return hints;
        }

        static bool IsSameDeclaration(VirtualFunctionDeclaration a, VirtualFunctionDeclaration b)
            => a.Owner == b.Owner && a.Scope.SubShaderIndex == b.Scope.SubShaderIndex && a.Scope.PassName == b.Scope.PassName && SignatureOf(a) == SignatureOf(b);

        static List<List<VirtualFunction>> GroupVirtualFunctions(ShaderInterfaceReflection reflection)
        {
            Dictionary<string, List<VirtualFunction>> groups = new();
            List<List<VirtualFunction>> ordered = new();
            foreach (var function in reflection.VirtualFunctions)
            {
                var declaration = function.Declaration;
                var groupKey = HintResolver.ReadProviderKey(declaration.Hints) ?? SignatureOf(declaration);
                if (!groups.TryGetValue(groupKey, out var reflected))
                {
                    reflected = new List<VirtualFunction>();
                    groups.Add(groupKey, reflected);
                    ordered.Add(reflected);
                }
                reflected.Add(function);
            }
            return ordered;
        }

        static string EvaluateProviderKey(List<VirtualFunction> reflected)
        {
            var first = reflected[0].Declaration;
            var key = HintResolver.ReadProviderKey(first.Hints);
            if (key != null)
                return key;

            List<IShaderPass> passes = new();
            foreach (var function in reflected)
                AddPass(passes, function.Declaration.Scope);
            return FallbackProviderKey(SignatureOf(first), passes);
        }

        internal static string FallbackProviderKey(string signature, IEnumerable<IShaderPass> passes)
        {
            List<IShaderPass> sorted = new(passes);
            sorted.Sort((a, b) => a.SubShaderIndex != b.SubShaderIndex ? a.SubShaderIndex.CompareTo(b.SubShaderIndex) : string.CompareOrdinal(a.Name, b.Name));
            var builder = new StringBuilder(signature);
            builder.Append('@');
            for (int i = 0; i < sorted.Count; ++i)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(sorted[i].SubShaderIndex).Append(':').Append(sorted[i].Name);
            }
            return builder.ToString();
        }

        static string SignatureOf(VirtualFunctionDeclaration declaration)
            => ShaderObjectUtils.QualifySignature(ShaderReflectionUtils.BuildUnresolvedFunction(declaration.Name, declaration.EnclosingNamespace, declaration.ReturnTypeName, declaration.Parameters, string.Empty));

        static ShaderFunction WithoutUnsupportedHints(ShaderFunction function, string subject, List<Message> messages)
        {
            bool changed = function.Production.SupportsPrecision;
            if (changed)
                messages.Add(new Message($"'{Func.kPrecision}' isn't supported on virtual functions and is ignored.", MessageSeverity.Warning, subject));

            var presentation = function.Presentation;
            if (presentation.GroupDisplayName != null || presentation.GroupLabel != null)
            {
                changed = true;
                presentation = new FunctionPresentationData(presentation.DisplayName, presentation.Tooltip, presentation.ReturnDisplayName, presentation.ReturnTooltip,
                    presentation.SearchName, presentation.SearchTerms, presentation.SearchCategory, presentation.HelpUrl, presentation.Deprecation, presentation.DeprecationNote,
                    context: presentation.Context, contextOrder: presentation.ContextOrder, orderInContext: presentation.OrderInContext);
            }

            List<IShaderField> parameters = new();
            foreach (var parameter in function.Parameters)
            {
                var production = parameter.Production;
                var accessHint = AccessHintKey(production.Access);
                if (!production.IsDynamicVector && accessHint == null)
                {
                    parameters.Add(parameter);
                    continue;
                }
                changed = true;
                if (production.IsDynamicVector)
                    messages.Add(new Message($"'{parameter.Name}': dynamic vectors aren't supported on virtual functions and are ignored.", MessageSeverity.Warning, subject));
                if (accessHint != null)
                    messages.Add(new Message($"'{parameter.Name}': '{accessHint}' isn't supported on virtual functions and is ignored.", MessageSeverity.Warning, subject));
                parameters.Add(new ShaderField(parameter.Name, parameter.IsInput, parameter.IsOutput, parameter.ShaderType,
                    new FieldProductionData(production.Default, FieldAccess.Default, null), parameter.Presentation));
            }
            if (!changed)
                return function;
            return new ShaderFunction(function.Name, function.Namespace, parameters, function.ReturnType, function.FunctionBody, presentation: presentation);
        }

        // The hint behind a parameter's access, which virtual functions don't support.
        static string AccessHintKey(FieldAccess access) => access switch
        {
            FieldAccess.Static => Param.kStatic,
            FieldAccess.Local => Param.kLocal,
            FieldAccess.Linkage => Param.kLinkage,
            _ => null,
        };
    }
}
