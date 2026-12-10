using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal class ProviderLibrary
    {
        internal static event Action<IReadOnlyList<GUID>> OnProvidersReloaded;

        internal static void NotifyProvidersReloaded(IReadOnlyList<GUID> modifiedAssetIDs)
            => OnProvidersReloaded?.Invoke(modifiedAssetIDs);

        static ProviderLibrary s_instance;

        internal static bool IsInitialized => s_instance != null;

        internal static bool TryGetInstance(out ProviderLibrary instance)
        {
            if (AssetDatabase.IsAssetImportWorkerProcess())
            {
                instance = null;
                return false;
            }
            if (s_instance is null)
            {
                s_instance = new ProviderLibrary();
                ProviderDiscovery.PopulateLibrary(s_instance);
            }
            instance = s_instance;
            return true;
        }

        Dictionary<(string key, string version), (IProvider provider, ProviderInfo info)> m_entries = new();
        Dictionary<(string key, string version), List<IProvider>> m_conflicts = new();
        Dictionary<string, SortedSet<string>> m_versionsByKey = new();
        Dictionary<GUID, HashSet<(string key, string version)>> m_entriesByAsset = new();
        Dictionary<string, SortedSet<(int priority, (string key, string version) entry)>> m_groupMembers = new();

        static readonly IComparer<string> kVersionComparer = Comparer<string>.Create(ProviderInfo.CompareVersion);
        static readonly IComparer<(int priority, (string key, string version) entry)> kPriorityComparer = Comparer<(int, (string, string))>.Create(ComparePriority);

        static (string key, string version) EntryKey(ProviderInfo info) => (info.ProviderKey, info.Version);

        static bool IsNewer(string version, string than) => ProviderInfo.CompareVersion(version, than) < 0;

        static int ComparePriority((int priority, (string key, string version) entry) a, (int priority, (string key, string version) entry) b)
        {
            var byPriority = -a.priority.CompareTo(b.priority);
            return byPriority != 0 ? byPriority : string.CompareOrdinal(a.entry.key, b.entry.key);
        }

        internal bool TryAdd(IProvider provider) // TODO(SVFXG-918): Improve feedback and logging for conflicts.
        {
            var info = provider?.Info ?? default;
            if (string.IsNullOrEmpty(info.ProviderKey))
                return false;

            var entry = EntryKey(info);

            if (m_conflicts.TryGetValue(entry, out var conflicts))
            {
                conflicts.Add(provider);
                return false;
            }

            if (m_entries.TryGetValue(entry, out var existing))
            {
                RemoveEntry(entry);
                m_conflicts.Add(entry, new List<IProvider> { provider, existing.provider });
                return false;
            }

            m_entries.Add(entry, (provider, info));

            if (!m_versionsByKey.TryGetValue(info.ProviderKey, out var versions))
                m_versionsByKey.Add(info.ProviderKey, versions = new SortedSet<string>(kVersionComparer));
            versions.Add(entry.version);

            if (provider.AssetID != default)
            {
                if (!m_entriesByAsset.TryGetValue(provider.AssetID, out var entries))
                    m_entriesByAsset.Add(provider.AssetID, entries = new HashSet<(string key, string version)>());
                entries.Add(entry);
            }

            if (info.Group != null)
            {
                if (!m_groupMembers.TryGetValue(info.Group, out var members))
                    m_groupMembers.Add(info.Group, members = new SortedSet<(int priority, (string key, string version) entry)>(kPriorityComparer));

                (int priority, (string key, string version) entry)? current = null;
                foreach (var member in members)
                {
                    if (member.entry.key == info.ProviderKey)
                    {
                        current = member;
                        break;
                    }
                }

                if (current == null)
                    members.Add((info.GroupPriority, entry));
                else if (IsNewer(entry.version, current.Value.entry.version))
                {
                    members.Remove(current.Value);
                    members.Add((info.GroupPriority, entry));
                }
            }

            return true;
        }

        internal void ClearByAssetID(GUID assetID)
        {
            if (assetID == default)
                return;

            if (m_entriesByAsset.Remove(assetID, out var entries))
                foreach (var entry in entries)
                    RemoveEntry(entry);

            List<(string key, string version)> resolved = new();
            foreach (var (entry, conflicts) in m_conflicts)
                if (conflicts.RemoveAll(conflict => conflict.AssetID == assetID) > 0 && conflicts.Count <= 1)
                    resolved.Add(entry);

            foreach (var entry in resolved)
            {
                var survivors = m_conflicts[entry];
                m_conflicts.Remove(entry);
                if (survivors.Count == 1)
                    TryAdd(survivors[0]);
            }
        }

        internal bool TryGet<T>(string key, out IProvider<T> provider) where T : IDefinition
        {
            foreach (var typedProvider in ProvidersByVersion<T>(key))
            {
                provider = typedProvider;
                return true;
            }
            provider = null;
            return false;
        }

        internal IEnumerable<IProvider<T>> MainProviders<T>() where T : IDefinition
        {
            foreach (var members in m_groupMembers.Values)
            {
                foreach (var member in members)
                {
                    if (m_entries[member.entry].provider is IProvider<T> typedProvider)
                    {
                        yield return typedProvider;
                        break;
                    }
                }
            }

            foreach (var (key, versions) in m_versionsByKey)
            {
                var (provider, info) = m_entries[(key, versions.Min)];
                if (info.Group == null && provider is IProvider<T> typedProvider)
                    yield return typedProvider;
            }
        }

        internal IEnumerable<IProvider<T>> ProvidersByVersion<T>(string key) where T : IDefinition
        {
            if (m_versionsByKey.TryGetValue(key, out var versions))
                foreach (var version in versions)
                    if (m_entries[(key, version)].provider is IProvider<T> typedProvider)
                        yield return typedProvider;
        }

        internal IEnumerable<IProvider<T>> ProvidersByGroup<T>(string groupKey) where T : IDefinition
        {
            if (m_groupMembers.TryGetValue(groupKey, out var members))
                foreach (var member in members)
                    if (m_entries[member.entry].provider is IProvider<T> typedProvider)
                        yield return typedProvider;
        }

        internal bool IsTracked(GUID assetID)
        {
            if (assetID == default)
                return false;

            if (m_entriesByAsset.ContainsKey(assetID))
                return true;

            foreach (var conflicts in m_conflicts.Values)
                foreach (var conflict in conflicts)
                    if (conflict.AssetID == assetID)
                        return true;
            return false;
        }

        void RemoveEntry((string key, string version) entry)
        {
            if (!m_entries.Remove(entry, out var removed))
                return;

            var (provider, info) = removed;
            if (m_entriesByAsset.TryGetValue(provider.AssetID, out var entries))
            {
                entries.Remove(entry);
                if (entries.Count == 0)
                    m_entriesByAsset.Remove(provider.AssetID);
            }

            if (m_versionsByKey.TryGetValue(info.ProviderKey, out var versions))
            {
                versions.Remove(entry.version);
                if (versions.Count == 0)
                    m_versionsByKey.Remove(info.ProviderKey);
            }

            if (info.Group != null && m_groupMembers.TryGetValue(info.Group, out var members))
            {
                if (members.Remove((info.GroupPriority, entry)) && versions != null)
                {
                    foreach (var version in versions)
                    {
                        var next = m_entries[(info.ProviderKey, version)].info;
                        if (next.Group == info.Group)
                        {
                            members.Add((next.GroupPriority, EntryKey(next)));
                            break;
                        }
                    }
                }

                if (members.Count == 0)
                    m_groupMembers.Remove(info.Group);
            }
        }
    }
}
