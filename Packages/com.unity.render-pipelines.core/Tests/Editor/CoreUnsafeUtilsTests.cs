using NUnit.Framework;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;

namespace UnityEditor.Rendering.Tests
{
    unsafe class CoreUnsafeUtilsTests
    {
        public struct TestData : IEquatable<TestData>
        {
            public int intValue;
            public float floatValue;

            public bool Equals(TestData other)
            {
                return intValue == other.intValue && floatValue == other.floatValue;
            }

            public override bool Equals(object obj)
            {
                if (!(obj is TestData))
                    return false;
                return Equals((TestData)obj);
            }

            public override int GetHashCode()
            {
                fixed (float* fptr = &floatValue)
                    return intValue ^ *(int*)fptr;
            }
        }

        static object[][] s_CopyToList = new object[][]
        {
            new object[] { new List<TestData>
                           {
                               new TestData { floatValue = 2, intValue = 1 },
                               new TestData { floatValue = 3, intValue = 2 },
                               new TestData { floatValue = 4, intValue = 3 },
                               new TestData { floatValue = 5, intValue = 4 },
                               new TestData { floatValue = 6, intValue = 5 },
                           } }
        };

        [Test]
        [TestCaseSource("s_CopyToList")]
        public void CopyToList(List<TestData> datas)
        {
            var dest = stackalloc TestData[datas.Count];
            datas.CopyTo(dest, datas.Count);

            for (int i = 0; i < datas.Count; ++i)
                Assert.AreEqual(datas[i], dest[i]);
        }

        static object[][] s_CopyToArray = new object[][]
        {
            new object[] { new TestData[]
                           {
                               new TestData { floatValue = 2, intValue = 1 },
                               new TestData { floatValue = 3, intValue = 2 },
                               new TestData { floatValue = 4, intValue = 3 },
                               new TestData { floatValue = 5, intValue = 4 },
                               new TestData { floatValue = 6, intValue = 5 },
                           } }
        };

        [Test]
        [TestCaseSource("s_CopyToArray")]
        public void CopyToArray(TestData[] datas)
        {
            var dest = stackalloc TestData[datas.Length];
            datas.CopyTo(dest, datas.Length);

            for (int i = 0; i < datas.Length; ++i)
                Assert.AreEqual(datas[i], dest[i]);
        }

        static object[][] s_QuickSort = new object[][]
        {
            new object[] { new int[] { 0, 1 } },
            new object[] { new int[] { 1, 0 } },
            new object[] { new int[] { 0, 4, 2, 6, 3, 7, 1, 5 } }, // Test with unique set
            new object[] { new int[] { 0, 4, 2, 6, 4, 7, 1, 5 } }, // Test with non unique set
        };

        [Test]
        [TestCaseSource("s_QuickSort")]
        public void QuickSort(int[] values)
        {
            // We must perform a copy to avoid messing the test data directly
            var ptrValues = stackalloc int[values.Length];
            values.CopyTo(ptrValues, values.Length);

            CoreUnsafeUtils.QuickSort<int>(values.Length, ptrValues);

            for (int i = 0; i < values.Length - 1; ++i)
                Assert.LessOrEqual(ptrValues[i], ptrValues[i + 1]);
        }

        static object[][] s_QuickSortHash = new object[][]
        {
            new object[]
            {
                new Hash128[] { Hash128.Parse("78b27b84a9011b5403e836b9dfa51e33"), Hash128.Parse("c7417d322c083197631326bccf3f9ea0"), Hash128.Parse("dd27f0dc4ffe20b0f8ecc0e4fdf618fe") },
                new Hash128[] { Hash128.Parse("dd27f0dc4ffe20b0f8ecc0e4fdf618fe"), Hash128.Parse("c7417d322c083197631326bccf3f9ea0"), Hash128.Parse("78b27b84a9011b5403e836b9dfa51e33") },
            },
        };

        [Test]
        [Description("Regression test for UUM-164444: QuickSort should not StackOverflow on sorted input")]
        public void QuickSort_SortedInput_DoesNotStackOverflow()
        {
            const int k_Count = 20000;

            var sorted = new uint[k_Count];
            for (int i = 0; i < k_Count; i++)
                sorted[i] = (uint)i;

            CoreUnsafeUtils.QuickSort(sorted, 0, sorted.Length - 1);

            for (int i = 0; i < k_Count; i++)
                if (sorted[i] != (uint)i) Assert.Fail($"Element at index {i} expected {i} but was {sorted[i]}");
        }

