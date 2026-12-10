using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // A suggestion for how an unconnected input could be edited.
    internal interface IFieldEditorData
    {
    }

    // A slider; the range isn't enforced.
    internal readonly struct RangeEditorData : IFieldEditorData, IEquatable<RangeEditorData>
    {
        public float Min { get; }
        public float Max { get; }

        internal RangeEditorData(float min, float max)
        {
            Min = min;
            Max = max;
        }

        public bool Equals(RangeEditorData other) => Min == other.Min && Max == other.Max;
        public override bool Equals(object obj) => obj is RangeEditorData other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Min, Max);
    }

    internal readonly struct DropdownEditorData : IFieldEditorData, IEquatable<DropdownEditorData>
    {
        readonly ImmutableArray<string> m_options;

        public IReadOnlyList<string> Options => m_options.IsDefault ? ImmutableArray<string>.Empty : m_options;

        internal DropdownEditorData(IEnumerable<string> options)
        {
            m_options = options?.ToImmutableArray() ?? ImmutableArray<string>.Empty;
        }

        public bool Equals(DropdownEditorData other) => ShaderObjectUtils.SameSequence(Options, other.Options);
        public override bool Equals(object obj) => obj is DropdownEditorData other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var option in Options)
                hash.Add(option);
            return hash.ToHashCode();
        }
    }

    internal readonly struct ColorEditorData : IFieldEditorData, IEquatable<ColorEditorData>
    {
        public bool Equals(ColorEditorData other) => true;
        public override bool Equals(object obj) => obj is ColorEditorData;
        public override int GetHashCode() => 0;
    }

    // Shows a label instead of an editor.
    internal readonly struct CustomBindingEditorData : IFieldEditorData, IEquatable<CustomBindingEditorData>
    {
        public string Label { get; }

        internal CustomBindingEditorData(string label)
        {
            Label = label;
        }

        public bool Equals(CustomBindingEditorData other) => Label == other.Label;
        public override bool Equals(object obj) => obj is CustomBindingEditorData other && Equals(other);
        public override int GetHashCode() => Label?.GetHashCode() ?? 0;
    }

    // A dropdown of what can be referred to; the host knows the options.
    internal readonly struct ReferableEditorData : IFieldEditorData, IEquatable<ReferableEditorData>
    {
        public bool Equals(ReferableEditorData other) => true;
        public override bool Equals(object obj) => obj is ReferableEditorData;
        public override int GetHashCode() => 0;
    }
}
