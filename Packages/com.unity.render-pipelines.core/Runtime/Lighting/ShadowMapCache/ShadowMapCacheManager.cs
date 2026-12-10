using System;
using System.Collections.Generic;

namespace UnityEngine.Rendering
{
    internal static class ShadowMapCacheManager
    {
        internal const int k_EvictableAfterInvisibleFrames = 1;

        sealed class LargestFootprintFirst : IComparer<ShadowMapCacheEntry>
        {
            public int Compare(ShadowMapCacheEntry a, ShadowMapCacheEntry b)
            {
                long aTexels = (long)a.resolution * a.resolution * a.sliceCount;
                long bTexels = (long)b.resolution * b.resolution * b.sliceCount;
                return bTexels.CompareTo(aTexels);
            }
        }

        static readonly LargestFootprintFirst s_LargestFootprintFirst = new();

        static uint GetBoundsRequestCount(in ShadowMapCacheLight light) => light.boundsRequests != null ? light.boundsRequests.count : 0;

        static void ApplyBoundsRequests(in ShadowMapCacheLight light, ShadowMapCacheEntry entry, Plane[] slicePlanes)
        {
            uint count = GetBoundsRequestCount(light);
            uint applied = entry.appliedBoundsRequestCount;
            if (count == applied)
                return;
            entry.appliedBoundsRequestCount = count;
            if (!entry.contentValid || entry.refreshRequested)
                return;
            if (count - applied > ShadowMapCacheBoundsRequests.k_Capacity)
            {
                entry.refreshRequested = true;
                entry.pendingInvalidation |= ShadowMapCacheInvalidation.Requested;
                return;
            }

            int staleSliceMask = entry.staleSliceMask;
            for (int slice = 0; slice < entry.sliceCount; ++slice)
            {
                ShadowMapCacheSlice cached = entry.slices[slice];
                GeometryUtility.CalculateFrustumPlanes(cached.projectionMatrix * cached.viewMatrix, slicePlanes);
                for (uint request = applied; request != count; ++request)
                {
                    if (GeometryUtility.TestPlanesAABB(slicePlanes, light.boundsRequests.Get(request)))
                    {
                        staleSliceMask |= 1 << slice;
                        break;
                    }
                }
            }

            if (staleSliceMask != entry.staleSliceMask)
            {
                entry.staleSliceMask = staleSliceMask;
                entry.pendingInvalidation |= ShadowMapCacheInvalidation.BoundsRequested;
            }
        }

        public static void Update(in ShadowMapCacheFrame frame, ReadOnlySpan<ShadowMapCacheLight> lights, ShadowMapCache state, List<ShadowMapCacheLightDecision> decisions)
        {
            decisions?.Clear();

            if (frame.atlasSize != state.atlasSize || frame.atlasGeneration != state.atlasGeneration || frame.minBlockSize != state.minBlockSize)
                state.ResetAtlas(frame.atlasSize, frame.atlasGeneration, frame.minBlockSize);

            int revision = ++state.m_Revision;
            List<ShadowMapCacheEntry> slotRequests = state.m_SlotRequestScratch;
            slotRequests.Clear();

            for (int i = 0; i < lights.Length; ++i)
            {
                ShadowMapCacheLight light = lights[i];
                ShadowMapCacheEntry entry = state.GetOrCreateEntry(light.lightId, out bool created);
                entry.lastSeenRevision = revision;

                if (created)
                {
                    entry.sliceCount = light.sliceCount;
                    entry.resolution = light.resolution;
                    entry.lightVolumeHash = light.lightVolumeHash;
                    entry.shadowSettingsHash = light.shadowSettingsHash;
                    entry.requestCount = light.requestCount;
                    entry.appliedBoundsRequestCount = GetBoundsRequestCount(light);
                }

                if (entry.resolution != light.resolution || entry.sliceCount != light.sliceCount)
                {
                    state.ReleaseSlot(entry);
                    entry.resolution = light.resolution;
                    entry.sliceCount = light.sliceCount;
                    entry.Invalidate(ShadowMapCacheInvalidation.ResolutionChanged);
                }

                entry.lightVolumeChangedInLastUpdate = entry.lightVolumeHash != light.lightVolumeHash;
                if (entry.lightVolumeChangedInLastUpdate)
                {
                    entry.lightVolumeHash = light.lightVolumeHash;
                    entry.Invalidate(ShadowMapCacheInvalidation.LightVolumeChanged);
                }

                if (entry.shadowSettingsHash != light.shadowSettingsHash)
                {
                    entry.shadowSettingsHash = light.shadowSettingsHash;
                    entry.Invalidate(ShadowMapCacheInvalidation.ShadowSettingsChanged);
                }

                if (entry.lightCullingMask != light.cullingMask)
                {
                    entry.lightCullingMask = light.cullingMask;
                    if (!created)
                        entry.Invalidate(ShadowMapCacheInvalidation.ShadowSettingsChanged);
                }

                if (entry.requestCount != light.requestCount)
                {
                    entry.requestCount = light.requestCount;
                    if (entry.contentValid)
                    {
                        entry.refreshRequested = true;
                        entry.pendingInvalidation |= ShadowMapCacheInvalidation.Requested;
                    }
                }

                ApplyBoundsRequests(light, entry, state.m_SlicePlanesScratch);

                if (!entry.hasSlot)
                    slotRequests.Add(entry);
            }

            state.RemoveEntriesNotSeenIn(revision);
            state.EvictLeastRecentlyVisibleUntilWithin(frame.budgetTexels, frame.frameIndex, k_EvictableAfterInvisibleFrames);

            slotRequests.Sort(s_LargestFootprintFirst);
            foreach (ShadowMapCacheEntry entry in slotRequests)
            {
                bool acquired = state.TryAcquireSlot(entry, frame.budgetTexels, frame.minBlockSize);
                if (!acquired && entry.WasVisibleWithin(frame.frameIndex, k_EvictableAfterInvisibleFrames) && state.FitsAnEmptyAtlas(entry, frame.budgetTexels, frame.minBlockSize))
                {
                    while (!acquired && state.TryEvictLeastRecentlyVisible(frame.frameIndex, k_EvictableAfterInvisibleFrames))
                        acquired = state.TryAcquireSlot(entry, frame.budgetTexels, frame.minBlockSize);
                }

                if (acquired)
                    entry.contentValid = false;
            }
            slotRequests.Clear();

            if (decisions == null)
                return;

            for (int i = 0; i < lights.Length; ++i)
            {
                state.TryGetEntry(lights[i].lightId, out ShadowMapCacheEntry entry);
                decisions.Add(new ShadowMapCacheLightDecision
                {
                    lightId = entry.lightId,
                    status = entry.status,
                    invalidation = entry.pendingInvalidation,
                });
            }
        }
    }
}