        [Test]
        [Description("Regression test for UUM-164444: QuickSort should not StackOverflow on reverse-sorted input")]
        public void QuickSort_ReverseSortedInput_DoesNotStackOverflow()
        {
            const int k_Count = 20000;

            var reverseSorted = new uint[k_Count];
            for (int i = 0; i < k_Count; i++)
                reverseSorted[i] = (uint)(k_Count - i);

            Assert.DoesNotThrow(() => CoreUnsafeUtils.QuickSort(reverseSorted, 0, reverseSorted.Length - 1));

            for (int i = 0; i < k_Count; i++)
                Assert.AreEqual((uint)(i + 1), reverseSorted[i], $"Element at index {i} has wrong value");
        }

        [Test]
        [TestCaseSource("s_QuickSortHash")]
        public void QuickSortHash(Hash128[] l, Hash128[] r)
        {
            var lPtr = stackalloc Hash128[l.Length];
            var rPtr = stackalloc Hash128[r.Length];
            for (int i = 0; i < l.Length; ++i)
            {
                lPtr[i] = l[i];
                rPtr[i] = r[i];
            }

            CoreUnsafeUtils.QuickSort<Hash128>(l.Length, lPtr);
            CoreUnsafeUtils.QuickSort<Hash128>(r.Length, rPtr);

            for (int i = 0; i < l.Length - 1; ++i)
            {
                Assert.LessOrEqual(lPtr[i], lPtr[i + 1]);
                Assert.LessOrEqual(rPtr[i], rPtr[i + 1]);
            }

            for (int i = 0; i < l.Length; ++i)
            {
                Assert.AreEqual(lPtr[i], rPtr[i]);
            }
        }

        static object[][] s_UintSortData = new object[][]
        {
            new object[] { new uint[] { 0 } },
            new object[] { new uint[] { 0, 1, 20123, 29, 0xffffff } },
            new object[] { new uint[] { 0xff1235, 92, 22125, 67358, 92123, 7012, 1234, 10000 } }, // Test with unique set
        };

        [Test]
        [TestCaseSource("s_UintSortData")]
        public void InsertionSort(uint[] values)
        {
            var array = new NativeArray<uint>(values, Allocator.Temp);
            CoreUnsafeUtils.InsertionSort(array, array.Length);
            for (int i = 0; i < array.Length - 1; ++i)
                Assert.LessOrEqual(array[i], array[i + 1]);

            array.Dispose();
        }

        [Test]
        [TestCaseSource("s_UintSortData")]
        public void MergeSort(uint[] values)
        {
            NativeArray<uint> supportArray = new NativeArray<uint>();
            var array = new NativeArray<uint>(values, Allocator.Temp);
            CoreUnsafeUtils.MergeSort(array, array.Length, ref supportArray);
            for (int i = 0; i < array.Length - 1; ++i)
                Assert.LessOrEqual(array[i], array[i + 1]);

            array.Dispose();
            supportArray.Dispose();
        }

        [Test]
        [TestCaseSource("s_UintSortData")]
        public void RadixSort(uint[] values)
        {
            NativeArray<uint> supportArray = new NativeArray<uint>();
            var array = new NativeArray<uint>(values, Allocator.Temp);
            CoreUnsafeUtils.RadixSort(array, array.Length, ref supportArray);
            for (int i = 0; i < array.Length - 1; ++i)
                Assert.LessOrEqual(array[i], array[i + 1]);

            array.Dispose();
            supportArray.Dispose();
        }

        static object[][] s_PartialSortData = new object[][]
        {
            new object[] { new uint[] { 2, 8, 9, 2, 4, 0, 1, 0, 1, 0 } }
        };
        private enum SortAlgorithm
        {
            Insertion,
            Merge,
            Radix
        };

        [Test]
        [TestCaseSource("s_PartialSortData")]
        public void PartialSortInsertionMergeRadix(uint[] values)
        {
            NativeArray<uint> supportArray = new NativeArray<uint>();
            int sortCount = 5;

            foreach (var algorithmId in Enum.GetValues(typeof(SortAlgorithm)))
            {
                var algorithmValue = (SortAlgorithm)algorithmId;
                var array = new NativeArray<uint>(values, Allocator.Temp);
                if (algorithmValue == SortAlgorithm.Insertion)
                    CoreUnsafeUtils.InsertionSort(array, sortCount);
                else if (algorithmValue == SortAlgorithm.Merge)
                    CoreUnsafeUtils.MergeSort(array, sortCount, ref supportArray);
                else if (algorithmValue == SortAlgorithm.Radix)
                    CoreUnsafeUtils.RadixSort(array, sortCount, ref supportArray);

                for (int i = 0; i < sortCount - 1; ++i)
                    Assert.LessOrEqual(array[i], array[i + 1]);
                for (int i = sortCount; i < array.Length; ++i)
                    Assert.That(array[i] == 0 || array[i] == 1);
                array.Dispose();
            }

            supportArray.Dispose();
        }

