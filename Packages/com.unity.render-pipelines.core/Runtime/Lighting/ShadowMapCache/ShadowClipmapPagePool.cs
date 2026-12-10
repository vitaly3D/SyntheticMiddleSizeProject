using System;

namespace UnityEngine.Rendering
{
    internal sealed class ShadowClipmapPagePool
    {
        const int k_None = -1;

        int[] m_SlotLevel = Array.Empty<int>();
        Vector2Int[] m_SlotPage = Array.Empty<Vector2Int>();
        int[] m_SlotLastUsed = Array.Empty<int>();
        int[] m_Older = Array.Empty<int>();
        int[] m_Newer = Array.Empty<int>();
        int[] m_FreeSlots = Array.Empty<int>();
        ShadowClipmapDepthRange[] m_SlotDepthRange = Array.Empty<ShadowClipmapDepthRange>();
        bool[] m_SlotDepthExact = Array.Empty<bool>();
        int m_Oldest = k_None;
        int m_Newest = k_None;

        public int slotsPerSide { get; private set; }
        public int capacity => slotsPerSide * slotsPerSide;
        public int freeCount { get; private set; }
        public int residentCount => capacity - freeCount;
        public int evictions { get; internal set; }
        public bool clamped { get; internal set; }

        internal void Resize(int newSlotsPerSide)
        {
            slotsPerSide = Mathf.Max(0, newSlotsPerSide);
            int count = capacity;
            if (m_SlotLevel.Length != count)
            {
                m_SlotLevel = new int[count];
                m_SlotPage = new Vector2Int[count];
                m_SlotLastUsed = new int[count];
                m_Older = new int[count];
                m_Newer = new int[count];
                m_FreeSlots = new int[count];
                m_SlotDepthRange = new ShadowClipmapDepthRange[count];
                m_SlotDepthExact = new bool[count];
            }
            Clear();
        }

        internal void Clear()
        {
            m_Oldest = k_None;
            m_Newest = k_None;
            int count = capacity;
            freeCount = count;
            for (int slot = 0; slot < count; ++slot)
            {
                m_SlotLevel[slot] = k_None;
                m_FreeSlots[slot] = count - 1 - slot;
            }
        }

        internal int Allocate(int level, Vector2Int page, int epoch)
        {
            int slot = TakeFreeSlot(level, page, epoch);
            if (slot != k_None)
                LinkNewest(slot);
            return slot;
        }

        internal int AllocateUnused(int level, Vector2Int page, int epoch)
        {
            int slot = TakeFreeSlot(level, page, epoch - 1);
            if (slot != k_None)
                LinkOldest(slot);
            return slot;
        }

        int TakeFreeSlot(int level, Vector2Int page, int lastUsed)
        {
            if (freeCount == 0)
                return k_None;
            int slot = m_FreeSlots[--freeCount];
            m_SlotLevel[slot] = level;
            m_SlotPage[slot] = page;
            m_SlotLastUsed[slot] = lastUsed;
            m_SlotDepthRange[slot] = default;
            m_SlotDepthExact[slot] = false;
            return slot;
        }

        internal void Free(int slot)
        {
            if (m_SlotLevel[slot] == k_None)
                return;
            Unlink(slot);
            m_SlotLevel[slot] = k_None;
            m_FreeSlots[freeCount++] = slot;
        }

        internal void Touch(int slot, int epoch)
        {
            if (m_SlotLevel[slot] == k_None || (m_SlotLastUsed[slot] == epoch && slot == m_Newest))
                return;
            m_SlotLastUsed[slot] = epoch;
            Unlink(slot);
            LinkNewest(slot);
        }

        internal int FindEvictable(int epoch)
        {
            for (int slot = m_Oldest; slot != k_None; slot = m_Newer[slot])
            {
                if (m_SlotLastUsed[slot] < epoch)
                    return slot;
            }
            return k_None;
        }

        internal int CountEvictable(int epoch)
        {
            int count = 0;
            for (int slot = m_Oldest; slot != k_None; slot = m_Newer[slot])
            {
                if (m_SlotLastUsed[slot] < epoch)
                    ++count;
            }
            return count;
        }

        public int GetSlotLevel(int slot) => m_SlotLevel[slot];

        public ShadowClipmapDepthRange GetDepthRange(int slot) => m_SlotDepthRange[slot];

        public bool CoversDepthRange(int slot, in ShadowClipmapDepthRange windowDepthRange)
        {
            return m_SlotDepthExact[slot] || m_SlotDepthRange[slot].Contains(windowDepthRange.near, windowDepthRange.far);
        }

        internal void SetDepthRange(int slot, in ShadowClipmapDepthRange depthRange, bool exact)
        {
            m_SlotDepthRange[slot] = depthRange;
            m_SlotDepthExact[slot] = exact;
        }

        public Vector2Int GetSlotPage(int slot) => m_SlotPage[slot];

        public Vector2Int GetSlotTexel(int slot, int pageResolution) => new Vector2Int(slot % slotsPerSide * pageResolution, slot / slotsPerSide * pageResolution);

        void LinkNewest(int slot)
        {
            m_Older[slot] = m_Newest;
            m_Newer[slot] = k_None;
            if (m_Newest != k_None)
                m_Newer[m_Newest] = slot;
            else
                m_Oldest = slot;
            m_Newest = slot;
        }

        void LinkOldest(int slot)
        {
            m_Newer[slot] = m_Oldest;
            m_Older[slot] = k_None;
            if (m_Oldest != k_None)
                m_Older[m_Oldest] = slot;
            else
                m_Newest = slot;
            m_Oldest = slot;
        }

        void Unlink(int slot)
        {
            int older = m_Older[slot];
            int newer = m_Newer[slot];
            if (older != k_None)
                m_Newer[older] = newer;
            else
                m_Oldest = newer;
            if (newer != k_None)
                m_Older[newer] = older;
            else
                m_Newest = older;
        }
    }
}
