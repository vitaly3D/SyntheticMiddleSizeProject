using System.Collections.Generic;
using UnityEditor;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints
{
    // Keeps strong hints inside reflection: converts them into what definitions and providers carry.
    // TODO: Remove once reflected hints are parsed directly into that data.
    internal static class StrongHintAdapter
    {
        internal static FieldProductionData ToFieldProductionData(IReadOnlyCollection<IStrongHint> hints)
        {
            var access = FieldAccess.Default;
            string linkTarget = null;
            if (IsResolved<Static>(hints))
                access = FieldAccess.Static;
            else if (IsResolved<Local>(hints))
                access = FieldAccess.Local;
            else if (hints.GetHint<Linkage>() is { IsResolved: true } linkage)
            {
                access = FieldAccess.Linkage;
                linkTarget = linkage.Value as string;
            }

            var defaultText = hints.GetHint<Default>() is { IsResolved: true } defaultHint ? defaultHint.Value as string : null;
            IFieldDefault fieldDefault = hints.GetHint<Referable>() is { IsResolved: true } referable ? new ReferableDefault(referable.Value as string, defaultText)
                : defaultText != null ? new LiteralDefault(defaultText)
                : null;

            return new FieldProductionData(fieldDefault, access, linkTarget, IsResolved<Dynamic>(hints));
        }

        // The namespace an external type is declared in, or null when the type isn't external.
        internal static string[] ToExternalNamespace(IReadOnlyCollection<IStrongHint> hints)
            => hints.GetHint<External>()?.Value is string name && !string.IsNullOrWhiteSpace(name)
                ? name.Split(new[] { "::" }, System.StringSplitOptions.RemoveEmptyEntries)
                : null;

        internal static FieldPresentationData ToFieldPresentationData(IReadOnlyCollection<IStrongHint> hints)
        {
            IFieldEditorData editor = null;
            if (hints.GetHint<Range>() is { IsResolved: true } range && range.Value is float[] bounds)
                editor = new RangeEditorData(bounds[0], bounds[1]);
            else if (hints.GetHint<Dropdown>() is { IsResolved: true } dropdown)
                editor = new DropdownEditorData(dropdown.Value as string[]);
            else if (IsResolved<Color>(hints))
                editor = new ColorEditorData();
            else if (hints.GetHint<CustomBinding>() is { IsResolved: true } binding)
                editor = new CustomBindingEditorData(binding.Value as string);
            else if (IsResolved<Referable>(hints))
                editor = new ReferableEditorData();

            return new FieldPresentationData(hints.GetHint<DisplayName>()?.Value as string, hints.GetHint<Tooltip>()?.Value as string, editor);
        }

        internal static FunctionProductionData ToFunctionProductionData(IReadOnlyCollection<IStrongHint> hints)
            => new(IsResolved<Precision>(hints));

        internal static FunctionPresentationData ToFunctionPresentationData(IReadOnlyCollection<IStrongHint> hints)
        {
            var deprecation = Deprecation.None;
            string deprecationNote = null;
            if (hints.GetHint<Obsolete>() is { IsResolved: true } obsolete)
            {
                deprecation = Deprecation.Obsolete;
                deprecationNote = obsolete.Value as string;
            }
            else if (hints.GetHint<Deprecated>() is { IsResolved: true } deprecated)
            {
                deprecation = Deprecation.Deprecated;
                deprecationNote = deprecated.Value as string;
            }
            var group = hints.GetHint<GroupKey>();
            var context = hints.GetHint<Context>();

            return new FunctionPresentationData(
                hints.GetHint<DisplayName>()?.Value as string,
                hints.GetHint<Tooltip>()?.Value as string,
                hints.GetHint<ReturnDisplayName>()?.Value as string,
                hints.GetHint<ReturnTooltip>()?.Value as string,
                hints.GetHint<SearchName>()?.Value as string,
                hints.GetHint<SearchTerms>()?.Value as string[],
                hints.GetHint<SearchCategory>()?.Value as string,
                hints.GetHint<HelpURL>()?.Value as string,
                deprecation,
                deprecationNote,
                group?.DisplayName,
                group?.Label,
                context?.Value as string,
                context?.ContextOrder,
                context?.OrderInContext);
        }

        internal static ProviderInfo ToProviderInfo(IReadOnlyCollection<IStrongHint> hints, string providerKey)
        {
            var group = hints.GetHint<GroupKey>();
            return new ProviderInfo(
                providerKey,
                hints.GetHint<Version>()?.Value as string,
                group?.Value as string,
                group?.Priority ?? 0);
        }

        // 'subject' is the parameter the hints describe, or null for the function.
        internal static void CollectMessages(IReadOnlyCollection<IStrongHint> hints, string subject, List<Message> messages)
        {
            foreach (var hint in hints)
                if (!string.IsNullOrWhiteSpace(hint.Message))
                    messages.Add(new Message($"{hint.Key}: {hint.Message}", hint.MessageSeverity == MessageType.Error ? MessageSeverity.Error : MessageSeverity.Warning, subject));
        }

        static bool IsResolved<T>(IReadOnlyCollection<IStrongHint> hints) where T : class, IStrongHint
            => hints.GetHint<T>()?.IsResolved ?? false;
    }
}
