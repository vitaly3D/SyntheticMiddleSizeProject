using System;
using System.Collections.Generic;

namespace UnityEngine.Rendering
{
    internal sealed class ShadowClipmapLevel
    {
        const int k_NoSlot = -1;

        readonly int m_Index;
        readonly ShadowClipmapPagePool m_Pool;
        Vector2Int[] m_SlotPage = Array.Empty<Vector2Int>();
        bool[] m_SlotValid = Array.Empty<bool>();
        bool[] m_SlotStale = Array.Empty<bool>();
        int[] m_PoolSlot = Array.Empty<int>();
        bool[] m_Visited = Array.Empty<bool>();

        internal ShadowClipmapLevel(int index, ShadowClipmapPagePool pool)
        {
            m_Index = index;
            m_Pool = pool;
        }

        public ShadowClipmapLevelGeometry geometry { get; private set; }
        public Vector2Int originPage { get; internal set; }
        public bool hasOrigin { get; internal set; }
        public uint storeGeneration { get; private set; }
        public int validPageCount { get; private set; }
        public int stalePageCount { get; private set; }
        public ShadowClipmapInvalidation pendingInvalidation { get; internal set; }
        public RectInt windowPages { get; internal set; }
        public ShadowClipmapDepthRange windowDepthRange { get; internal set; }
        public ShadowClipmapDepthRange ownerDepthRange { get; internal set; }
        public bool poolExhausted { get; internal set; }

        public bool isValid => geometry.isValid;
        public RectInt virtualTexels => ShadowClipmapMath.GetLevelTexels(originPage, geometry);
        public RectInt ringPages => new RectInt(originPage.x, originPage.y, geometry.pagesPerSide, geometry.pagesPerSide);

        internal void Reset(in ShadowClipmapLevelGeometry newGeometry, ShadowClipmapInvalidation reason)
        {
            ReleasePoolSlots();
            geometry = newGeometry;
            int slotCount = newGeometry.pagesPerSide * newGeometry.pagesPerSide;
            if (m_SlotPage.Length != slotCount)
            {
                m_SlotPage = new Vector2Int[slotCount];
                m_SlotValid = new bool[slotCount];
                m_SlotStale = new bool[slotCount];
                m_PoolSlot = new int[slotCount];
                m_Visited = new bool[slotCount];
                Array.Fill(m_PoolSlot, k_NoSlot);
            }
            Invalidate(reason);
        }

        internal void Invalidate(ShadowClipmapInvalidation reason)
        {
            ReleasePoolSlots();
            Array.Clear(m_SlotValid, 0, m_SlotValid.Length);
            Array.Clear(m_SlotStale, 0, m_SlotStale.Length);
            validPageCount = 0;
            stalePageCount = 0;
            pendingInvalidation |= reason;
        }

        void ReleasePoolSlots()
        {
            for (int slot = 0; slot < m_PoolSlot.Length; ++slot)
            {
                if (m_PoolSlot[slot] == k_NoSlot)
                    continue;
                m_Pool.Free(m_PoolSlot[slot]);
                m_PoolSlot[slot] = k_NoSlot;
            }
        }

        internal void Clear()
        {
            geometry = default;
            hasOrigin = false;
            originPage = default;
            storeGeneration = 0;
            windowPages = default;
            windowDepthRange = default;
            ownerDepthRange = default;
            poolExhausted = false;
            pendingInvalidation = ShadowClipmapInvalidation.FirstUse;
            Invalidate(ShadowClipmapInvalidation.None);
        }

        internal void SetStoreGeneration(uint generation)
        {
            if (generation == storeGeneration)
                return;
            storeGeneration = generation;
            Invalidate(ShadowClipmapInvalidation.StoreLost);
        }

        int GetSlot(Vector2Int virtualPage)
        {
            int pagesPerSide = geometry.pagesPerSide;
            return ShadowClipmapMath.Wrap(virtualPage.y, pagesPerSide) * pagesPerSide + ShadowClipmapMath.Wrap(virtualPage.x, pagesPerSide);
        }

        public bool ContainsPage(Vector2Int virtualPage)
        {
            int pagesPerSide = geometry.pagesPerSide;
            return virtualPage.x >= originPage.x && virtualPage.x < originPage.x + pagesPerSide
                && virtualPage.y >= originPage.y && virtualPage.y < originPage.y + pagesPerSide;
        }

        public bool IsPageValid(Vector2Int virtualPage)
        {
            if (!isValid || !hasOrigin || !ContainsPage(virtualPage))
                return false;
            int slot = GetSlot(virtualPage);
            return m_SlotValid[slot] && m_SlotPage[slot] == virtualPage;
        }

        public bool IsPageStale(Vector2Int virtualPage)
        {
            return IsPageValid(virtualPage) && m_SlotStale[GetSlot(virtualPage)];
        }

