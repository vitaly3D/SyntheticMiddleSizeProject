using System;
using System.Collections.Generic;

namespace UnityEngine.Rendering
{
    internal sealed class ShadowMapCacheEntry
    {
        const int k_PointLightFaceCount = 6;
        public const int k_MaxSlices = k_PointLightFaceCount;
        public const int k_NeverVisible = int.MinValue;

        public EntityId lightId;
        public int sliceCount;
        public int resolution;
        public Hash128 lightVolumeHash;
        public Hash128 shadowSettingsHash;
        public uint requestCount;
        public bool hasSlot;
        public bool contentValid;
        public bool refreshRequested;
        public int staleSliceMask;
        public uint appliedBoundsRequestCount;
        public int lightCullingMask;
        public int contentCullingMask;
        public EntityId contentViewId;
        public bool contentRenderedToTexture;
        public int lastVisibleFrame = k_NeverVisible;
        public bool lightVolumeChangedInLastUpdate;
        public ShadowMapCacheInvalidation pendingInvalidation;
        public readonly RectInt[] blocks = new RectInt[k_MaxSlices];
        public readonly ShadowMapCacheSlice[] slices = new ShadowMapCacheSlice[k_MaxSlices];

        internal int lastSeenRevision;

        public ShadowMapCacheLightStatus status
        {
            get
            {
                if (!hasSlot)
                    return ShadowMapCacheLightStatus.NoSlot;
                if (!contentValid)
                    return ShadowMapCacheLightStatus.Invalid;
                return refreshRequested || staleSliceMask != 0 ? ShadowMapCacheLightStatus.RefreshRequested : ShadowMapCacheLightStatus.Valid;
            }
        }

        public RectInt GetTile(int sliceIndex)
        {
            RectInt block = blocks[sliceIndex];
            return new RectInt(block.x, block.y, resolution, resolution);
        }

        public bool WasVisibleWithin(int frameIndex, int frameCount)
        {
            return lastVisibleFrame != k_NeverVisible && frameIndex - lastVisibleFrame <= frameCount;
        }

        internal void Invalidate(ShadowMapCacheInvalidation reason)
        {
            contentValid = false;
            refreshRequested = false;
            staleSliceMask = 0;
            pendingInvalidation |= reason;
        }
    }

    internal sealed class ShadowMapCache
    {
        readonly Dictionary<EntityId, ShadowMapCacheEntry> m_Entries = new();
        readonly Stack<ShadowMapCacheEntry> m_EntryPool = new();
        readonly List<EntityId> m_RemovalScratch = new();
        readonly ShadowMapCacheAtlasAllocator m_Allocator = new(0, 1);

        internal readonly List<ShadowMapCacheEntry> m_SlotRequestScratch = new();
        const int k_FrustumPlaneCount = 6;

        internal readonly Plane[] m_SlicePlanesScratch = new Plane[k_FrustumPlaneCount];

        internal int m_Revision;

        public int atlasSize { get; internal set; }
        public int minBlockSize { get; internal set; }
        public uint atlasGeneration { get; internal set; }
        public int entryCount => m_Entries.Count;
        public ShadowMapCacheAtlasAllocator allocator => m_Allocator;
        public Dictionary<EntityId, ShadowMapCacheEntry>.ValueCollection entries => m_Entries.Values;

        public bool TryGetEntry(EntityId lightId, out ShadowMapCacheEntry entry) => m_Entries.TryGetValue(lightId, out entry);

        public void InvalidateContentRenderedBy(EntityId viewId)
        {
            foreach (ShadowMapCacheEntry entry in m_Entries.Values)
            {
                if (entry.contentValid && entry.contentViewId == viewId)
                    entry.Invalidate(ShadowMapCacheInvalidation.ContentViewLost);
            }
        }

        public void Commit(EntityId lightId, ReadOnlySpan<ShadowMapCacheSlice> renderedSlices, in ShadowMapCacheView view, uint generation)
        {
            if (generation != atlasGeneration || !m_Entries.TryGetValue(lightId, out ShadowMapCacheEntry entry) || !entry.hasSlot)
                return;
            if (renderedSlices.Length != entry.sliceCount)
                return;

            for (int i = 0; i < renderedSlices.Length; ++i)
                entry.slices[i] = renderedSlices[i];

            entry.contentValid = true;
            entry.contentCullingMask = view.cullingMask & entry.lightCullingMask;
            entry.contentViewId = view.viewId;
            entry.contentRenderedToTexture = view.rendersToTexture;
            entry.refreshRequested = false;
            entry.staleSliceMask = 0;
            entry.pendingInvalidation = ShadowMapCacheInvalidation.None;
        }

        internal ShadowMapCacheEntry GetOrCreateEntry(EntityId lightId, out bool created)
        {
            created = !m_Entries.TryGetValue(lightId, out ShadowMapCacheEntry entry);
            if (created)
            {
                entry = m_EntryPool.Count > 0 ? m_EntryPool.Pop() : new ShadowMapCacheEntry();
                ResetEntry(entry, lightId);
                m_Entries.Add(lightId, entry);
            }
            return entry;
        }

