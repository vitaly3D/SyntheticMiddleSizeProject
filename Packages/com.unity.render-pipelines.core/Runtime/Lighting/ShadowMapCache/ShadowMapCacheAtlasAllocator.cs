using System;
using System.Collections.Generic;

namespace UnityEngine.Rendering
{
    internal sealed class ShadowMapCacheAtlasAllocator
    {
        static readonly Comparison<RectInt> s_LargestFirstThenLowestOrigin = CompareLargestFirstThenLowestOrigin;

        readonly List<RectInt> m_FreeBlocks = new();
        readonly List<RectInt> m_AllocatedBlocks = new();
        int m_AtlasSize;
        int m_MinBlockSize;
        long m_AllocatedTexels;

        public ShadowMapCacheAtlasAllocator(int atlasSize, int minBlockSize)
        {
            Reset(atlasSize, minBlockSize);
        }

        public int atlasSize => m_AtlasSize;
        public long allocatedTexels => m_AllocatedTexels;
        public int allocatedBlockCount => m_AllocatedBlocks.Count;

        public void Reset(int atlasSize, int minBlockSize)
        {
            m_AtlasSize = GetAtlasSize(atlasSize);
            m_MinBlockSize = Mathf.Max(1, Mathf.Min(Mathf.NextPowerOfTwo(minBlockSize), m_AtlasSize));
            m_FreeBlocks.Clear();
            m_AllocatedBlocks.Clear();
            m_AllocatedTexels = 0;
            if (m_AtlasSize > 0)
                m_FreeBlocks.Add(new RectInt(0, 0, m_AtlasSize, m_AtlasSize));
        }

        public static int GetAtlasSize(int requestedSize)
        {
            return Mathf.IsPowerOfTwo(requestedSize) ? requestedSize : Mathf.NextPowerOfTwo(requestedSize);
        }

        public static int GetBlockSize(int resolution, int minBlockSize)
        {
            return Mathf.Max(Mathf.NextPowerOfTwo(Mathf.Max(resolution, 1)), Mathf.NextPowerOfTwo(Mathf.Max(minBlockSize, 1)));
        }

        public static int GetResolutionWithinBudget(int resolution, int sliceCount, long budgetTexels, int minBlockSize)
        {
            int fittedResolution = Mathf.Max(resolution, 1);
            while (fittedResolution > minBlockSize)
            {
                long blockSize = GetBlockSize(fittedResolution, minBlockSize);
                if (blockSize * blockSize * sliceCount <= budgetTexels)
                    break;
                fittedResolution /= 2;
            }
            return fittedResolution;
        }

        public bool TryAllocate(int resolution, out RectInt block)
        {
            block = default;
            int blockSize = GetBlockSize(resolution, m_MinBlockSize);
            if (blockSize > m_AtlasSize)
                return false;

            int candidate = FindSmallestFreeBlockAtLeast(blockSize);
            if (candidate < 0)
                return false;

            RectInt current = m_FreeBlocks[candidate];
            m_FreeBlocks.RemoveAt(candidate);

            while (current.width > blockSize)
            {
                int half = current.width / 2;
                m_FreeBlocks.Add(GetQuadrant(current.x, current.y, half, 0));
                m_FreeBlocks.Add(GetQuadrant(current.x, current.y, half, 1));
                m_FreeBlocks.Add(GetQuadrant(current.x, current.y, half, 2));
                current = GetQuadrant(current.x, current.y, half, 3);
            }

            m_AllocatedBlocks.Add(current);
            m_AllocatedTexels += (long)current.width * current.height;
            block = current;
            return true;
        }

        public bool Free(RectInt block)
        {
            int index = m_AllocatedBlocks.IndexOf(block);
            if (index < 0)
                return false;

            m_AllocatedBlocks.RemoveAt(index);
            m_AllocatedTexels -= (long)block.width * block.height;

            RectInt current = block;
            while (current.width < m_AtlasSize)
            {
                int parentSize = current.width * 2;
                int parentX = current.x / parentSize * parentSize;
                int parentY = current.y / parentSize * parentSize;
                if (!AreSiblingsFree(parentX, parentY, current))
                    break;

                RemoveSiblings(parentX, parentY, current);
                current = new RectInt(parentX, parentY, parentSize, parentSize);
            }

            m_FreeBlocks.Add(current);
            return true;
        }

        public void GetFreeBlocks(List<RectInt> result)
        {
            result.Clear();
            result.AddRange(m_FreeBlocks);
            result.Sort(s_LargestFirstThenLowestOrigin);
        }

        public bool IsAllocated(RectInt block) => m_AllocatedBlocks.Contains(block);

        int FindSmallestFreeBlockAtLeast(int blockSize)
        {
            int best = -1;
            for (int i = 0; i < m_FreeBlocks.Count; ++i)
            {
                RectInt freeBlock = m_FreeBlocks[i];
                if (freeBlock.width < blockSize)
                    continue;

                if (best < 0)
                {
                    best = i;
                    continue;
                }

                RectInt bestBlock = m_FreeBlocks[best];
                if (freeBlock.width < bestBlock.width
                    || (freeBlock.width == bestBlock.width && CompareHighestOrigin(freeBlock, bestBlock) < 0))
                    best = i;
            }
            return best;
        }

        static RectInt GetQuadrant(int parentX, int parentY, int size, int quadrant)
        {
            return new RectInt(parentX + (quadrant & 1) * size, parentY + (quadrant >> 1) * size, size, size);
        }

        bool AreSiblingsFree(int parentX, int parentY, RectInt child)
        {
            for (int quadrant = 0; quadrant < 4; ++quadrant)
            {
                RectInt sibling = GetQuadrant(parentX, parentY, child.width, quadrant);
                if (!sibling.Equals(child) && !m_FreeBlocks.Contains(sibling))
                    return false;
            }
            return true;
        }

        void RemoveSiblings(int parentX, int parentY, RectInt child)
        {
            for (int quadrant = 0; quadrant < 4; ++quadrant)
            {
                RectInt sibling = GetQuadrant(parentX, parentY, child.width, quadrant);
                if (!sibling.Equals(child))
                    m_FreeBlocks.Remove(sibling);
            }
        }

        static int CompareHighestOrigin(RectInt a, RectInt b)
        {
            if (a.y != b.y)
                return b.y.CompareTo(a.y);
            return b.x.CompareTo(a.x);
        }

        static int CompareLargestFirstThenLowestOrigin(RectInt a, RectInt b)
        {
            if (a.width != b.width)
                return b.width.CompareTo(a.width);
            if (a.y != b.y)
                return a.y.CompareTo(b.y);
            return a.x.CompareTo(b.x);
        }
    }
}
