using System;
using System.Collections.Generic;

namespace UnityEngine.Rendering
{
    internal static class ShadowClipmapManager
    {
        internal const int k_OwnerLostAfterFrames = 60;
        internal const int k_MaxRegionsPerUpdate = 6;

        public static void UpdateLight(in ShadowClipmapLight light, ShadowClipmapState state)
        {
            if (!state.hasLight || state.lightId != light.lightId)
            {
                state.ClearLight();
                state.hasLight = true;
                state.lightId = light.lightId;
                state.rotation = light.rotation;
                state.lightView = ShadowClipmapMath.GetLightView(light.rotation);
                state.cascadeCount = light.cascadeCount;
                state.cascadeResolution = light.cascadeResolution;
                state.pageResolution = light.pageResolution;
                state.firstCachedLevel = light.firstCachedLevel;
                state.casterHash = light.casterHash;
                state.requestCount = light.requestCount;
                state.appliedBoundsRequestCount = GetBoundsRequestCount(light);
                state.boundsInvalidatedPages = 0;
                state.refreshMode = light.refreshMode;
                state.refreshPagesPerFrame = light.refreshPagesPerFrame;
                for (int i = 0; i < ShadowClipmapState.k_MaxLevels; ++i)
                    state.m_LevelRequestCounts[i] = GetLevelRequestCount(light, i);
                return;
            }

            state.firstCachedLevel = light.firstCachedLevel;
            state.refreshMode = light.refreshMode;
            state.refreshPagesPerFrame = light.refreshPagesPerFrame;

            Quaternion previous = state.rotation;
            Quaternion current = light.rotation;
            state.rotationChangedInLastUpdate = previous.x != current.x || previous.y != current.y || previous.z != current.z || previous.w != current.w;
            if (state.rotationChangedInLastUpdate)
            {
                state.rotation = current;
                state.lightView = ShadowClipmapMath.GetLightView(current);
                state.InvalidateLevels(ShadowClipmapInvalidation.LightRotated);
            }

            if (state.cascadeCount != light.cascadeCount || state.cascadeResolution != light.cascadeResolution || state.pageResolution != light.pageResolution)
            {
                state.cascadeCount = light.cascadeCount;
                state.cascadeResolution = light.cascadeResolution;
                state.pageResolution = light.pageResolution;
                state.InvalidateLevels(ShadowClipmapInvalidation.ResolutionChanged);
            }

            if (state.casterHash != light.casterHash)
            {
                state.casterHash = light.casterHash;
                state.InvalidateLevels(ShadowClipmapInvalidation.CasterSettingsChanged);
            }

            if (state.requestCount != light.requestCount)
            {
                state.requestCount = light.requestCount;
                if (light.refreshMode == ShadowClipmapRefreshMode.Immediate)
                    state.InvalidateLevels(ShadowClipmapInvalidation.Requested);
                else
                    MarkLevelsStale(state, 0, ShadowClipmapState.k_MaxLevels);
            }

            for (int i = 0; i < ShadowClipmapState.k_MaxLevels; ++i)
            {
                uint levelRequestCount = GetLevelRequestCount(light, i);
                if (state.m_LevelRequestCounts[i] == levelRequestCount)
                    continue;
                state.m_LevelRequestCounts[i] = levelRequestCount;
                MarkLevelsStale(state, i, i + 1);
            }

            ApplyBoundsRequests(light, state);
        }

        static uint GetLevelRequestCount(in ShadowClipmapLight light, int level)
        {
            return light.levelRequestCounts != null && level < light.levelRequestCounts.Length ? light.levelRequestCounts[level] : 0;
        }

        static void MarkLevelsStale(ShadowClipmapState state, int firstLevel, int endLevel)
        {
            for (int i = firstLevel; i < endLevel; ++i)
            {
                if (state.GetLevel(i).MarkStale() > 0)
                    state.GetLevel(i).pendingInvalidation |= ShadowClipmapInvalidation.Requested;
            }
        }

        static uint GetBoundsRequestCount(in ShadowClipmapLight light) => light.boundsRequests != null ? light.boundsRequests.count : 0;