        public bool IsPageFresh(Vector2Int virtualPage)
        {
            return IsPageValid(virtualPage) && !m_SlotStale[GetSlot(virtualPage)];
        }

        internal int MarkStale()
        {
            int marked = 0;
            for (int slot = 0; slot < m_SlotValid.Length; ++slot)
            {
                if (!m_SlotValid[slot] || m_SlotStale[slot])
                    continue;
                m_SlotStale[slot] = true;
                ++marked;
            }
            stalePageCount += marked;
            return marked;
        }

        void ClearStale(int slot)
        {
            if (!m_SlotStale[slot])
                return;
            m_SlotStale[slot] = false;
            --stalePageCount;
        }

        public int GetPoolSlot(Vector2Int virtualPage)
        {
            if (!isValid || !hasOrigin || !ContainsPage(virtualPage))
                return k_NoSlot;
            int slot = GetSlot(virtualPage);
            return m_SlotPage[slot] == virtualPage ? m_PoolSlot[slot] : k_NoSlot;
        }

        public bool Covers(RectInt virtualTexels)
        {
            if (!isValid || !hasOrigin)
                return false;
            RectInt pages = ShadowClipmapMath.GetPageRange(virtualTexels, geometry.pageResolution);
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    if (!IsPageValid(new Vector2Int(x, y)))
                        return false;
                }
            }
            return true;
        }

        internal void MarkRendered(RectInt virtualTexels, in ShadowClipmapDepthRange pageDepthRange = default, bool exactDepthRange = true)
        {
            int pageResolution = geometry.pageResolution;
            int xMin = ShadowClipmapMath.FloorDiv(virtualTexels.xMin + pageResolution - 1, pageResolution);
            int yMin = ShadowClipmapMath.FloorDiv(virtualTexels.yMin + pageResolution - 1, pageResolution);
            int xMax = ShadowClipmapMath.FloorDiv(virtualTexels.xMax, pageResolution);
            int yMax = ShadowClipmapMath.FloorDiv(virtualTexels.yMax, pageResolution);
            for (int y = yMin; y < yMax; ++y)
            {
                for (int x = xMin; x < xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    if (!ContainsPage(page))
                        continue;
                    int slot = GetSlot(page);
                    if (m_PoolSlot[slot] == k_NoSlot || m_SlotPage[slot] != page || (m_SlotValid[slot] && !m_SlotStale[slot]))
                        continue;
                    m_Pool.SetDepthRange(m_PoolSlot[slot], pageDepthRange, exactDepthRange);
                    if (m_SlotStale[slot])
                    {
                        ClearStale(slot);
                        continue;
                    }
                    m_SlotValid[slot] = true;
                    ++validPageCount;
                }
            }
            if (validPageCount == m_SlotValid.Length)
                pendingInvalidation = ShadowClipmapInvalidation.None;
        }

        internal void Scroll(Vector2Int newOriginPage)
        {
            if (hasOrigin && newOriginPage == originPage)
                return;
            originPage = newOriginPage;
            hasOrigin = true;
            int count = 0;
            for (int slot = 0; slot < m_PoolSlot.Length; ++slot)
            {
                if (m_PoolSlot[slot] != k_NoSlot && !ContainsPage(m_SlotPage[slot]))
                {
                    m_Pool.Free(m_PoolSlot[slot]);
                    m_PoolSlot[slot] = k_NoSlot;
                    m_SlotValid[slot] = false;
                    ClearStale(slot);
                }
                if (m_SlotValid[slot])
                    ++count;
            }
            validPageCount = count;
        }

        internal void TouchWindow(int epoch)
        {
            RectInt window = ClipToRing(windowPages);
            for (int y = window.yMin; y < window.yMax; ++y)
            {
                for (int x = window.xMin; x < window.xMax; ++x)
                {
                    int poolSlot = GetPoolSlot(new Vector2Int(x, y));
                    if (poolSlot != k_NoSlot)
                        m_Pool.Touch(poolSlot, epoch);
                }
            }
        }

        internal int InvalidatePages(RectInt virtualPages, ShadowClipmapInvalidation reason)
        {
            if (!isValid || !hasOrigin)
                return 0;
            RectInt pages = ClipToRing(virtualPages);
            int invalidated = 0;
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    int slot = GetSlot(page);
                    if (!m_SlotValid[slot] || m_SlotPage[slot] != page)
                        continue;
                    m_SlotValid[slot] = false;
                    ClearStale(slot);
                    --validPageCount;
                    ++invalidated;
                }
            }
            if (invalidated > 0)
                pendingInvalidation |= reason;
            return invalidated;
        }

        public bool CoversDepthRange(RectInt virtualTexels, in ShadowClipmapDepthRange depthRange)
        {
            RectInt pages = ShadowClipmapMath.GetPageRange(virtualTexels, geometry.pageResolution);
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    int poolSlot = GetPoolSlot(new Vector2Int(x, y));
                    if (poolSlot != k_NoSlot && !m_Pool.CoversDepthRange(poolSlot, depthRange))
                        return false;
                }
            }
            return true;
        }

        internal void InvalidateWindowPagesOutside(in ShadowClipmapDepthRange depthRange)
        {
            RectInt window = ClipToRing(windowPages);
            for (int y = window.yMin; y < window.yMax; ++y)
            {
                for (int x = window.xMin; x < window.xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    int slot = GetSlot(page);
                    if (!m_SlotValid[slot] || m_SlotPage[slot] != page || m_Pool.CoversDepthRange(m_PoolSlot[slot], depthRange))
                        continue;
                    m_SlotValid[slot] = false;
                    ClearStale(slot);
                    --validPageCount;
                    pendingInvalidation |= ShadowClipmapInvalidation.DepthRangeChanged;
                }
            }
        }

        internal void ReleasePage(Vector2Int virtualPage)
        {
            if (!ContainsPage(virtualPage))
                return;
            int slot = GetSlot(virtualPage);
            if (m_SlotPage[slot] != virtualPage || m_PoolSlot[slot] == k_NoSlot)
                return;
            if (m_SlotValid[slot])
                --validPageCount;
            m_SlotValid[slot] = false;
            ClearStale(slot);
            m_PoolSlot[slot] = k_NoSlot;
        }

        internal RectInt ClipToRing(RectInt pages)
        {
            RectInt ring = ringPages;
            int xMin = Mathf.Max(pages.xMin, ring.xMin);
            int yMin = Mathf.Max(pages.yMin, ring.yMin);
            int xMax = Mathf.Min(pages.xMax, ring.xMax);
            int yMax = Mathf.Min(pages.yMax, ring.yMax);
            return xMax > xMin && yMax > yMin ? new RectInt(xMin, yMin, xMax - xMin, yMax - yMin) : default;
        }

        internal void BeginCollect()
        {
            Array.Clear(m_Visited, 0, m_Visited.Length);
            poolExhausted = false;
        }

        bool IsMissing(int x, int y)
        {
            var page = new Vector2Int(x, y);
            return !m_Visited[GetSlot(page)] && !IsPageValid(page);
        }

        bool IsUnvisitedStale(int x, int y)
        {
            var page = new Vector2Int(x, y);
            return !m_Visited[GetSlot(page)] && IsPageStale(page);
        }

        bool NeedsRender(int x, int y, bool stale) => stale ? IsUnvisitedStale(x, y) : IsMissing(x, y);

        internal int CountPagesNeedingSlots(RectInt pages)
        {
            pages = ClipToRing(pages);
            int count = 0;
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    if (IsMissing(x, y) && GetPoolSlot(new Vector2Int(x, y)) == k_NoSlot)
                        ++count;
                }
            }
            return count;
        }

        internal void CoverMissing(RectInt area, int maxRegionPages, List<RectInt> rects)
        {
            Cover(area, maxRegionPages, rects, false);
        }

        internal void CoverStale(RectInt area, int maxRegionPages, List<RectInt> rects)
        {
            Cover(area, maxRegionPages, rects, true);
        }

        void Cover(RectInt area, int maxRegionPages, List<RectInt> rects, bool stale)
        {
            area = ClipToRing(area);
            for (int y = area.yMin; y < area.yMax; ++y)
            {
                for (int x = area.xMin; x < area.xMax; ++x)
                {
                    if (!NeedsRender(x, y, stale))
                        continue;

                    int width = 1;
                    while (x + width < area.xMax && width < maxRegionPages && NeedsRender(x + width, y, stale))
                        ++width;

                    int height = 1;
                    while (y + height < area.yMax && (height + 1) * width <= maxRegionPages && IsRowNeedingRender(x, y + height, width, stale))
                        ++height;

                    for (int row = y; row < y + height; ++row)
                    {
                        for (int column = x; column < x + width; ++column)
                            m_Visited[GetSlot(new Vector2Int(column, row))] = true;
                    }
                    rects.Add(new RectInt(x, y, width, height));
                }
            }
        }

        bool IsRowNeedingRender(int x, int y, int width, bool stale)
        {
            for (int column = x; column < x + width; ++column)
            {
                if (!NeedsRender(column, y, stale))
                    return false;
            }
            return true;
        }

        internal bool Reserve(RectInt pages, int epoch, bool forWindow)
        {
            for (int y = pages.yMin; y < pages.yMax; ++y)
            {
                for (int x = pages.xMin; x < pages.xMax; ++x)
                {
                    var page = new Vector2Int(x, y);
                    int poolSlot = GetPoolSlot(page);
                    if (poolSlot != k_NoSlot)
                    {
                        if (forWindow)
                            m_Pool.Touch(poolSlot, epoch);
                        continue;
                    }
                    poolSlot = forWindow ? m_Pool.Allocate(m_Index, page, epoch) : m_Pool.AllocateUnused(m_Index, page, epoch);
                    if (poolSlot == k_NoSlot)
                        return false;
                    int slot = GetSlot(page);
                    m_SlotPage[slot] = page;
                    m_PoolSlot[slot] = poolSlot;
                    m_SlotValid[slot] = false;
                }
            }
            return true;
        }

        internal ShadowClipmapRegion ToRegion(RectInt pages)
        {
            int pageResolution = geometry.pageResolution;
            return new ShadowClipmapRegion
            {
                level = m_Index,
                virtualTexels = new RectInt(pages.x * pageResolution, pages.y * pageResolution, pages.width * pageResolution, pages.height * pageResolution),
            };
        }
    }

    internal sealed class ShadowClipmapState
    {
        public const int k_MaxLevels = 4;

        readonly ShadowClipmapLevel[] m_Levels = new ShadowClipmapLevel[k_MaxLevels];

        public ShadowClipmapState()
        {
            for (int i = 0; i < k_MaxLevels; ++i)
            {
                m_Levels[i] = new ShadowClipmapLevel(i, pagePool);
                m_Levels[i].Clear();
            }
        }

        internal readonly List<RectInt> m_RectScratch = new(64);

        public ShadowClipmapPagePool pagePool { get; } = new();
        public int poolBudgetPages { get; internal set; }
        public int maxPoolSlotsPerSide { get; internal set; } = int.MaxValue;
        public int maxRegionPages { get; internal set; } = int.MaxValue;
        public int epoch { get; internal set; }
        public EntityId lightId { get; internal set; }
        public bool hasLight { get; internal set; }
        public Quaternion rotation { get; internal set; }
        public Matrix4x4 lightView { get; internal set; }
        public int cascadeCount { get; internal set; }
        public int cascadeResolution { get; internal set; }
        public int pageResolution { get; internal set; }
        public int firstCachedLevel { get; internal set; }
        public Hash128 casterHash { get; internal set; }
        public uint requestCount { get; internal set; }
        internal readonly uint[] m_LevelRequestCounts = new uint[k_MaxLevels];
        public ShadowClipmapRefreshMode refreshMode { get; internal set; }
        public int refreshPagesPerFrame { get; internal set; }
        public uint appliedBoundsRequestCount { get; internal set; }
        public int boundsInvalidatedPages { get; internal set; }
        public bool rotationChangedInLastUpdate { get; internal set; }
        public Hash128 contentHash { get; internal set; }
        public bool hasContent { get; internal set; }
        public bool hasOwner { get; internal set; }
        public EntityId ownerViewId { get; internal set; }
        public bool ownerRendersToTexture { get; internal set; }
        public int ownerLastFrame { get; internal set; }

        public ShadowClipmapLevel GetLevel(int index) => m_Levels[index];

        internal bool EnsureFreeSlots(int needed)
        {
            ShadowClipmapPagePool pool = pagePool;
            if (pool.freeCount >= needed)
                return true;
            if (pool.freeCount + pool.CountEvictable(epoch) < needed)
                return false;
            while (pool.freeCount < needed)
            {
                int slot = pool.FindEvictable(epoch);
                m_Levels[pool.GetSlotLevel(slot)].ReleasePage(pool.GetSlotPage(slot));
                pool.Free(slot);
                ++pool.evictions;
            }
            return true;
        }

        internal void InvalidateLevels(ShadowClipmapInvalidation reason)
        {
            for (int i = 0; i < k_MaxLevels; ++i)
                m_Levels[i].Invalidate(reason);
            hasContent = false;
        }

        internal void Clear()
        {
            ClearLight();
            hasOwner = false;
            ownerViewId = default;
            ownerRendersToTexture = false;
            ownerLastFrame = 0;
        }

        internal void ClearLight()
        {
            hasLight = false;
            lightId = default;
            rotation = default;
            lightView = default;
            cascadeCount = 0;
            cascadeResolution = 0;
            pageResolution = 0;
            firstCachedLevel = 0;
            casterHash = default;
            requestCount = 0;
            Array.Clear(m_LevelRequestCounts, 0, m_LevelRequestCounts.Length);
            refreshMode = ShadowClipmapRefreshMode.Immediate;
            refreshPagesPerFrame = 0;
            appliedBoundsRequestCount = 0;
            boundsInvalidatedPages = 0;
            rotationChangedInLastUpdate = false;
            contentHash = default;
            hasContent = false;
            for (int i = 0; i < k_MaxLevels; ++i)
                m_Levels[i].Clear();
        }
    }
}