        internal void EvictLeastRecentlyVisibleUntilWithin(long budgetTexels, int frameIndex, int evictableAfterInvisibleFrames)
        {
            while (m_Allocator.allocatedTexels > budgetTexels)
            {
                if (!TryEvictLeastRecentlyVisible(frameIndex, evictableAfterInvisibleFrames))
                    return;
            }
        }

        internal bool TryEvictLeastRecentlyVisible(int frameIndex, int evictableAfterInvisibleFrames)
        {
            ShadowMapCacheEntry evicted = null;
            foreach (ShadowMapCacheEntry entry in m_Entries.Values)
            {
                if (!entry.hasSlot || entry.WasVisibleWithin(frameIndex, evictableAfterInvisibleFrames))
                    continue;
                if (evicted == null || entry.lastVisibleFrame < evicted.lastVisibleFrame)
                    evicted = entry;
            }

            if (evicted == null)
                return false;

            ReleaseSlot(evicted);
            evicted.Invalidate(ShadowMapCacheInvalidation.Evicted);
            return true;
        }

        internal void ReleaseSlot(ShadowMapCacheEntry entry)
        {
            if (!entry.hasSlot)
                return;

            for (int i = 0; i < entry.sliceCount; ++i)
                m_Allocator.Free(entry.blocks[i]);

            entry.hasSlot = false;
        }

        static bool HasAllocatableSlices(ShadowMapCacheEntry entry)
        {
            return entry.sliceCount > 0 && entry.sliceCount <= ShadowMapCacheEntry.k_MaxSlices && entry.resolution > 0;
        }

        static long GetNeededTexels(ShadowMapCacheEntry entry, int minBlockSize)
        {
            long blockSize = ShadowMapCacheAtlasAllocator.GetBlockSize(entry.resolution, minBlockSize);
            return blockSize * blockSize * entry.sliceCount;
        }

        internal bool FitsAnEmptyAtlas(ShadowMapCacheEntry entry, long budgetTexels, int minBlockSize)
        {
            if (!HasAllocatableSlices(entry))
                return false;

            long neededTexels = GetNeededTexels(entry, minBlockSize);
            long atlasTexels = (long)m_Allocator.atlasSize * m_Allocator.atlasSize;
            return neededTexels <= budgetTexels && neededTexels <= atlasTexels;
        }

        internal bool TryAcquireSlot(ShadowMapCacheEntry entry, long budgetTexels, int minBlockSize)
        {
            if (!HasAllocatableSlices(entry))
                return false;

            if (m_Allocator.allocatedTexels + GetNeededTexels(entry, minBlockSize) > budgetTexels)
                return false;

            for (int i = 0; i < entry.sliceCount; ++i)
            {
                if (m_Allocator.TryAllocate(entry.resolution, out entry.blocks[i]))
                    continue;

                for (int j = 0; j < i; ++j)
                    m_Allocator.Free(entry.blocks[j]);
                return false;
            }

            entry.hasSlot = true;
            return true;
        }

        internal void ResetAtlas(int size, uint generation, int minBlockSize)
        {
            m_Allocator.Reset(size, minBlockSize);
            atlasSize = size;
            this.minBlockSize = minBlockSize;
            atlasGeneration = generation;
            foreach (ShadowMapCacheEntry entry in m_Entries.Values)
            {
                entry.hasSlot = false;
                entry.Invalidate(ShadowMapCacheInvalidation.AtlasLost);
            }
        }

        internal void RemoveEntriesNotSeenIn(int seenRevision)
        {
            m_RemovalScratch.Clear();
            foreach (KeyValuePair<EntityId, ShadowMapCacheEntry> pair in m_Entries)
            {
                if (pair.Value.lastSeenRevision != seenRevision)
                    m_RemovalScratch.Add(pair.Key);
            }

            foreach (EntityId lightId in m_RemovalScratch)
            {
                ShadowMapCacheEntry entry = m_Entries[lightId];
                ReleaseSlot(entry);
                m_Entries.Remove(lightId);
                m_EntryPool.Push(entry);
            }
        }

        static void ResetEntry(ShadowMapCacheEntry entry, EntityId lightId)
        {
            entry.lightId = lightId;
            entry.sliceCount = 0;
            entry.resolution = 0;
            entry.lightVolumeHash = default;
            entry.shadowSettingsHash = default;
            entry.requestCount = 0;
            entry.hasSlot = false;
            entry.contentValid = false;
            entry.refreshRequested = false;
            entry.staleSliceMask = 0;
            entry.lightCullingMask = 0;
            entry.contentCullingMask = 0;
            entry.contentViewId = default;
            entry.contentRenderedToTexture = false;
            entry.lastVisibleFrame = ShadowMapCacheEntry.k_NeverVisible;
            entry.lightVolumeChangedInLastUpdate = false;
            entry.pendingInvalidation = ShadowMapCacheInvalidation.FirstUse;
            entry.lastSeenRevision = 0;
        }
    }
}
