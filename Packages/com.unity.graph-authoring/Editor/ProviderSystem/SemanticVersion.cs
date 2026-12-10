using System;
using System.Collections.Generic;
using System.Globalization;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal readonly struct SemanticVersion : IComparable<SemanticVersion>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }
        public IReadOnlyList<string> PreRelease { get; }

        SemanticVersion(int major, int minor, int patch, IReadOnlyList<string> preRelease)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            PreRelease = preRelease;
        }

        internal static bool TryParse(string text, out SemanticVersion version)
        {
            version = default;
            if (string.IsNullOrEmpty(text))
                return false;

            int plus = text.IndexOf('+');
            if (plus >= 0)
            {
                foreach (var identifier in text.Substring(plus + 1).Split('.'))
                {
                    if (!IsIdentifier(identifier))
                        return false;
                }
                text = text.Substring(0, plus);
            }

            string[] preRelease = Array.Empty<string>();
            int dash = text.IndexOf('-');
            if (dash >= 0)
            {
                preRelease = text.Substring(dash + 1).Split('.');
                foreach (var identifier in preRelease)
                {
                    if (!IsIdentifier(identifier) || (IsDigits(identifier) && !IsNumber(identifier)))
                        return false;
                }
                text = text.Substring(0, dash);
            }

            var parts = text.Split('.');
            if (parts.Length > 3)
                return false;
            var numbers = new int[3];
            for (int i = 0; i < parts.Length; ++i)
            {
                if (!IsNumber(parts[i]) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                    return false;
            }

            version = new SemanticVersion(numbers[0], numbers[1], numbers[2], preRelease);
            return true;
        }

        public int CompareTo(SemanticVersion other)
        {
            int order = Major.CompareTo(other.Major);
            if (order == 0)
                order = Minor.CompareTo(other.Minor);
            if (order == 0)
                order = Patch.CompareTo(other.Patch);
            return order != 0 ? order : ComparePreRelease(PreRelease ?? Array.Empty<string>(), other.PreRelease ?? Array.Empty<string>());
        }

        static int ComparePreRelease(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a.Count == 0 || b.Count == 0)
                return b.Count.CompareTo(a.Count);

            for (int i = 0; i < a.Count && i < b.Count; ++i)
            {
                bool aIsNumber = IsDigits(a[i]);
                bool bIsNumber = IsDigits(b[i]);
                int order;
                if (aIsNumber && bIsNumber)
                    order = a[i].Length != b[i].Length ? a[i].Length.CompareTo(b[i].Length) : string.CompareOrdinal(a[i], b[i]);
                else if (aIsNumber != bIsNumber)
                    order = aIsNumber ? -1 : 1;
                else
                    order = string.CompareOrdinal(a[i], b[i]);
                if (order != 0)
                    return order;
            }
            return a.Count.CompareTo(b.Count);
        }

        static bool IsNumber(string text) => IsDigits(text) && (text.Length == 1 || text[0] != '0');

        static bool IsDigits(string text)
        {
            if (text.Length == 0)
                return false;
            foreach (var c in text)
            {
                if (c < '0' || c > '9')
                    return false;
            }
            return true;
        }

        static bool IsIdentifier(string text)
        {
            if (text.Length == 0)
                return false;
            foreach (var c in text)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-'))
                    return false;
            }
            return true;
        }
    }
}
