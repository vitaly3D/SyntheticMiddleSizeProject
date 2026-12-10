using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.ShaderApiReflection;
using UnityEngine;
using Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints;
using GUID = UnityEngine.GUID;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection
{
    internal static partial class ShaderInterfaceReflectionUtils
    {
        internal static bool TryFindShaderInterface(GUID assetID, out ShaderInterfaceReflection reflection, out Shader shader)
        {
            shader = AssetDatabase.LoadAssetByGUID<Shader>(assetID);
            reflection = shader != null ? ShaderUtil.GetShaderInterfaceReflection(shader) : null;
            return reflection != null && (reflection.VirtualFunctions.Count > 0 || reflection.PartialStructs.Count > 0);
        }

        // Local providers report the problems in what the interface declares; 'messages' gets only the interface's own.
        internal static IShaderInterface ToShaderInterface(ShaderInterfaceReflection reflection, Shader shader, GUID assetID, List<Message> messages, out ProviderInfo providerInfo)
        {
            List<Message> localMessages = new();
            List<IVirtualFunction> functions = new();
            foreach (var reflected in GroupVirtualFunctions(reflection))
                functions.Add(ToVirtualFunction(reflected, reflection, assetID, localMessages));

            List<IPartialStruct> partialStructs = new();
            foreach (var reflected in GroupPartialStructs(reflection))
                partialStructs.Add(ToPartialStruct(reflected, reflection, assetID, localMessages));

            List<IShaderField> properties = new();
            for (int i = 0; i < shader.GetPropertyCount(); ++i)
                if (ToShaderProperty(i, shader, localMessages) is IShaderProperty property)
                    properties.Add(property);

            var baseShaderPath = AssetDatabase.GetAssetPath(reflection.BaseShader);
            var baseShaderAssetID = string.IsNullOrEmpty(baseShaderPath) ? default : AssetDatabase.GUIDFromAssetPath(baseShaderPath);

            // The shader name is the key: shader interfaces are expected to have unique names.
            var name = shader.name;
            providerInfo = new ProviderInfo(name);

            return new ShaderInterface(
                name,
                baseShaderAssetID,
                GetPasses(reflection),
                functions,
                partialStructs,
                properties);
        }

        static IShaderPass ToShaderPass(ShaderScope scope)
            => new ShaderPass(scope.PassName, (int)scope.SubShaderIndex);

        static void AddPass(List<IShaderPass> passes, ShaderScope scope)
        {
            var pass = ToShaderPass(scope);
            if (!passes.Exists(s => s.Name == pass.Name && s.SubShaderIndex == pass.SubShaderIndex))
                passes.Add(pass);
        }

        static List<IShaderPass> GetPasses(ShaderInterfaceReflection reflection)
        {
            List<IShaderPass> passes = new();
            void Add(ShaderScope scope)
            {
                if (!string.IsNullOrEmpty(scope.PassName))
                    AddPass(passes, scope);
            }

            foreach (var function in reflection.VirtualFunctions)
                Add(function.Declaration.Scope);
            foreach (var partialStruct in reflection.PartialStructs)
            {
                foreach (var structPart in partialStruct.Parts)
                    Add(structPart.Scope);
            }

            List<(IShaderPass pass, int order)> ordered = new(passes.Count);
            for (int i = 0; i < passes.Count; ++i)
                ordered.Add((passes[i], i));
            ordered.Sort((a, b) => a.pass.SubShaderIndex != b.pass.SubShaderIndex
                ? a.pass.SubShaderIndex.CompareTo(b.pass.SubShaderIndex)
                : a.order.CompareTo(b.order));

            passes.Clear();
            foreach (var entry in ordered)
                passes.Add(entry.pass);
            return passes;
        }

        internal static List<string> GetPartialStructKeys(ShaderInterfaceReflection reflection)
        {
            List<string> keys = new();
            foreach (var reflected in GroupPartialStructs(reflection))
                keys.Add(QualifiedNameOf(reflected[0]));
            return keys;
        }

        internal static bool TryFindPartialStruct(GUID assetID, string qualifiedName, out List<PartialStruct> reflected, out ShaderInterfaceReflection reflection)
        {
            if (TryFindShaderInterface(assetID, out reflection, out _))
            {
                foreach (var group in GroupPartialStructs(reflection))
                {
                    if (QualifiedNameOf(group[0]) == qualifiedName)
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

        internal static IPartialStruct ToPartialStruct(List<PartialStruct> reflected, ShaderInterfaceReflection reflection, GUID assetID, List<Message> messages)
        {
            var subject = QualifiedNameOf(reflected[0]);
            List<IShaderPass> passes = new();
            List<(ReflectedField field, List<IShaderPass> passes)> merged = new();
            foreach (var partial in reflected)
            {
                foreach (var structPart in partial.Parts)
                {
                    AddPass(passes, structPart.Scope);

                    foreach (var field in structPart.Fields)
                    {
                        var index = merged.FindIndex(f => f.field.Name == field.Name);
                        if (index < 0)
                        {
                            merged.Add((field, new List<IShaderPass>()));
                            index = merged.Count - 1;
                        }
                        else if (merged[index].field.TypeName != field.TypeName || merged[index].field.Semantic != field.Semantic)
                        {
                            var kept = merged[index].field;
                            messages.Add(new Message($"'{field.Name}' is '{kept.TypeName} : {kept.Semantic}' in one declaration and '{field.TypeName} : {field.Semantic}' in another; the first is used.",
                                MessageSeverity.Warning, QualifiedNameOf(partial)));
                        }
                        AddPass(merged[index].passes, structPart.Scope);
                    }
                }
            }

            var hints = InheritedHints(reflected, reflection, subject, messages, out var fieldHints);
            List<IShaderField> fields = new();
            foreach (var (field, fieldPasses) in merged)
            {
                fieldHints.TryGetValue(field.Name, out var rawHints);
                var resolved = ShaderReflectionUtils.ResolveStructFieldHints(rawHints ?? new Dictionary<string, string>(), field.Name, new ShaderType(field.TypeName));
                var type = new ShaderType(field.TypeName, StrongHintAdapter.ToExternalNamespace(resolved));
                List<Message> fieldMessages = new();
                fields.Add(ShaderReflectionUtils.ToStructField(field.Name, type, field.Semantic, fieldPasses, resolved, fieldMessages));
                AddMessages(fieldMessages, subject, messages);
            }

            var unresolved = new ShaderPartialStruct(reflected[0].Name, reflected[0].EnclosingNamespace, fields, passes);
            var structHints = HintResolver.Resolve(hints, unresolved, assetID != default ? new HintResolver.HintContext(assetID, unresolved) : null);
            List<Message> structMessages = new();
            StrongHintAdapter.CollectMessages(structHints, null, structMessages);
            AddMessages(structMessages, subject, messages);
            var info = StrongHintAdapter.ToProviderInfo(structHints, subject);
            if (HintResolver.ReadProviderKey(hints) != null)
                messages.Add(new Message($"'{Func.kProviderKey}' isn't supported on partial structs and is ignored; they're found by their qualified name.", MessageSeverity.Warning, subject));
            if (info.Group != null)
                messages.Add(new Message($"'{Func.kGroupKey}' isn't supported on partial structs and is ignored.", MessageSeverity.Warning, subject));
            if (info.HasVersion)
                messages.Add(new Message($"'{Func.kVersion}' isn't supported on partial structs and is ignored.", MessageSeverity.Warning, subject));
            return new ShaderPartialStruct(reflected[0].Name, reflected[0].EnclosingNamespace, fields, passes, StrongHintAdapter.ToFunctionPresentationData(structHints));
        }

        // Parts in one interface merge, keeping the first; then each interface's parts override its bases', so the nearest wins.
        static Dictionary<string, string> InheritedHints(List<PartialStruct> reflected, ShaderInterfaceReflection reflection, string subject, List<Message> messages,
            out Dictionary<string, Dictionary<string, string>> fieldHints)
        {
            List<Shader> bases = new();
            for (var shader = reflection?.BaseShader; shader != null && !bases.Contains(shader); shader = ShaderUtil.GetShaderInterfaceReflection(shader)?.BaseShader)
                bases.Add(shader);

            List<Shader> owners = new();
            foreach (var partial in reflected)
                foreach (var structPart in partial.Parts)
                    if (!owners.Contains(structPart.Owner))
                        owners.Add(structPart.Owner);
            owners.Sort((a, b) => bases.IndexOf(b).CompareTo(bases.IndexOf(a)));

            Dictionary<string, string> hints = new();
            fieldHints = new();
            foreach (var owner in owners)
            {
                Dictionary<string, string> ownerHints = new();
                Dictionary<string, Dictionary<string, string>> ownerFieldHints = new();
                foreach (var partial in reflected)
                {
                    foreach (var structPart in partial.Parts)
                    {
                        if (structPart.Owner != owner)
                            continue;
                        HintResolver.Merge(ownerHints, structPart.Hints, null, subject, messages);
                        foreach (var field in structPart.Fields)
                        {
                            if (!ownerFieldHints.TryGetValue(field.Name, out var merged))
                                ownerFieldHints.Add(field.Name, merged = new Dictionary<string, string>());
                            HintResolver.Merge(merged, field.Hints, field.Name, subject, messages);
                        }
                    }
                }
                HintResolver.Override(hints, ownerHints);
                foreach (var (name, merged) in ownerFieldHints)
                {
                    if (!fieldHints.TryGetValue(name, out var inherited))
                        fieldHints.Add(name, inherited = new Dictionary<string, string>());
                    HintResolver.Override(inherited, merged);
                }
            }
            return hints;
        }

        static void AddMessages(List<Message> collected, string subject, List<Message> messages)
        {
            foreach (var message in collected)
                messages.Add(new Message(message.Subject != null ? $"'{message.Subject}': {message.Text}" : message.Text, message.Severity, subject));
        }

        static List<List<PartialStruct>> GroupPartialStructs(ShaderInterfaceReflection reflection)
        {
            Dictionary<string, List<PartialStruct>> groups = new();
            List<List<PartialStruct>> ordered = new();
            foreach (var partial in reflection.PartialStructs)
            {
                var groupKey = QualifiedNameOf(partial);
                if (!groups.TryGetValue(groupKey, out var reflected))
                {
                    reflected = new List<PartialStruct>();
                    groups.Add(groupKey, reflected);
                    ordered.Add(reflected);
                }
                reflected.Add(partial);
            }
            return ordered;
        }

        static string QualifiedNameOf(PartialStruct partial)
            => ShaderObjectUtils.QualifyName(partial.EnclosingNamespace, partial.Name);
    }
}
