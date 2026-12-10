namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // How a provider is found in the provider library.
    internal readonly struct ProviderInfo
    {
        internal const string kUnversioned = "<unversioned>";

        public string ProviderKey { get; }
        public string Version { get; }
        public string Group { get; }
        public int GroupPriority { get; }

        internal bool HasVersion => Version != kUnversioned;

        // Newest first.
        internal static int CompareVersion(string a, string b)
        {
            if (a == b) return 0;
            if (a == kUnversioned) return 1;
            if (b == kUnversioned) return -1;

            bool aIsSemantic = SemanticVersion.TryParse(a, out var aVersion);
            bool bIsSemantic = SemanticVersion.TryParse(b, out var bVersion);
            if (aIsSemantic != bIsSemantic)
                return aIsSemantic ? -1 : 1;
            int order = aIsSemantic ? aVersion.CompareTo(bVersion) : 0;
            return order != 0 ? -order : -string.CompareOrdinal(a, b);
        }

        internal ProviderInfo(string providerKey) : this(providerKey, null, null, 0)
        {
        }

        internal ProviderInfo(string providerKey, string version, string group, int groupPriority)
        {
            ProviderKey = providerKey;
            Version = string.IsNullOrWhiteSpace(version) ? kUnversioned : version;
            Group = group;
            GroupPriority = groupPriority;
        }
    }
}