        static void ApplyBoundsRequests(in ShadowClipmapLight light, ShadowClipmapState state)
        {
            state.boundsInvalidatedPages = 0;
            uint count = GetBoundsRequestCount(light);
            uint applied = state.appliedBoundsRequestCount;
            if (count == applied)
                return;
            state.appliedBoundsRequestCount = count;
            if (count - applied > ShadowMapCacheBoundsRequests.k_Capacity)
            {
                state.InvalidateLevels(ShadowClipmapInvalidation.Requested);
                return;
            }

            for (uint request = applied; request != count; ++request)
            {
                Bounds bounds = light.boundsRequests.Get(request);
                for (int i = 0; i < ShadowClipmapState.k_MaxLevels; ++i)
                {
                    ShadowClipmapLevel level = state.GetLevel(i);
                    if (!level.isValid || !level.hasOrigin)
                        continue;
                    RectInt pages = ShadowClipmapMath.GetBoundsPages(state.lightView, bounds, level.geometry, light.invalidationMarginTexels);
                    state.boundsInvalidatedPages += level.InvalidatePages(pages, ShadowClipmapInvalidation.BoundsRequested);
                }
            }
        }

        public static bool IsCurrent(in ShadowClipmapLight light, ShadowClipmapState state)
        {
            Quaternion rotation = state.rotation;
            return state.hasLight
                && state.lightId == light.lightId
                && rotation.x == light.rotation.x && rotation.y == light.rotation.y && rotation.z == light.rotation.z && rotation.w == light.rotation.w
                && state.cascadeCount == light.cascadeCount
                && state.cascadeResolution == light.cascadeResolution
                && state.pageResolution == light.pageResolution
                && state.firstCachedLevel == light.firstCachedLevel
                && state.casterHash == light.casterHash
                && state.requestCount == light.requestCount
                && state.appliedBoundsRequestCount == GetBoundsRequestCount(light)
                && LevelRequestCountsMatch(light, state);
        }

        static bool LevelRequestCountsMatch(in ShadowClipmapLight light, ShadowClipmapState state)
        {
            for (int i = 0; i < ShadowClipmapState.k_MaxLevels; ++i)
            {
                if (state.m_LevelRequestCounts[i] != GetLevelRequestCount(light, i))
                    return false;
            }
            return true;
        }

        public static bool CanClaimOwnership(ShadowClipmapState state, EntityId viewId, bool rendersToTexture, int frameIndex)
        {
            bool replacesTextureOwner = state.ownerRendersToTexture && !rendersToTexture;
            return !state.hasOwner || state.ownerViewId == viewId || replacesTextureOwner || frameIndex - state.ownerLastFrame > k_OwnerLostAfterFrames;
        }

        public static bool TryClaimOwnership(ShadowClipmapState state, EntityId viewId, bool rendersToTexture, int frameIndex)
        {
            if (!CanClaimOwnership(state, viewId, rendersToTexture, frameIndex))
                return false;

            state.hasOwner = true;
            state.ownerViewId = viewId;
            state.ownerRendersToTexture = rendersToTexture;
            state.ownerLastFrame = frameIndex;
            return true;
        }

        public static void ReleaseOwnership(ShadowClipmapState state, EntityId viewId)
        {
            if (state.hasOwner && state.ownerViewId == viewId)
                state.hasOwner = false;
        }

