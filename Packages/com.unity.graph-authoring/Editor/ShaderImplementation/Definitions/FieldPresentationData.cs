using System;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // For the UX only; ignored when comparing definitions for code generation.
    internal readonly struct FieldPresentationData : IEquatable<FieldPresentationData>
    {
        public string DisplayName { get; }
        public string Tooltip { get; }
        // Custom editor data, such as a slider or color.
        public IFieldEditorData Editor { get; }

        internal FieldPresentationData(string displayName = null, string tooltip = null, IFieldEditorData editor = null)
        {
            DisplayName = displayName;
            Tooltip = tooltip;
            Editor = editor;
        }

        // Fills in what wasn't authored, so every field has a display name.
        internal static FieldPresentationData Resolve(FieldPresentationData authored, string fieldName)
            => new(authored.DisplayName ?? fieldName, authored.Tooltip, authored.Editor);

        public bool Equals(FieldPresentationData other)
            => DisplayName == other.DisplayName && Tooltip == other.Tooltip && Equals(Editor, other.Editor);

        public override bool Equals(object obj) => obj is FieldPresentationData other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(DisplayName, Tooltip, Editor);
    }
}
