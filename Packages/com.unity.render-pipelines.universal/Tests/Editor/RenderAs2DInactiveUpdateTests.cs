using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace UnityEditor.Rendering.Universal.Tests
{
    // UUM-162465: PostLateUpdate.RenderAs2DUpdate kept processing the renderers under a Sort 3D as 2D Sorting Group
    // after its GameObject was deactivated. An inactive or disabled renderer's bounds are never up to date, so each bounds
    // query ran a full renderer update. For a SkinnedMeshRenderer that includes SkinnedMeshFinalizeUpdate, every frame.
    // RenderAs2D is internal, so the tests add it by reflection, the same way SortingGroupEditor2DURP sets it up.
    class RenderAs2DInactiveUpdateTests
    {
        const int k_SkinnedChildCount = 10;
        const int k_MeasuredPlayerLoopUpdates = 5;
        const int k_RecorderCapacity = 64;

        static readonly Type s_RenderAs2DType = Type.GetType("UnityEngine.RenderAs2D, UnityEngine.RenderAs2DModule");

        GameObject m_Root;
        Mesh m_Mesh;
        ProfilerRecorder m_RenderAs2DUpdate;
        ProfilerRecorder m_SkinnedMeshFinalizeUpdate;

        [SetUp]
        public void SetUp()
        {
            Assert.IsNotNull(s_RenderAs2DType, "UnityEngine.RenderAs2D was not found.");
            m_Mesh = CreateSkinnedMesh();
        }

        [TearDown]
        public void TearDown()
        {
            m_RenderAs2DUpdate.Dispose();
            m_SkinnedMeshFinalizeUpdate.Dispose();
            if (m_Root != null)
                Object.DestroyImmediate(m_Root);
            if (m_Mesh != null)
                Object.DestroyImmediate(m_Mesh);
        }

        static ProfilerRecorder StartRecorder(string markerName)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var handle in handles)
            {
                if (ProfilerRecorderHandle.GetDescription(handle).Name == markerName)
                    return new ProfilerRecorder(handle, k_RecorderCapacity, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
            }

            Assert.Fail($"Profiler marker '{markerName}' was not found.");
            return default;
        }

        // Each sample holds one frame, and its Count is the number of times the marker ran in that frame.
        static long CountCalls(ProfilerRecorder recorder)
        {
            long calls = 0;
            for (int i = 0; i < recorder.Count; i++)
                calls += recorder.GetSample(i).Count;
            return calls;
        }

        static Mesh CreateSkinnedMesh()
        {
            var weight = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            return new Mesh
            {
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { Vector3.zero, Vector3.right, Vector3.up },
                triangles = new[] { 0, 1, 2 },
                boneWeights = new[] { weight, weight, weight },
                bindposes = new[] { Matrix4x4.identity },
            };
        }

        static IEnumerator RunPlayerLoopUpdates(int count)
        {
            for (int i = 0; i < count; i++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                yield return null;
            }
        }

        SkinnedMeshRenderer AddSkinnedChild(string name, Vector3 localPosition)
        {
            var child = new GameObject(name);
            child.transform.SetParent(m_Root.transform, false);
            child.transform.localPosition = localPosition;
            var skinnedMeshRenderer = child.AddComponent<SkinnedMeshRenderer>();
            skinnedMeshRenderer.sharedMesh = m_Mesh;
            skinnedMeshRenderer.bones = new[] { child.transform };
            skinnedMeshRenderer.rootBone = child.transform;
            return skinnedMeshRenderer;
        }

        Renderer CreateSort3DAs2DGroup(int skinnedChildCount)
        {
            m_Root = new GameObject("Sort3DAs2DGroup");
            var sortingGroup = m_Root.AddComponent<SortingGroup>();
            using (var serializedObject = new SerializedObject(sortingGroup))
            {
                serializedObject.FindProperty("m_SortAtRoot").boolValue = true;
                serializedObject.FindProperty("m_Sort3DAs2D").boolValue = true;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }

            var renderAs2D = m_Root.AddComponent(s_RenderAs2DType);
            s_RenderAs2DType.GetMethod("Init", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(renderAs2D, new object[] { sortingGroup });

            for (int i = 0; i < skinnedChildCount; i++)
                AddSkinnedChild("Skinned" + i, Vector3.zero);

            return (Renderer)renderAs2D;
        }

        // Lets the group update once while everything is active, then hides the renderers with hide.
        // It then counts SkinnedMeshFinalizeUpdate calls over several player loop updates.
        IEnumerator AssertNoSkinnedMeshUpdatesAfter(Action hide, string hiddenState)
        {
            CreateSort3DAs2DGroup(k_SkinnedChildCount);

            EditorApplication.QueuePlayerLoopUpdate();
            yield return null;
            hide();
            EditorApplication.QueuePlayerLoopUpdate();
            yield return null;

            m_RenderAs2DUpdate = StartRecorder("PostLateUpdate.RenderAs2DUpdate");
            m_SkinnedMeshFinalizeUpdate = StartRecorder("SkinnedMeshFinalizeUpdate");

            var updates = RunPlayerLoopUpdates(k_MeasuredPlayerLoopUpdates);
            while (updates.MoveNext())
                yield return updates.Current;

            // The recorders collect a frame's samples when the frame ends.
            yield return null;

            long renderAs2DUpdates = CountCalls(m_RenderAs2DUpdate);
            long finalizeCalls = CountCalls(m_SkinnedMeshFinalizeUpdate);

            Assert.That(renderAs2DUpdates, Is.GreaterThan(0),
                "PostLateUpdate.RenderAs2DUpdate did not run, so the test measured nothing.");
            Assert.That(finalizeCalls, Is.Zero,
                $"PostLateUpdate.RenderAs2DUpdate ran {renderAs2DUpdates} times and SkinnedMeshFinalizeUpdate ran {finalizeCalls} times " +
                $"for {k_SkinnedChildCount} SkinnedMeshRenderers {hiddenState}. Renderers that are not drawn should not be updated.");
        }

        [UnityTest]
        public IEnumerator RenderAs2DUpdate_DoesNotUpdateRenderersOfInactiveSort3DAs2DGroup()
        {
            return AssertNoSkinnedMeshUpdatesAfter(
                () => m_Root.SetActive(false),
                "under an inactive Sort 3D as 2D Sorting Group");
        }

        [UnityTest]
        public IEnumerator RenderAs2DUpdate_DoesNotUpdateInactiveChildrenOfActiveSort3DAs2DGroup()
        {
            return AssertNoSkinnedMeshUpdatesAfter(
                () =>
                {
                    foreach (Transform child in m_Root.transform)
                        child.gameObject.SetActive(false);
                },
                "on inactive children of an active Sort 3D as 2D Sorting Group");
        }

        [UnityTest]
        public IEnumerator RenderAs2DUpdate_DoesNotUpdateDisabledRenderersOfActiveSort3DAs2DGroup()
        {
            return AssertNoSkinnedMeshUpdatesAfter(
                () =>
                {
                    foreach (var renderer in m_Root.GetComponentsInChildren<SkinnedMeshRenderer>())
                        renderer.enabled = false;
                },
                "that are disabled under an active Sort 3D as 2D Sorting Group");
        }

        // The fix must not skip renderers that are drawn. After the group is deactivated and activated again,
        // the RenderAs2D box covers the active, enabled child, and leaves out the disabled and the inactive ones.
        [UnityTest]
        public IEnumerator RenderAs2DBounds_AfterGroupIsReactivated_CoverOnlyActiveEnabledRenderers()
        {
            var renderAs2D = CreateSort3DAs2DGroup(0);
            var drawn = AddSkinnedChild("Drawn", new Vector3(10f, 0f, 0f));
            var disabled = AddSkinnedChild("Disabled", new Vector3(100f, 0f, 0f));
            var inactive = AddSkinnedChild("Inactive", new Vector3(-100f, 0f, 0f));
            disabled.enabled = false;
            inactive.gameObject.SetActive(false);

            var updates = RunPlayerLoopUpdates(2);
            while (updates.MoveNext())
                yield return updates.Current;

            m_Root.SetActive(false);
            updates = RunPlayerLoopUpdates(2);
            while (updates.MoveNext())
                yield return updates.Current;

            m_Root.SetActive(true);
            updates = RunPlayerLoopUpdates(3);
            while (updates.MoveNext())
                yield return updates.Current;

            Bounds drawnBounds = drawn.bounds;
            Bounds groupBounds = renderAs2D.bounds;

            Assert.That(drawnBounds.center.x, Is.GreaterThan(5f),
                $"The drawn child's bounds {drawnBounds} are not where the test put it, so the test checks nothing.");
            Assert.IsTrue(groupBounds.Contains(drawnBounds.center),
                $"The RenderAs2D bounds {groupBounds} do not cover the active, enabled child at {drawnBounds.center} after the group was activated again.");
            Assert.That(groupBounds.max.x, Is.LessThan(50f),
                $"The RenderAs2D bounds {groupBounds} cover the disabled child at x = 100.");
            Assert.That(groupBounds.min.x, Is.GreaterThan(-50f),
                $"The RenderAs2D bounds {groupBounds} cover the inactive child at x = -100.");
        }
    }
}