        public static void PlaceLevels(in ShadowClipmapOwner owner, ReadOnlySpan<ShadowClipmapCascade> cascades, int borderTexels, ShadowClipmapState state)
        {
            if (!state.hasLight || state.rotationChangedInLastUpdate)
                return;

            if (state.hasContent && state.contentHash != owner.contentHash)
                state.InvalidateLevels(ShadowClipmapInvalidation.OwnerContentChanged);

            int cascadeCount = Mathf.Min(state.cascadeCount, Mathf.Min(cascades.Length, ShadowClipmapState.k_MaxLevels));
            Vector3 positionLightSpace = ShadowClipmapMath.ToLightSpace(state.lightView, owner.position);
            ++state.epoch;

            for (int i = 0; i < Mathf.Min(state.firstCachedLevel, cascadeCount); ++i)
                state.GetLevel(i).Clear();

            int ringPages = 0;
            for (int i = state.firstCachedLevel; i < cascadeCount; ++i)
            {
                ShadowClipmapLevel level = state.GetLevel(i);
                ShadowClipmapCascade cascade = cascades[i];

                ShadowClipmapLevelGeometry geometry = level.geometry;
                ShadowClipmapInvalidation reason = ShadowClipmapInvalidation.None;
                if (!ShadowClipmapMath.IsGeometryUsable(geometry, cascade.texelSize, cascade.sphereDistance, state.cascadeResolution, state.pageResolution))
                {
                    geometry = ShadowClipmapMath.ComputeLevelGeometry(cascade.texelSize, cascade.sphereDistance, state.cascadeResolution, state.pageResolution);
                    reason |= ShadowClipmapInvalidation.GeometryChanged;
                }

                if (reason != ShadowClipmapInvalidation.None)
                    level.Reset(geometry, reason);
                float reach = cascade.sphereDistance + cascade.sphereRadius + borderTexels * geometry.texelSize;
                level.ownerDepthRange = ShadowClipmapMath.GetOwnerDepthRange(positionLightSpace.z, reach);
                ringPages += geometry.pagesPerSide * geometry.pagesPerSide;
            }

            for (int i = cascadeCount; i < ShadowClipmapState.k_MaxLevels; ++i)
                state.GetLevel(i).Clear();

            SizePool(state, ringPages);

            for (int i = state.firstCachedLevel; i < cascadeCount; ++i)
            {
                ShadowClipmapLevel level = state.GetLevel(i);
                ShadowClipmapLevelGeometry geometry = level.geometry;
                level.Scroll(ShadowClipmapMath.GetLevelOrigin(new Vector2(positionLightSpace.x, positionLightSpace.y), geometry));
                Vector3 centre = ShadowClipmapMath.ToLightSpace(state.lightView, cascades[i].sphereCentre);
                RectInt window = ShadowClipmapMath.GetWindow(cascades[i].windowCentre, state.cascadeResolution);
                level.windowPages = ShadowClipmapMath.GetPageRange(window, geometry.pageResolution);
                level.windowDepthRange = ShadowClipmapMath.GetWindowDepthRange(centre.z, cascades[i].sphereRadius, borderTexels * geometry.texelSize);
                level.InvalidateWindowPagesOutside(level.windowDepthRange);
                level.TouchWindow(state.epoch);
            }
        }

        static void SizePool(ShadowClipmapState state, int ringPages)
        {
            int windowPagesPerSide = state.cascadeResolution / state.pageResolution + 1;
            state.maxRegionPages = windowPagesPerSide * windowPagesPerSide;
            ShadowClipmapPagePool pool = state.pagePool;
            bool fullRing = state.poolBudgetPages <= 0;
            int slotsPerSide = ShadowClipmapMath.GetPoolSlotsPerSide(fullRing ? ringPages : state.poolBudgetPages);
            pool.clamped = slotsPerSide > state.maxPoolSlotsPerSide;
            slotsPerSide = Mathf.Min(slotsPerSide, state.maxPoolSlotsPerSide);
            bool keepsFullRingPool = fullRing && slotsPerSide < pool.slotsPerSide && 2 * slotsPerSide * slotsPerSide >= pool.capacity;
            if (slotsPerSide == pool.slotsPerSide || keepsFullRingPool)
                return;
            state.InvalidateLevels(ShadowClipmapInvalidation.PoolResized);
            pool.Resize(slotsPerSide);
        }

