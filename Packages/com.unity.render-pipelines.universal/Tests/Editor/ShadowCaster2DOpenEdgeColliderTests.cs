using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    /// <summary>
    /// UUM-163355: a ShadowCaster2D whose casting source is an open EdgeCollider2D must build its shadow
    /// mesh without throwing.
    ///
    /// When the collider has no Renderer, the shadow mesh is filled. ShadowUtility.GenerateInteriorMesh used
    /// to copy one point per edge into the tessellator, so an open chain lost its last point and the
    /// tessellator threw IndexOutOfRangeException. Only closed rings have an inside, so open chains now get
    /// no fill. Closed outlines are still filled, even when their edges come out of order.
    /// </summary>
    [TestFixture]
    class ShadowCaster2DOpenEdgeColliderTests
    {
        // Each outline edge adds a hard-shadow quad (two triangles) and one soft-shadow triangle.
        const int k_OutlineIndicesPerEdge = ShadowUtility.k_VerticesPerTriangle * ShadowUtility.k_TrianglesPerEdge;

        const BindingFlags k_Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly Vector3[] k_SquareVertices =
        {
            new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
        };

        GameObject m_GameObject;
        string m_PreviousOverride;

        [SetUp]
        public void SetUp()
        {
            // The expected index counts are the Legacy generator's, so pin it whatever the project's format is.
            m_PreviousOverride = Shadow2DGeometry.globalGeneratorOverride;
            Shadow2DGeometry.globalGeneratorOverride = LegacyShadowGeometryGenerator.k_Id;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_GameObject != null)
                Object.DestroyImmediate(m_GameObject);
            Shadow2DGeometry.globalGeneratorOverride = m_PreviousOverride;
        }

        static void RequireTessellator()
        {
#if !USING_2DCOMMON
            Assert.Ignore("Needs com.unity.2d.common. Without its tessellator, no shadow mesh is filled.");
#endif
        }

        static NativeArray<int> Indices(ShadowMesh2D shadowMesh) =>
            (NativeArray<int>)typeof(ShadowMesh2D).GetField("m_NativeIndices", k_Private).GetValue(shadowMesh);

        static NativeArray<ShadowUtility.ShadowMeshVertex> Vertices(ShadowMesh2D shadowMesh) =>
            (NativeArray<ShadowUtility.ShadowMeshVertex>)typeof(ShadowMesh2D).GetField("m_NativeVertices", k_Private).GetValue(shadowMesh);

        // Each outline edge has exactly one soft-left fin vertex. Outline points and fill points have none.
        static int OutlineEdgeCount(ShadowMesh2D shadowMesh)
        {
            var vertices = Vertices(shadowMesh);
            int count = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                if ((int)vertices[i].tangent.x == (int)ShadowUtility.ProjectionType.ProjectionSoftLeft)
                    count++;
            }
            return count;
        }

#if USING_PHYSICS2D
        ShadowCaster2D CreateColliderCaster(Collider2D collider)
        {
            Physics2D.SyncTransforms();

            var caster = m_GameObject.AddComponent<ShadowCaster2D>();
            caster.shadowCastingSource = ShadowCaster2D.ShadowCastingSources.ShapeProvider;
            caster.shadowShape2DComponent = collider;
            caster.shadowShape2DProvider = new ShadowShape2DProvider_Collider2D();
            caster.m_ForceShadowMeshRebuild = true;
            caster.Update();
            return caster;
        }

        static void BuildShadowMesh(ShadowCaster2D caster, Collider2D collider)
        {
            var wholeView = new Bounds(Vector3.zero, new Vector3(100, 100, 1000));
            ShapeProviderUtility.CallOnBeforeRender(caster.shadowShape2DProvider, collider, caster.m_ShadowMesh, wholeView, null);
        }

        [Test]
        public void ColliderShadowCaster_OpenEdgeCollider_BuildsShadowMeshWithoutException([Values(2, 3, 4, 5, 6, 8)] int pointCount)
        {
            RequireTessellator();

            m_GameObject = new GameObject("UUM-163355 Open Edge Caster");

            // An open zig-zag. The GameObject has no Renderer, so the provider asks for a filled shadow mesh.
            var points = new Vector2[pointCount];
            for (int i = 0; i < pointCount; i++)
                points[i] = new Vector2(i, i % 2);
            var collider = m_GameObject.AddComponent<EdgeCollider2D>();
            collider.points = points;

            var caster = CreateColliderCaster(collider);
            Assert.DoesNotThrow(() => BuildShadowMesh(caster, collider),
                $"An open EdgeCollider2D with {pointCount} points must give a shadow mesh without an exception.");

            // An open chain has no inside, so the mesh holds only the outline of its N - 1 edges.
            Assert.AreEqual((pointCount - 1) * k_OutlineIndicesPerEdge, Indices(caster.m_ShadowMesh).Length,
                $"An open EdgeCollider2D with {pointCount} points must give an outline with no fill.");
        }

        [Test]
        public void ColliderShadowCaster_ClosedPolygonCollider_IsFilled()
        {
            RequireTessellator();

            m_GameObject = new GameObject("UUM-163355 Closed Polygon Caster");

            var collider = m_GameObject.AddComponent<PolygonCollider2D>();
            collider.points = new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1) };

            var caster = CreateColliderCaster(collider);
            BuildShadowMesh(caster, collider);

            int outlineEdges = OutlineEdgeCount(caster.m_ShadowMesh);
            Assert.That(outlineEdges, Is.GreaterThanOrEqualTo(3), "The closed polygon must give an outline.");
            Assert.That(Indices(caster.m_ShadowMesh).Length, Is.GreaterThan(outlineEdges * k_OutlineIndicesPerEdge),
                "A closed PolygonCollider2D with no Renderer must still get a fill.");
        }
#endif

        static int BuildLinesSquareIndexCount(int[] lineIndices, bool createInteriorGeometry)
        {
            var shadowMesh = new ShadowMesh2D();
            try
            {
                using var vertices = new NativeArray<Vector3>(k_SquareVertices, Allocator.Temp);
                using var indices = new NativeArray<int>(lineIndices, Allocator.Temp);
                shadowMesh.SetShape(vertices, indices, ShadowShape2D.OutlineTopology.Lines,
                    ShadowShape2D.WindingOrder.Clockwise, false, createInteriorGeometry, false);
                return Indices(shadowMesh).Length;
            }
            finally
            {
                shadowMesh.Clear();
                shadowMesh.DestroyMesh();
            }
        }

        // A closed square given as lines, with trimming off, is filled whether its edges come in order or not.
        [TestCase(new[] { 0, 1, 1, 2, 2, 3, 3, 0 }, TestName = "SetShapeLines_ClosedSquare_InOrderEdges_IsFilled")]
        [TestCase(new[] { 0, 1, 2, 3, 1, 2, 3, 0 }, TestName = "SetShapeLines_ClosedSquare_OutOfOrderEdges_IsFilled")]
        public void SetShapeLines_ClosedSquare_IsFilled(int[] lineIndices)
        {
            RequireTessellator();

            int outlineOnly = BuildLinesSquareIndexCount(lineIndices, false);
            int filled = 0;
            Assert.DoesNotThrow(() => filled = BuildLinesSquareIndexCount(lineIndices, true));

            Assert.That(outlineOnly, Is.GreaterThan(0), "The square must give an outline.");
            Assert.That(filled, Is.GreaterThan(outlineOnly), "The closed square must get a fill.");
        }
    }
}
