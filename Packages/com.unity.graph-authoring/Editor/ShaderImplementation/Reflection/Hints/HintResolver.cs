using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using GUID = UnityEngine.GUID;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints
{
    // TODO (SVFXG-914): Hints processing and representation improvements planned.
    internal static class HintResolver
    {
        // Read before hints resolve, since the key has no synonyms.
        internal static string ReadProviderKey(IReadOnlyDictionary<string, string> rawHints)
            => rawHints != null && rawHints.TryGetValue(Func.kProviderKey, out var key) && !string.IsNullOrWhiteSpace(key) ? key.Trim() : null;

        // Read the way the version hint resolves it: the first form present wins.
        internal static string ReadVersion(IReadOnlyDictionary<string, string> rawHints)
        {
            if (rawHints != null)
                foreach (var key in DisqualifyKey(Func.kVersion, true))
                    if (rawHints.TryGetValue(key, out var version))
                        return string.IsNullOrWhiteSpace(version) || version == ProviderInfo.kUnversioned ? null : version;
            return null;
        }

        internal static void Merge(Dictionary<string, string> into, IReadOnlyDictionary<string, string> hints, string parameter, string subject, List<Message> messages)
        {
            if (hints == null)
                return;
            foreach (var (hint, value) in hints)
            {
                if (!into.TryGetValue(hint, out var kept))
                    into.Add(hint, value);
                else if (kept != value)
                    messages.Add(new Message($"{(parameter != null ? $"'{parameter}': " : string.Empty)}'{hint}' is '{kept}' in one declaration and '{value}' in another; '{kept}' is used.", MessageSeverity.Warning, subject));
            }
        }

        internal static void Override(Dictionary<string, string> inherited, IReadOnlyDictionary<string, string> overrides)
        {
            List<string> replaced = new();
            foreach (var inheritedKey in inherited.Keys)
                foreach (var key in overrides.Keys)
                    if (inheritedKey == key || Overlap(inheritedKey, key))
                    {
                        replaced.Add(inheritedKey);
                        break;
                    }

            foreach (var key in replaced)
                inherited.Remove(key);
            foreach (var (key, value) in overrides)
                inherited[key] = value;
        }

        // The same hint, or hints of the same conflict class.
        static bool Overlap(string a, string b)
        {
            GetStrongHints();
            if (!s_synonymMap.TryGetValue(a, out var aMatches) || !s_synonymMap.TryGetValue(b, out var bMatches))
                return false;
            foreach (var aMatch in aMatches)
            {
                var aConflicts = s_hintsByKey[aMatch.StrongHintKey].Conflicts;
                foreach (var bMatch in bMatches)
                {
                    if (aMatch.StrongHintKey == bMatch.StrongHintKey)
                        return true;
                    var bConflicts = s_hintsByKey[bMatch.StrongHintKey].Conflicts;
                    if (aConflicts != null && bConflicts != null)
                        foreach (var conflict in aConflicts)
                            foreach (var other in bConflicts)
                                if (conflict == other)
                                    return true;
                }
            }
            return false;
        }

        // All registered strong hints and derived lookup maps — built once via TypeCache, reused across all calls.
        static IStrongHint[] s_strongHints;
        static Dictionary<string, IStrongHint> s_hintsByKey;
        static Dictionary<string, List<(string StrongHintKey, int Priority)>> s_synonymMap;

        static IStrongHint[] GetStrongHints()
        {
            if (s_strongHints != null)
                return s_strongHints;

            var discovered = TypeCache.GetTypesWithAttribute<StrongHintAttribute>();
            var strongHints = new List<IStrongHint>();
            foreach (var type in discovered)
            {
                if (!type.IsAbstract && !type.IsInterface && typeof(IStrongHint).IsAssignableFrom(type))
                    strongHints.Add((IStrongHint)Activator.CreateInstance(type, nonPublic: true));
            }
            s_strongHints = strongHints.ToArray();

            // Build synonym map from hint metadata — cached alongside s_strongHints.
            s_hintsByKey = new Dictionary<string, IStrongHint>();
            s_synonymMap = new Dictionary<string, List<(string StrongHintKey, int Priority)>>();

            foreach (var hint in s_strongHints)
            {
                s_hintsByKey[hint.Key] = hint;

                int priority = 0;
                if (!s_synonymMap.TryAdd(hint.Key, new() { (hint.Key, priority) }))
                    s_synonymMap[hint.Key].Add((hint.Key, priority));

                if (!hint.AllowDisqualifiedSynonyms)
                    continue;

                var alternates = new List<string>(DisqualifyKey(hint.Key));
                if (hint.Synonyms != null)
                    foreach (var synonym in hint.Synonyms)
                        alternates.AddRange(DisqualifyKey(synonym, true));

                foreach (var alternate in alternates)
                {
                    priority++;
                    if (!s_synonymMap.TryAdd(alternate, new() { (hint.Key, priority) }))
                        s_synonymMap[alternate].Add((hint.Key, priority));
                }
            }

            return s_strongHints;
        }

        internal readonly struct HintContext : IProvider<IFieldCollection>
        {
            public ProviderInfo Info => new(null);
            public GUID AssetID { get; }
            public IFieldCollection Definition { get; }
            public IProvider Clone() => this;

            internal HintContext(GUID assetID, IFieldCollection definition)
            {
                AssetID = assetID;
                Definition = definition;
            }
        }

        // Resolves a raw string hint dict against all registered hints, returning
        // a collection of resolved IStrongHint instances. Handles synonym matching,
        // conflict detection, and AlwaysProcess fallbacks.
        internal static IReadOnlyCollection<IStrongHint> Resolve(
            IReadOnlyDictionary<string, string> rawHints,
            IDefinition obj,
            IProvider provider)
        {
            var hints = GetStrongHints();
            var hintsByKey = s_hintsByKey;
            var synonymMap = s_synonymMap;
            var result = new List<IStrongHint>();

            // Match raw hint keys to hint keys via synonym map.
            var foundHints = new Dictionary<string, (string Synonym, int Priority)>();
            var conflictCases = new Dictionary<string, HashSet<string>>();
            var conflictedHints = new HashSet<string>();

            foreach (var rawHintKey in rawHints.Keys)
            {
                if (!synonymMap.TryGetValue(rawHintKey, out var matches))
                    continue;

                foreach (var match in matches)
                {
                    if (!foundHints.TryAdd(match.StrongHintKey, (rawHintKey, match.Priority)))
                    {
                        if (match.Priority < foundHints[match.StrongHintKey].Priority)
                            foundHints[match.StrongHintKey] = (rawHintKey, match.Priority);
                    }

                    if (hintsByKey[match.StrongHintKey].Conflicts != null)
                        foreach (var conflictClass in hintsByKey[match.StrongHintKey].Conflicts)
                            if (!conflictCases.TryAdd(conflictClass, new HashSet<string>() { match.StrongHintKey }))
                                conflictCases[conflictClass].Add(match.StrongHintKey);
                }
            }

            // Emit conflict messages and collect conflicted hint keys.
            foreach (var caseKV in conflictCases)
            {
                if (caseKV.Value.Count == 1)
                    continue;

                conflictedHints.UnionWith(caseKV.Value);

                StringBuilder sb = new();
                bool first = true;
                sb.Append($"Conflicting hints of class '{caseKV.Key}' found, ignoring: ");
                foreach (var conflictKey in caseKV.Value)
                {
                    if (!first) sb.Append(", ");
                    sb.Append($"'{conflictKey}'");
                    first = false;
                }
                result.Add(new MessageHint(caseKV.Key, sb.ToString()));
            }

            // Resolve each hint.
            foreach (var hint in hints)
            {
                if (conflictedHints.Contains(hint.Key))
                    continue;

                string synonymUsed = null;
                string rawHintValue = null;
                bool found;
                bool shouldProcess = hint.AlwaysProcess;

                if (found = foundHints.TryGetValue(hint.Key, out var rawHintData))
                {
                    shouldProcess = true;
                    synonymUsed = rawHintData.Synonym;
                    rawHintValue = rawHints[synonymUsed];
                }

                if (!shouldProcess)
                    continue;

                var instance = (IStrongHint)Activator.CreateInstance(hint.GetType(), nonPublic: true);
                instance.Initialize(found, rawHintValue, obj, provider, synonymUsed, rawHints);
                if (instance.IsResolved || instance.Message != null)
                    result.Add(instance);
            }

            return result;
        }

        // eg. "unity:engine:sg:HintKey" => "engine:sg:HintKey", "sg:HintKey", "HintKey"
        static IEnumerable<string> DisqualifyKey(string key, bool inclusive = false)
        {
            if (inclusive)
                yield return key;

            for (int i = 0; i < key.Length - 1; ++i)
            {
                if (key[i] == ':')
                {
                    int j;
                    for (j = i + 1; j < key.Length && key[j] == ':'; ++j);
                    string candidate = key[j..];
                    if (!string.IsNullOrEmpty(candidate))
                        yield return candidate;
                }
            }
        }
    }
}