        public static int CollectRegions(ShadowClipmapState state, List<ShadowClipmapRegion> regions, int maxRegions = k_MaxRegionsPerUpdate)
        {
            if (!state.hasLight || state.rotationChangedInLastUpdate)
                return 0;

            int cascadeCount = Mathf.Min(state.cascadeCount, ShadowClipmapState.k_MaxLevels);
            for (int i = state.firstCachedLevel; i < cascadeCount; ++i)
                state.GetLevel(i).BeginCollect();

            int added = 0;
            bool windowsResident = true;
            List<RectInt> rects = state.m_RectScratch;
            for (int i = state.firstCachedLevel; i < cascadeCount && added < maxRegions; ++i)
            {
                ShadowClipmapLevel level = state.GetLevel(i);
                if (!level.isValid || !level.hasOrigin)
                    continue;
                if (!state.EnsureFreeSlots(level.CountPagesNeedingSlots(level.windowPages)))
                {
                    level.poolExhausted = true;
                    windowsResident = false;
                    continue;
                }
                rects.Clear();
                level.CoverMissing(level.windowPages, state.maxRegionPages, rects);
                for (int r = 0; r < rects.Count && added < maxRegions; ++r)
                {
                    level.Reserve(rects[r], state.epoch, true);
                    regions.Add(level.ToRegion(rects[r]));
                    ++added;
                }
            }

            if (added > 0 || !windowsResident)
                return added;

            added = CollectStale(state, regions, maxRegions);
            if (added > 0)
                return added;

            for (int i = state.firstCachedLevel; i < cascadeCount && added < maxRegions && state.pagePool.freeCount > 0; ++i)
            {
                ShadowClipmapLevel level = state.GetLevel(i);
                if (!level.isValid || !level.hasOrigin)
                    continue;
                if (level.CountPagesNeedingSlots(level.ringPages) <= state.pagePool.freeCount)
                    added += PrefetchNearestRects(state, level, regions, maxRegions - added);
                else
                    added += PrefetchShells(state, level, regions, maxRegions - added);
            }
            return added;
        }

        static int CollectStale(ShadowClipmapState state, List<ShadowClipmapRegion> regions, int maxRegions)
        {
            int budget = state.refreshMode == ShadowClipmapRefreshMode.PerPage ? Mathf.Max(1, state.refreshPagesPerFrame) : int.MaxValue;
            int cascadeCount = Mathf.Min(state.cascadeCount, ShadowClipmapState.k_MaxLevels);
            List<RectInt> rects = state.m_RectScratch;
            int added = 0;
            for (int i = cascadeCount - 1; i >= state.firstCachedLevel && added < maxRegions && budget > 0; --i)
            {
                ShadowClipmapLevel level = state.GetLevel(i);
                if (!level.isValid || !level.hasOrigin || level.stalePageCount == 0)
                    continue;
                rects.Clear();
                level.CoverStale(level.windowPages, state.maxRegionPages, rects);
                if (rects.Count == 0)
                    continue;
                for (int r = 0; r < rects.Count && added < maxRegions && budget > 0; ++r)
                {
                    RectInt rect = ShadowClipmapMath.TruncateToPageCount(rects[r], budget);
                    level.Reserve(rect, state.epoch, true);
                    regions.Add(level.ToRegion(rect));
                    budget -= rect.width * rect.height;
                    ++added;
                }
                if (state.refreshMode == ShadowClipmapRefreshMode.PerLevel)
                    break;
            }
            return added;
        }

        public static bool TryGetFallback(ShadowClipmapState state, int level, Vector2Int page, out int fallbackLevel, out RectInt fallbackPages)
        {
            fallbackLevel = -1;
            fallbackPages = default;
            ShadowClipmapLevel stale = state.GetLevel(level);
            if (!stale.IsPageStale(page))
                return false;
            float pageWorldSize = stale.geometry.pageWorldSize;
            int cascadeCount = Mathf.Min(state.cascadeCount, ShadowClipmapState.k_MaxLevels);
            for (int i = level + 1; i < cascadeCount; ++i)
            {
                ShadowClipmapLevel coarse = state.GetLevel(i);
                if (!coarse.isValid || !coarse.hasOrigin)
                    continue;
                float scale = pageWorldSize / coarse.geometry.pageWorldSize;
                int xMin = Mathf.FloorToInt(page.x * scale);
                int yMin = Mathf.FloorToInt(page.y * scale);
                int xMax = Mathf.CeilToInt((page.x + 1) * scale);
                int yMax = Mathf.CeilToInt((page.y + 1) * scale);
                var pages = new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
                if (!AreAllPagesFreshAndCovering(state.pagePool, coarse, pages, stale.windowDepthRange))
                    continue;
                fallbackLevel = i;
                fallbackPages = pages;
                return true;
            }
            return false;
        }