        // UUM-163454: CompareHashes test cases
        // Format: old[], new[], expectedOps, expectedRemoveIndices[], expectedAddIndices[]
        static object[][] s_CompareHashesCases = new object[][]
        {
            // Control cases
            new object[] { "GivenIdenticalCollections_WhenCompared_ThenNoOperations",
                new[] { 1, 2, 3 }, new[] { 1, 2, 3 }, 0, new int[] { }, new int[] { } },
            new object[] { "GivenNewHashAtBeginning_WhenCompared_ThenAddsIndex0",
                new[] { 2, 3 }, new[] { 1, 2, 3 }, 1, new int[] { }, new[] { 0 } },

            // UUM-163454 bug cases: old hash smaller than next new hash
            new object[] { "GivenFirstOldHashMissing_WhenCompared_ThenRemovesOnlyIndex0",
                new[] { 1, 2, 3 }, new[] { 2, 3 }, 1, new[] { 0 }, new int[] { } },
            new object[] { "GivenOldHashReplacedByDifferentHash_WhenCompared_ThenRemovesAndAdds",
                new[] { 1, 3 }, new[] { 2, 3 }, 2, new[] { 0 }, new[] { 0 } },
            new object[] { "GivenMultipleOldHashesMissing_WhenCompared_ThenRemovesCorrectIndicesAndAdds",
                new[] { 1, 2, 3, 5 }, new[] { 3, 4, 5 }, 3, new[] { 0, 1 }, new[] { 1 } },

            // Additional edge cases
            new object[] { "GivenMiddleHashMissing_WhenCompared_ThenRemovesOnlyMiddleIndex",
                new[] { 1, 2, 3 }, new[] { 1, 3 }, 1, new[] { 1 }, new int[] { } },
            new object[] { "GivenMultipleNonConsecutiveRemoves_WhenCompared_ThenRemovesCorrectIndices",
                new[] { 1, 2, 3, 4, 5 }, new[] { 1, 3, 5 }, 2, new[] { 1, 3 }, new int[] { } },
            new object[] { "GivenCompletelyDifferentCollections_WhenCompared_ThenRemovesAllAndAddsAll",
                new[] { 1, 2, 3 }, new[] { 4, 5, 6 }, 6, new[] { 0, 1, 2 }, new[] { 0, 1, 2 } },
            new object[] { "GivenAllNewHashesBeforeOldHash_WhenCompared_ThenAddsAllThenRemoves",
                new[] { 4 }, new[] { 1, 2, 3 }, 4, new[] { 0 }, new[] { 0, 1, 2 } },
        };

        static Hash128[] ToHashes(int[] values)
        {
            var result = new Hash128[values.Length];
            for (int i = 0; i < values.Length; i++)
                result[i] = new Hash128((uint)values[i], 0, 0, 0);
            return result;
        }

        static int[] Slice(int* ptr, int count)
        {
            var result = new int[count];
            for (int i = 0; i < count; i++)
                result[i] = ptr[i];
            return result;
        }

        [Test]
        [TestCaseSource(nameof(s_CompareHashesCases))]
        public void CompareHashes(string testName, int[] oldValues, int[] newValues, int expectedOps, int[] expectedRemove, int[] expectedAdd)
        {
            var oldHashes = ToHashes(oldValues);
            var newHashes = ToHashes(newValues);
            int capacity = Mathf.Max(oldValues.Length, newValues.Length);
            var add = stackalloc int[capacity];
            var remove = stackalloc int[capacity];

            fixed (Hash128* pOld = oldHashes)
            fixed (Hash128* pNew = newHashes)
            {
                int ops = CoreUnsafeUtils.CompareHashes(oldHashes.Length, pOld, newHashes.Length, pNew, add, remove, out int addCount, out int remCount);

                Assert.AreEqual(expectedOps, ops, $"{testName}: operations count mismatch");
                Assert.AreEqual(expectedRemove.Length, remCount, $"{testName}: remove count mismatch");
                Assert.AreEqual(expectedAdd.Length, addCount, $"{testName}: add count mismatch");
                Assert.AreEqual(expectedRemove, Slice(remove, remCount), $"{testName}: remove indices mismatch");
                Assert.AreEqual(expectedAdd, Slice(add, addCount), $"{testName}: add indices mismatch");
            }
        }
    }
}
