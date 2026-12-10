using System;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal readonly struct FieldProductionData : IEquatable<FieldProductionData>
    {
        public IFieldDefault Default { get; }
        public FieldAccess Access { get; }

        // The parameter whose connection state becomes this field's value, for a linkage.
        public string LinkTarget { get; }

        public bool IsDynamicVector { get; }

        internal FieldProductionData(IFieldDefault defaultValue = null, FieldAccess access = FieldAccess.Default, string linkTarget = null, bool isDynamicVector = false)
        {
            Default = defaultValue;
            Access = access;
            LinkTarget = linkTarget;
            IsDynamicVector = isDynamicVector;
        }

        public bool Equals(FieldProductionData other)
            => Equals(Default, other.Default) && Access == other.Access && LinkTarget == other.LinkTarget && IsDynamicVector == other.IsDynamicVector;

        public override bool Equals(object obj) => obj is FieldProductionData other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Default, Access, LinkTarget, IsDynamicVector);
    }

    // Mutually exclusive.
    internal enum FieldAccess
    {
        Default,
        Local,
        Static,
        Linkage,
    }

    // The kinds of default value a field can carry: a literal or a referable.
    internal interface IFieldDefault
    {
    }

    // Comma-separated values.
    // TODO: Parse into the numeric type; decide whether that's the authoring type or a baked literal definition.
    internal readonly struct LiteralDefault : IFieldDefault, IEquatable<LiteralDefault>
    {
        public string Text { get; }

        internal LiteralDefault(string text)
        {
            Text = text;
        }

        public bool Equals(LiteralDefault other) => Text == other.Text;
        public override bool Equals(object obj) => obj is LiteralDefault other && Equals(other);
        public override int GetHashCode() => Text?.GetHashCode() ?? 0;
    }

    internal static class StandardReferables
    {
        internal const string kUV = "UV";
        internal const string kPosition = "Position";
        internal const string kNormal = "Normal";
        internal const string kBitangent = "Bitangent";
        internal const string kTangent = "Tangent";
        internal const string kViewDirection = "ViewDirection";
        internal const string kScreenPosition = "ScreenPosition";
        internal const string kVertexColor = "VertexColor";
    }

    // Something registered with the host as referable, such as "UV, 0" or "Position, World".
    internal readonly struct ReferableDefault : IFieldDefault, IEquatable<ReferableDefault>
    {
        public string Referable { get; }
        public string Option { get; }

        internal ReferableDefault(string referable, string option = null)
        {
            Referable = referable;
            Option = option;
        }

        public bool Equals(ReferableDefault other) => Referable == other.Referable && Option == other.Option;
        public override bool Equals(object obj) => obj is ReferableDefault other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Referable, Option);
    }
}