        static bool AreAllPagesFreshAndCovering(ShadowClipmapPagePool pool, ShadowClipmapLevel level, RectInt pages, in ShadowClipmapDepthRange windowDepthRange)
        {
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    if (!level.IsPageFresh(page) || !pool.CoversDepthRange(level.GetPoolSlot(page), windowDepthRange))
                        return false;
                }
            }
            return true;
        }

        static int PrefetchNearestRects(ShadowClipmapState state, ShadowClipmapLevel level, List<ShadowClipmapRegion> regions, int maxRegions)
        {
            List<RectInt> rects = state.m_RectScratch;
            rects.Clear();
            level.CoverMissing(level.ringPages, state.maxRegionPages, rects);
            int added = 0;
            while (rects.Count > 0 && added < maxRegions)
            {
                int nearest = 0;
                for (int r = 1; r < rects.Count; ++r)
                {
                    if (ShadowClipmapMath.GetPageGap(rects[r], level.windowPages) < ShadowClipmapMath.GetPageGap(rects[nearest], level.windowPages))
                        nearest = r;
                }
                RectInt rect = rects[nearest];
                rects[nearest] = rects[rects.Count - 1];
                rects.RemoveAt(rects.Count - 1);
                level.Reserve(rect, state.epoch, false);
                regions.Add(level.ToRegion(rect));
                ++added;
            }
            return added;
        }

        static int PrefetchShells(ShadowClipmapState state, ShadowClipmapLevel level, List<ShadowClipmapRegion> regions, int maxRegions)
        {
            RectInt window = level.windowPages;
            RectInt ring = level.ringPages;
            List<RectInt> rects = state.m_RectScratch;
            Span<RectInt> strips = stackalloc RectInt[4];
            int added = 0;
            for (int distance = 1; added < maxRegions && state.pagePool.freeCount > 0; )
            {
                RectInt inner = ShadowClipmapMath.Expand(window, distance - 1);
                if (inner.xMin <= ring.xMin && inner.yMin <= ring.yMin && inner.xMax >= ring.xMax && inner.yMax >= ring.yMax)
                    break;
                int thickness = ShadowClipmapMath.GetShellThickness(window, distance, state.maxRegionPages, state.pagePool.freeCount);
                ShadowClipmapMath.GetShellStrips(window, distance, thickness, strips);
                for (int s = 0; s < strips.Length && added < maxRegions && state.pagePool.freeCount > 0; ++s)
                {
                    rects.Clear();
                    level.CoverMissing(strips[s], state.maxRegionPages, rects);
                    for (int r = 0; r < rects.Count && added < maxRegions && state.pagePool.freeCount > 0; ++r)
                    {
                        RectInt rect = ShadowClipmapMath.TruncateTowardWindow(rects[r], window, state.pagePool.freeCount);
                        level.Reserve(rect, state.epoch, false);
                        regions.Add(level.ToRegion(rect));
                        ++added;
                    }
                }
                distance += thickness;
            }
            return added;
        }

        public static ShadowClipmapDepthRange GetRegionDepthRange(ShadowClipmapState state, in ShadowClipmapRegion region, in ShadowClipmapDepthRange casterDepthRange, bool castersKnown, out bool exact)
        {
            return ShadowClipmapMath.GetPageDepthRange(casterDepthRange, castersKnown, state.GetLevel(region.level).ownerDepthRange, out exact);
        }

        public static void CommitRendered(ShadowClipmapState state, in ShadowClipmapOwner owner, IReadOnlyList<ShadowClipmapRegion> regions, int firstRegion, int regionCount, in ShadowClipmapDepthRange casterDepthRange = default, bool castersKnown = true)
        {
            for (int i = firstRegion; i < firstRegion + regionCount; ++i)
            {
                ShadowClipmapRegion region = regions[i];
                ShadowClipmapDepthRange pageDepthRange = GetRegionDepthRange(state, region, casterDepthRange, castersKnown, out bool exact);
                state.GetLevel(region.level).MarkRendered(region.virtualTexels, pageDepthRange, exact);
            }
            state.hasContent = true;
            state.contentHash = owner.contentHash;
        }
    }

    internal static class ShadowClipmapResolver
    {
        public static ShadowClipmapCascadeAction ResolveCascade(ShadowClipmapState state, int cascadeIndex, in ShadowClipmapCascade cascade, int cascadeResolution, int borderTexels, in Hash128 viewContentHash, out RectInt window)
        {
            ShadowClipmapLiveReason reason = GetLiveReason(state, cascadeIndex, cascade, cascadeResolution, borderTexels, viewContentHash, out window);
            return reason == ShadowClipmapLiveReason.None ? ShadowClipmapCascadeAction.Compose : ShadowClipmapCascadeAction.RenderLive;
        }

        public static ShadowClipmapLiveReason GetLiveReason(ShadowClipmapState state, int cascadeIndex, in ShadowClipmapCascade cascade, int cascadeResolution, int borderTexels, in Hash128 viewContentHash, out RectInt window)
        {
            window = default;
            if (state.rotationChangedInLastUpdate)
                return ShadowClipmapLiveReason.LightRotating;
            if (!state.hasLight || !state.hasContent)
                return ShadowClipmapLiveReason.NotRendered;
            if (cascadeIndex < state.firstCachedLevel)
                return ShadowClipmapLiveReason.NotCached;
            if (cascadeIndex >= state.cascadeCount || cascadeResolution != state.cascadeResolution)
                return ShadowClipmapLiveReason.SettingsDiffer;
            if (viewContentHash != state.contentHash)
                return ShadowClipmapLiveReason.ContentMismatch;

            ShadowClipmapLevel level = state.GetLevel(cascadeIndex);
            if (!level.isValid)
                return ShadowClipmapLiveReason.NotRendered;
            if (level.geometry.texelSize != cascade.texelSize)
                return ShadowClipmapLiveReason.TexelSizeDiffers;

            Vector3 centre = ShadowClipmapMath.ToLightSpace(state.lightView, cascade.sphereCentre);
            window = ShadowClipmapMath.GetWindow(cascade.windowCentre, cascadeResolution);
            if (level.poolExhausted)
                return ShadowClipmapLiveReason.PoolExhausted;
            if (!level.Covers(window))
                return ShadowClipmapLiveReason.PagesMissing;
            ShadowClipmapDepthRange windowDepthRange = ShadowClipmapMath.GetWindowDepthRange(centre.z, cascade.sphereRadius, borderTexels * level.geometry.texelSize);
            return level.CoversDepthRange(window, windowDepthRange) ? ShadowClipmapLiveReason.None : ShadowClipmapLiveReason.OutsideDepthRange;
        }

        public static ShadowClipmapDepthRange GetWindowDepthRange(ShadowClipmapState state, int cascadeIndex, in ShadowClipmapCascade cascade, int borderTexels)
        {
            Vector3 centre = ShadowClipmapMath.ToLightSpace(state.lightView, cascade.sphereCentre);
            return ShadowClipmapMath.GetWindowDepthRange(centre.z, cascade.sphereRadius, borderTexels * state.GetLevel(cascadeIndex).geometry.texelSize);
        }

        public static void GetWindowMatrices(ShadowClipmapState state, int cascadeIndex, RectInt window, in ShadowClipmapDepthRange windowDepthRange, bool usesReversedZBuffer, out Matrix4x4 view, out Matrix4x4 projection, out Matrix4x4 worldToShadow)
        {
            ShadowClipmapLevel level = state.GetLevel(cascadeIndex);
            view = state.lightView;
            projection = ShadowClipmapMath.GetRegionProjection(window, level.geometry.texelSize, windowDepthRange);
            worldToShadow = ShadowClipmapMath.GetWorldToShadow(projection, view, usesReversedZBuffer);
        }
    }
}
