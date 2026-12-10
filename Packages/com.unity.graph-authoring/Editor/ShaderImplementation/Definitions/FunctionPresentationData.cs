using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // For the UX only; ignored when comparing definitions for code generation.
    internal readonly struct FunctionPresentationData : IEquatable<FunctionPresentationData>
    {
        const string kDefaultReturnDisplayName = "Out";
        const string kUncategorized = "Uncategorized";

        public string DisplayName { get; }
        public string Tooltip { get; }
        public string ReturnDisplayName { get; }
        public string ReturnTooltip { get; }
        public string SearchName { get; }
        public IReadOnlyList<string> SearchTerms { get; }
        public string SearchCategory { get; }
        public string HelpUrl { get; }
        public Deprecation Deprecation { get; }
        public string DeprecationNote { get; }
        public string GroupDisplayName { get; }
        public string GroupLabel { get; }
        public string Context { get; }
        public int? ContextOrder { get; }
        public int? OrderInContext { get; }

        internal FunctionPresentationData(string displayName = null, string tooltip = null, string returnDisplayName = null, string returnTooltip = null,
            string searchName = null, IEnumerable<string> searchTerms = null, string searchCategory = null, string helpUrl = null,
            Deprecation deprecation = Deprecation.None, string deprecationNote = null, string groupDisplayName = null, string groupLabel = null,
            string context = null, int? contextOrder = null, int? orderInContext = null)
        {
            DisplayName = displayName;
            Tooltip = tooltip;
            ReturnDisplayName = returnDisplayName;
            ReturnTooltip = returnTooltip;
            SearchName = searchName;
            SearchTerms = searchTerms?.ToImmutableArray();
            SearchCategory = searchCategory;
            HelpUrl = helpUrl;
            Deprecation = deprecation;
            DeprecationNote = deprecationNote;
            GroupDisplayName = groupDisplayName;
            GroupLabel = groupLabel;
            Context = context;
            ContextOrder = contextOrder;
            OrderInContext = orderInContext;
        }

        // Fills in what wasn't authored, so every function and struct is presentable.
        internal static FunctionPresentationData Resolve(FunctionPresentationData authored, IFieldCollection definition)
        {
            var function = definition as IShaderFunction;
            return new FunctionPresentationData(
                authored.DisplayName ?? definition.Name,
                authored.Tooltip,
                authored.ReturnDisplayName ?? (function != null ? kDefaultReturnDisplayName : null),
                authored.ReturnTooltip,
                authored.SearchName ?? (function != null ? ShaderObjectUtils.QualifySignature(function, false) : definition.Name),
                authored.SearchTerms ?? new[] { definition.Name },
                authored.SearchCategory ?? DefaultCategory(definition),
                authored.HelpUrl,
                authored.Deprecation,
                authored.DeprecationNote,
                authored.GroupDisplayName,
                authored.GroupLabel,
                authored.Context,
                authored.ContextOrder,
                authored.OrderInContext);
        }

        static string DefaultCategory(IDefinition definition)
        {
            StringBuilder category = new();
            foreach (var name in definition.Namespace ?? Array.Empty<string>())
                category.Append('/').Append(name);
            return category.Length > 0 ? "Reflected by Namespace" + category : kUncategorized;
        }

        public bool Equals(FunctionPresentationData other)
        {
            return DisplayName == other.DisplayName && Tooltip == other.Tooltip
                && ReturnDisplayName == other.ReturnDisplayName && ReturnTooltip == other.ReturnTooltip
                && SearchName == other.SearchName && ShaderObjectUtils.SameSequence(SearchTerms, other.SearchTerms)
                && SearchCategory == other.SearchCategory && HelpUrl == other.HelpUrl
                && Deprecation == other.Deprecation && DeprecationNote == other.DeprecationNote
                && GroupDisplayName == other.GroupDisplayName && GroupLabel == other.GroupLabel
                && Context == other.Context && ContextOrder == other.ContextOrder && OrderInContext == other.OrderInContext;
        }

        public override bool Equals(object obj) => obj is FunctionPresentationData other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(DisplayName, SearchName, SearchCategory, HelpUrl, Deprecation);
    }

    internal enum Deprecation
    {
        None,
        Deprecated,
        Obsolete,
    }
}
