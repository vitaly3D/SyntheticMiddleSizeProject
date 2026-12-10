using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    /// <summary>
    /// UUM-163208: with the Enhanced (Unity.SoftShadow) generator, an open EdgeCollider2D path must cast a
    /// shadow that covers every point. The inputs mirror what ShadowShape2DProvider_Collider2D builds for
    /// an open edge: N points, N-1 line segments, one radius per point.
    /// </summary>
    /// <remarks>
    /// Also covers the input paths the fix touches: SetShapeDirect with several loops, several open paths
    /// through ShadowUtility.ClipEdges, ShadowShapeExpansion.AddShape when an open shape is followed
    /// by another shape or a pair with a radius, a path that ends on a copy of its first point, a
    /// small open path that ends near its first point, inputs with one index or an odd index count,
    /// and the Legacy interior fill of shape groups that hold open paths.
    /// </remarks>
    [TestFixture]
    class ShadowMesh2DOpenEdgeTests
    {
        string m_PreviousOverride;

        [SetUp]
        public void SetUp()
        {
            m_PreviousOverride = Shadow2DGeometry.globalGeneratorOverride;
            Shadow2DGeometry.globalGeneratorOverride = SoftShadowGeometryGenerator.k_Id;
        }

        [TearDown]
        public void TearDown()
        {
            Shadow2DGeometry.globalGeneratorOverride = m_PreviousOverride;
        }

        const BindingFlags k_Private = BindingFlags.Instance | BindingFlags.NonPublic;
        const float k_Epsilon = 1e-4f;

        static NativeArray<int> Indices(ShadowMesh2D shadowMesh) =>
            (NativeArray<int>)typeof(ShadowMesh2D).GetField("m_NativeIndices", k_Private).GetValue(shadowMesh);

        static int VertexCount(ShadowMesh2D shadowMesh) =>
            (int)typeof(ShadowMesh2D).GetField("m_CustomVertexCount", k_Private).GetValue(shadowMesh);

        static Bounds LocalBounds(ShadowMesh2D shadowMesh) =>
            (Bounds)typeof(ShadowMesh2D).GetField("m_LocalBounds", k_Private).GetValue(shadowMesh);

        static readonly object[] k_OpenEdges =
        {
            new object[] { "2 points", new[] { new Vector2(-1, 0), new Vector2(1, 0) } },
            new object[] { "3 points", new[] { new Vector2(-1, 0), new Vector2(0, 1), new Vector2(1, 0) } },
            new object[] { "4 points", new[] { new Vector2(-1, 0), new Vector2(-0.5f, 1), new Vector2(0.5f, 1), new Vector2(1, 0) } },
        };

        // ------------------------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------------------------

        static Vector3[] ToVector3(Vector2[] points)
        {
            var result = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++)
                result[i] = points[i];
            return result;
        }

        // Line indices for an open path over vertices [first, first + count).
        static void AppendOpenPath(List<int> indices, int first, int count)
        {
            for (int i = 0; i < count - 1; i++)
            {
                indices.Add(first + i);
                indices.Add(first + i + 1);
            }
        }

        // Line indices for a closed loop over vertices [first, first + count).
        static void AppendClosedLoop(List<int> indices, int first, int count)
        {
            for (int i = 0; i < count; i++)
            {
                indices.Add(first + i);
                indices.Add(first + (i + 1) % count);
            }
        }

        // The same inputs the Collider provider builds for an EdgeCollider2D: one radius per point.
        static void BuildWithRadii(ShadowMesh2D shadowMesh, Vector3[] vertices, int[] indices, bool createInteriorGeometry)
        {
            using var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp);
            using var nativeIndices = new NativeArray<int>(indices, Allocator.Temp);
            using var radii = new NativeArray<float>(vertices.Length, Allocator.Temp); // edgeRadius 0
            shadowMesh.SetShape(nativeVertices, nativeIndices, radii, Matrix4x4.identity,
                ShadowShape2D.WindingOrder.CounterClockwise, true, createInteriorGeometry);
        }

        static void Destroy(ShadowMesh2D shadowMesh)
        {
            shadowMesh.Clear();
            shadowMesh.DestroyMesh();
        }

        // Exact, unlike Vector2's and Vector3's == operators, which treat points closer than 1e-5 as
        // equal.
        static bool SamePosition(Vector2 a, Vector2 b) => a.x == b.x && a.y == b.y;

        // Outline edges as the preview draws them: triangle edges joining two Outline-role vertices at
        // different positions. Only the body quads have such edges (interior fill would too, but no
        // test that calls this builds a fill).
        static List<(Vector2 a, Vector2 b)> OutlineEdges(ShadowMesh2D shadowMesh)
        {
            Mesh mesh = shadowMesh.mesh;
            Vector3[] positions = mesh.vertices;
            Vector4[] tangents = mesh.tangents;
            int[] triangles = mesh.triangles;

            var edges = new List<(Vector2 a, Vector2 b)>();
            void Add(int a, int b)
            {
                if ((int)tangents[a].x != SoftShadowGeometryGenerator.k_RoleOutline ||
                    (int)tangents[b].x != SoftShadowGeometryGenerator.k_RoleOutline)
                    return;
                if (SamePosition(positions[a], positions[b]))
                    return;
                edges.Add(((Vector2)positions[a], (Vector2)positions[b]));
            }

            for (int i = 0; i < triangles.Length; i += 3)
            {
                Add(triangles[i], triangles[i + 1]);
                Add(triangles[i + 1], triangles[i + 2]);
                Add(triangles[i + 2], triangles[i]);
            }
            return edges;
        }

        static List<Vector2> OutlinePoints(ShadowMesh2D shadowMesh)
        {
            Mesh mesh = shadowMesh.mesh;
            Vector3[] positions = mesh.vertices;
            Vector4[] tangents = mesh.tangents;
            var points = new List<Vector2>();
            for (int i = 0; i < positions.Length; i++)
            {
                if ((int)tangents[i].x == SoftShadowGeometryGenerator.k_RoleOutline)
                    points.Add(positions[i]);
            }
            return points;
        }

        static bool Near(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < k_Epsilon * k_Epsilon;

        static bool OnSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Near(p, a + t * ab);
        }

        static void AssertBuilt(ShadowMesh2D shadowMesh, string name)
        {
            Assert.IsTrue(Indices(shadowMesh).IsCreated && Indices(shadowMesh).Length > 0,
                $"{name}: produced no shadow geometry; the caster was cleared.");

            var indices = Indices(shadowMesh);
            int vertexCount = VertexCount(shadowMesh);
            for (int i = 0; i < indices.Length; i++)
            {
                Assert.That(indices[i] >= 0 && indices[i] < vertexCount,
                    $"{name}: index buffer element #{i} (value {indices[i]}) is out of bounds; mesh only has {vertexCount} vertices.");
            }
        }

        static void AssertBoundsHoldEveryPoint(ShadowMesh2D shadowMesh, Vector3[] points, string name)
        {
            var bounds = LocalBounds(shadowMesh);
            foreach (var p in points)
            {
                Assert.IsTrue(p.x >= bounds.min.x - k_Epsilon && p.x <= bounds.max.x + k_Epsilon &&
                              p.y >= bounds.min.y - k_Epsilon && p.y <= bounds.max.y + k_Epsilon,
                    $"{name}: point {p} lies outside the shadow bounds {bounds.min}..{bounds.max}; an endpoint was dropped.");
            }
        }

        static void AssertOutlineHoldsEveryPoint(ShadowMesh2D shadowMesh, Vector3[] points, string name)
        {
            List<Vector2> outline = OutlinePoints(shadowMesh);
            foreach (Vector2 p in points)
                Assert.IsTrue(outline.Exists(o => Near(o, p)), $"{name}: point {p} is missing from the outline.");
        }

        // Every outline edge must lie along one of the input segments. A false closing edge (from the
        // last point back to the first) or a bridge between two shapes lies along none of them.
        static void AssertOutlineFollowsSegments(ShadowMesh2D shadowMesh, Vector3[] vertices, int[] indices, string name)
        {
            foreach (var (a, b) in OutlineEdges(shadowMesh))
            {
                bool found = false;
                for (int i = 0; i < indices.Length && !found; i += 2)
                {
                    Vector2 s0 = vertices[indices[i]];
                    Vector2 s1 = vertices[indices[i + 1]];
                    found = OnSegment(a, s0, s1) && OnSegment(b, s0, s1);
                }
                Assert.IsTrue(found, $"{name}: outline edge {a}->{b} does not follow any input segment.");
            }
        }

        // ------------------------------------------------------------------------------------
        // A single open path, as an EdgeCollider2D with edgeRadius 0 gives
        // ------------------------------------------------------------------------------------

        [TestCaseSource(nameof(k_OpenEdges))]
        public void OpenEdgeWithZeroRadius_EnhancedGenerator_CastsShadowCoveringEveryPoint(string name, Vector2[] points)
        {
            Vector3[] vertices = ToVector3(points);
            var indices = new List<int>();
            AppendOpenPath(indices, 0, points.Length);

            var shadowMesh = new ShadowMesh2D();
            try
            {
                BuildWithRadii(shadowMesh, vertices, indices.ToArray(), false);

                AssertBuilt(shadowMesh, $"Open edge ({name})");
                AssertBoundsHoldEveryPoint(shadowMesh, vertices, $"Open edge ({name})");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        [TestCaseSource(nameof(k_OpenEdges))]
        public void OpenEdgeWithZeroRadius_EnhancedGenerator_OutlineHasEveryPointAndNoClosingEdge(string name, Vector2[] points)
        {
            Vector3[] vertices = ToVector3(points);
            var indices = new List<int>();
            AppendOpenPath(indices, 0, points.Length);

            var shadowMesh = new ShadowMesh2D();
            try
            {
                BuildWithRadii(shadowMesh, vertices, indices.ToArray(), false);

                AssertBuilt(shadowMesh, $"Open edge ({name})");
                AssertOutlineHoldsEveryPoint(shadowMesh, vertices, $"Open edge ({name})");
                AssertOutlineFollowsSegments(shadowMesh, vertices, indices.ToArray(), $"Open edge ({name})");

                Vector2 first = points[0];
                Vector2 last = points[points.Length - 1];
                foreach (var (a, b) in OutlineEdges(shadowMesh))
                {
                    Assert.IsFalse((Near(a, first) && Near(b, last)) || (Near(a, last) && Near(b, first)),
                        $"Open edge ({name}): an outline edge joins the two end points {first} and {last}.");
                }
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // The Collider provider turns createInteriorGeometry on for a bare EdgeCollider2D. An open path
        // encloses no area, so it must be drawn with no fill, and the tessellator must not be handed an
        // empty outline.
        [TestCaseSource(nameof(k_OpenEdges))]
        public void OpenEdgeWithZeroRadius_WithInteriorGeometry_CastsShadowWithNoFill(string name, Vector2[] points)
        {
            Vector3[] vertices = ToVector3(points);
            var indices = new List<int>();
            AppendOpenPath(indices, 0, points.Length);

            var withoutFill = new ShadowMesh2D();
            var withFill = new ShadowMesh2D();
            try
            {
                BuildWithRadii(withoutFill, vertices, indices.ToArray(), false);
                Assert.DoesNotThrow(() => BuildWithRadii(withFill, vertices, indices.ToArray(), true));

                AssertBuilt(withFill, $"Open edge ({name}) with interior");
                AssertBoundsHoldEveryPoint(withFill, vertices, $"Open edge ({name}) with interior");
                Assert.AreEqual(VertexCount(withoutFill), VertexCount(withFill),
                    $"Open edge ({name}): an open path should get no interior fill vertices.");
                Assert.AreEqual(Indices(withoutFill).Length, Indices(withFill).Length,
                    $"Open edge ({name}): an open path should get no interior fill indices.");
            }
            finally
            {
                Destroy(withoutFill);
                Destroy(withFill);
            }
        }

        // A custom Lines provider can end a loop on a separate vertex at the first point's position.
        // Walked with wraparound, that path gives exactly its own edges, so it must stay one closed
        // ring with 3 outline points. Walked out and back as an open path, it would have 6.
        [Test]
        public void PathEndingOnACopyOfItsFirstPoint_IsBuiltAsAClosedRing()
        {
            Vector3[] vertices =
            {
                new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 0, 0), new Vector3(-1, 0, 0),
            };
            var indexList = new List<int>();
            AppendOpenPath(indexList, 0, vertices.Length);
            int[] indices = indexList.ToArray();

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using (var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp))
                using (var nativeIndices = new NativeArray<int>(indices, Allocator.Temp))
                {
                    SetLinesShape(shadowMesh, nativeVertices, nativeIndices);
                }

                AssertBuilt(shadowMesh, "Path ending on its first point");
                AssertOutlineHoldsEveryPoint(shadowMesh, vertices, "Path ending on its first point");
                AssertOutlineFollowsSegments(shadowMesh, vertices, indices, "Path ending on its first point");
                Assert.AreEqual(3, OutlinePoints(shadowMesh).Count,
                    "Path ending on its first point: it should be one closed ring, not walked out and back.");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // The copy in the test above must sit exactly on the first point. This open path ends 1e-6
        // from its first point, which Vector3's != took as the same position. The path was then
        // closed: it lost its last point and gained an edge from (1e-6, 1e-6) back to (0, 0). A large
        // caster scale makes both visible. The checks here are exact, because Near allows 1e-4.
        [Test]
        public void SmallOpenPathEndingNearItsFirstPoint_IsWalkedOutAndBack([Values(false, true)] bool allowTrimming)
        {
            Vector3[] vertices =
            {
                new Vector3(0, 0, 0), new Vector3(0, 1e-6f, 0), new Vector3(1e-6f, 1e-6f, 0), new Vector3(1e-6f, 0, 0),
            };
            var indexList = new List<int>();
            AppendOpenPath(indexList, 0, vertices.Length);
            int[] indices = indexList.ToArray();
            string name = $"Small open path (allowTrimming {allowTrimming})";

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using (var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp))
                using (var nativeIndices = new NativeArray<int>(indices, Allocator.Temp))
                {
                    shadowMesh.SetShape(nativeVertices, nativeIndices, ShadowShape2D.OutlineTopology.Lines,
                        ShadowShape2D.WindingOrder.Clockwise, allowTrimming, false, false);
                }

                AssertBuilt(shadowMesh, name);

                // Out and back over 3 edges gives 6 outline points. A closed ring would give 3.
                List<Vector2> outline = OutlinePoints(shadowMesh);
                Assert.AreEqual(6, outline.Count, $"{name}: it should be walked out and back, not closed.");
                foreach (Vector2 p in vertices)
                {
                    Assert.IsTrue(outline.Exists(o => SamePosition(o, p)),
                        $"{name}: point ({p.x}, {p.y}) is missing from the outline.");
                }

                // A path of 2 or more edges gets no midpoints, so every outline edge must join the two
                // ends of one input segment. The false closing edge joins no such pair.
                foreach (var (a, b) in OutlineEdges(shadowMesh))
                {
                    bool found = false;
                    for (int i = 0; i < indices.Length && !found; i += 2)
                    {
                        Vector2 s0 = vertices[indices[i]];
                        Vector2 s1 = vertices[indices[i + 1]];
                        found = (SamePosition(a, s0) && SamePosition(b, s1)) || (SamePosition(a, s1) && SamePosition(b, s0));
                    }
                    Assert.IsTrue(found, $"{name}: outline edge ({a.x}, {a.y})->({b.x}, {b.y}) does not join the ends of any input segment.");
                }
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // ------------------------------------------------------------------------------------
        // Several shapes in one caster
        // ------------------------------------------------------------------------------------

        // ShadowUtility.ClipEdges wrote open-path edges at vertex offsets, so with two or more open
        // paths the shape starts went out of line and edges were left uninitialized or written past
        // the end of the edge array. One 3-point and one 2-point path cover both open ring kinds.
        [Test]
        public void TwoOpenPathsThroughClipping_BothAreDrawn()
        {
            Vector3[] vertices =
            {
                new Vector3(-3, 0, 0), new Vector3(-2, 1, 0), new Vector3(-1, 0, 0),
                new Vector3(1, 0, 0), new Vector3(3, 1, 0),
            };
            var indexList = new List<int>();
            AppendOpenPath(indexList, 0, 3);
            AppendOpenPath(indexList, 3, 2);
            int[] indices = indexList.ToArray();

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using (var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp))
                using (var nativeIndices = new NativeArray<int>(indices, Allocator.Temp))
                {
                    shadowMesh.SetShape(nativeVertices, nativeIndices, ShadowShape2D.OutlineTopology.Lines,
                        ShadowShape2D.WindingOrder.Clockwise, true, false, false);
                }

                AssertBuilt(shadowMesh, "Two open paths");
                AssertBoundsHoldEveryPoint(shadowMesh, vertices, "Two open paths");
                AssertOutlineHoldsEveryPoint(shadowMesh, vertices, "Two open paths");
                AssertOutlineFollowsSegments(shadowMesh, vertices, indices, "Two open paths");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // ShadowShapeExpansion.AddShape took the next shape's first pair before testing whether the
        // chain went on. After an open zero-radius shape, that made a false bridge edge and cost the
        // next shape its first edge.
        [Test]
        public void ShapeExpansion_OpenShapeFollowedByAnotherShape_KeepsTheSecondShapesFirstEdge()
        {
            Vector3[] vertices =
            {
                new Vector3(0, 0, 0), new Vector3(1, 1, 0), new Vector3(2, 0, 0),   // open path
                new Vector3(5, 0, 0), new Vector3(6, 1, 0), new Vector3(7, 0, 0),   // closed triangle
            };
            var indexList = new List<int>();
            AppendOpenPath(indexList, 0, 3);
            AppendClosedLoop(indexList, 3, 3);
            int[] indices = indexList.ToArray();

            using var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp);
            using var nativeIndices = new NativeArray<int>(indices, Allocator.Temp);
            using var radii = new NativeArray<float>(vertices.Length, Allocator.Temp);

            ShadowShapeExpansion.GenerateShapeWithRadii(nativeVertices, nativeIndices, radii, false,
                out NativeArray<Vector3> generatedVertices, out NativeArray<int> generatedIndices);
            try
            {
                var generated = new List<(Vector2 a, Vector2 b)>();
                for (int i = 0; i < generatedIndices.Length; i += 2)
                    generated.Add(((Vector2)generatedVertices[generatedIndices[i]], (Vector2)generatedVertices[generatedIndices[i + 1]]));

                Assert.AreEqual(indices.Length / 2, generated.Count, "Each input segment should give one edge.");
                for (int i = 0; i < indices.Length; i += 2)
                {
                    Vector2 a = vertices[indices[i]];
                    Vector2 b = vertices[indices[i + 1]];
                    Assert.IsTrue(generated.Exists(e => Near(e.a, a) && Near(e.b, b)),
                        $"Input segment {a}->{b} is missing from the expanded outline.");
                }
            }
            finally
            {
                generatedVertices.Dispose();
                generatedIndices.Dispose();
            }

            // End to end: the Enhanced outline has no edge between the two shapes.
            var shadowMesh = new ShadowMesh2D();
            try
            {
                BuildWithRadii(shadowMesh, vertices, indices, false);

                AssertBuilt(shadowMesh, "Open path then triangle");
                AssertOutlineHoldsEveryPoint(shadowMesh, vertices, "Open path then triangle");
                AssertOutlineFollowsSegments(shadowMesh, vertices, indices, "Open path then triangle");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // ------------------------------------------------------------------------------------
        // SetShapeDirect
        // ------------------------------------------------------------------------------------

        // SetShapeDirect passes no loop boundaries. Built as one shape, a square plus a triangle was
        // walked as a single polygon with false edges between the two loops.
        [Test]
        public void SetShapeDirect_TwoClosedLoops_AreBuiltAsSeparateRings()
        {
            Vector3[] vertices =
            {
                new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0), // square
                new Vector3(3, 0, 0), new Vector3(4, 1, 0), new Vector3(5, 0, 0),                       // triangle
            };
            var indexList = new List<int>();
            AppendClosedLoop(indexList, 0, 4);
            AppendClosedLoop(indexList, 4, 3);
            int[] indices = indexList.ToArray();

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using (var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp))
                using (var nativeIndices = new NativeArray<int>(indices, Allocator.Temp))
                {
                    shadowMesh.SetShapeDirect(nativeVertices, nativeIndices);
                }

                AssertBuilt(shadowMesh, "SetShapeDirect, two loops");
                AssertBoundsHoldEveryPoint(shadowMesh, vertices, "SetShapeDirect, two loops");
                AssertOutlineHoldsEveryPoint(shadowMesh, vertices, "SetShapeDirect, two loops");
                AssertOutlineFollowsSegments(shadowMesh, vertices, indices, "SetShapeDirect, two loops");

                // Two closed rings, 4 + 3 outline vertices: no point is doubled back.
                Assert.AreEqual(vertices.Length, OutlinePoints(shadowMesh).Count,
                    "SetShapeDirect, two loops: each loop should be one closed ring.");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        [Test]
        public void SetShapeDirect_NoIndices_ClearsTheCaster()
        {
            Vector3[] square =
            {
                new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
            };
            var loop = new List<int>();
            AppendClosedLoop(loop, 0, 4);

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using var nativeVertices = new NativeArray<Vector3>(square, Allocator.Temp);
                using (var nativeIndices = new NativeArray<int>(loop.ToArray(), Allocator.Temp))
                {
                    shadowMesh.SetShapeDirect(nativeVertices, nativeIndices);
                }
                AssertBuilt(shadowMesh, "SetShapeDirect, square");

                using (var noIndices = new NativeArray<int>(0, Allocator.Temp))
                {
                    var vertices = nativeVertices;
                    Assert.DoesNotThrow(() => shadowMesh.SetShapeDirect(vertices, noIndices));
                }

                Assert.IsFalse(Indices(shadowMesh).IsCreated, "SetShapeDirect with no indices should clear the caster.");
                Assert.AreEqual(new Bounds(), LocalBounds(shadowMesh));
                Assert.DoesNotThrow(() => { var _ = shadowMesh.mesh; });
                Assert.AreEqual(0, shadowMesh.mesh.vertexCount);
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // ------------------------------------------------------------------------------------
        // Short and odd index counts, under both generators
        // ------------------------------------------------------------------------------------

        static readonly string[] k_Generators = { LegacyShadowGeometryGenerator.k_Id, SoftShadowGeometryGenerator.k_Id };

        static readonly Vector3[] k_Square =
        {
            new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
        };

        static List<int> SquareLoop()
        {
            var loop = new List<int>();
            AppendClosedLoop(loop, 0, 4);
            return loop;
        }

        static bool IsBuilt(ShadowMesh2D shadowMesh) => Indices(shadowMesh).IsCreated && Indices(shadowMesh).Length > 0;

        static void SetRadiiShape(ShadowMesh2D shadowMesh, NativeArray<Vector3> vertices, NativeArray<int> indices, NativeArray<float> radii) =>
            shadowMesh.SetShape(vertices, indices, radii, Matrix4x4.identity, ShadowShape2D.WindingOrder.Clockwise, true, false);

        static void SetLinesShape(ShadowMesh2D shadowMesh, NativeArray<Vector3> vertices, NativeArray<int> indices) =>
            shadowMesh.SetShape(vertices, indices, ShadowShape2D.OutlineTopology.Lines, ShadowShape2D.WindingOrder.Clockwise, true, false, false);

        // One index makes no edge. The radii and Lines paths read indices in pairs, so they must clear
        // the caster rather than read past the end of the array.
        [Test]
        public void SingleIndex_ClearsTheCaster([ValueSource(nameof(k_Generators))] string generatorId)
        {
            Shadow2DGeometry.globalGeneratorOverride = generatorId;

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using var vertices = new NativeArray<Vector3>(k_Square, Allocator.Temp);
                using var square = new NativeArray<int>(SquareLoop().ToArray(), Allocator.Temp);
                using var single = new NativeArray<int>(new[] { 0 }, Allocator.Temp);
                using var radii = new NativeArray<float>(k_Square.Length, Allocator.Temp);

                SetRadiiShape(shadowMesh, vertices, square, radii);
                Assert.IsTrue(IsBuilt(shadowMesh), $"{generatorId}: the square should build with radii.");
                Assert.DoesNotThrow(() => SetRadiiShape(shadowMesh, vertices, single, radii));
                Assert.IsFalse(Indices(shadowMesh).IsCreated, $"{generatorId}: one index with radii should clear the caster.");

                SetLinesShape(shadowMesh, vertices, square);
                Assert.IsTrue(IsBuilt(shadowMesh), $"{generatorId}: the square should build as Lines.");
                Assert.DoesNotThrow(() => SetLinesShape(shadowMesh, vertices, single));
                Assert.IsFalse(Indices(shadowMesh).IsCreated, $"{generatorId}: one index as Lines should clear the caster.");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // A trailing unpaired index is ignored. The square's four whole pairs must still build on every
        // path, including SetShapeDirect, whose Reinterpret throws on an odd length.
        [Test]
        public void OddIndexCount_IgnoresTheTrailingIndex([ValueSource(nameof(k_Generators))] string generatorId)
        {
            Shadow2DGeometry.globalGeneratorOverride = generatorId;

            List<int> squarePlusOne = SquareLoop();
            squarePlusOne.Add(0);

            var shadowMesh = new ShadowMesh2D();
            try
            {
                using var vertices = new NativeArray<Vector3>(k_Square, Allocator.Temp);
                using var indices = new NativeArray<int>(squarePlusOne.ToArray(), Allocator.Temp);
                using var radii = new NativeArray<float>(k_Square.Length, Allocator.Temp);

                Assert.DoesNotThrow(() => SetRadiiShape(shadowMesh, vertices, indices, radii));
                Assert.IsTrue(IsBuilt(shadowMesh), $"{generatorId}: radii, odd index count.");
                AssertBoundsHoldEveryPoint(shadowMesh, k_Square, $"{generatorId}: radii, odd index count");

                Assert.DoesNotThrow(() => SetLinesShape(shadowMesh, vertices, indices));
                Assert.IsTrue(IsBuilt(shadowMesh), $"{generatorId}: Lines, odd index count.");
                AssertBoundsHoldEveryPoint(shadowMesh, k_Square, $"{generatorId}: Lines, odd index count");

                Assert.DoesNotThrow(() => shadowMesh.SetShapeDirect(vertices, indices));
                Assert.IsTrue(IsBuilt(shadowMesh), $"{generatorId}: SetShapeDirect, odd index count.");
                AssertBoundsHoldEveryPoint(shadowMesh, k_Square, $"{generatorId}: SetShapeDirect, odd index count");
            }
            finally
            {
                Destroy(shadowMesh);
            }
        }

        // GenerateShapeWithRadii sizes a pair with a radius at either end as a capsule. AddShape used to
        // take such a pair as a line when it chained on from a zero-radius run, so the capsule was lost
        // and the slots sized for it stayed as unused (0,0) pairs at the end of the index buffer.
        [Test]
        public void ShapeExpansion_ChainEndingOnARadius_BuildsTheCapsule()
        {
            Vector3[] vertices = { new Vector3(0, 0, 0), new Vector3(1, 1, 0), new Vector3(2, 0, 0) };
            int[] indices = { 0, 1, 1, 2 };
            const float radius = 0.25f;

            using var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp);
            using var nativeIndices = new NativeArray<int>(indices, Allocator.Temp);
            using var radii = new NativeArray<float>(new[] { 0f, 0f, radius }, Allocator.Temp);

            ShadowShapeExpansion.GenerateShapeWithRadii(nativeVertices, nativeIndices, radii, false,
                out NativeArray<Vector3> generatedVertices, out NativeArray<int> generatedIndices);
            try
            {
                for (int i = 0; i < generatedIndices.Length; i += 2)
                {
                    Assert.AreNotEqual(generatedIndices[i], generatedIndices[i + 1],
                        $"Index pair #{i / 2} joins vertex {generatedIndices[i]} to itself: a slot sized for the capsule was never written.");
                }

                bool capFound = false;
                for (int i = 0; i < generatedVertices.Length && !capFound; i++)
                    capFound = Mathf.Abs(Vector3.Distance(generatedVertices[i], vertices[2]) - radius) < k_Epsilon;
                Assert.IsTrue(capFound, "The capsule cap around the last point is missing.");
            }
            finally
            {
                generatedVertices.Dispose();
                generatedIndices.Dispose();
            }
        }

        // ------------------------------------------------------------------------------------
        // Legacy interior fill
        // ------------------------------------------------------------------------------------

        // A shape group to fill, and the closed shapes in it on their own. The fill of the group must be
        // the fill of its closed shapes, since an open path encloses no area. closedVertices is null
        // when the group has no closed shape.
        public class FillCase
        {
            public string name;
            public Vector3[] vertices;
            public int[] indices;
            public Vector3[] closedVertices;
            public int[] closedIndices;

            public override string ToString() => name;
        }

        static readonly int[] k_SquareIndices = { 0, 1, 1, 2, 2, 3, 3, 0 };

        static readonly FillCase[] k_FillCases =
        {
            new FillCase
            {
                name = "two 2-point open paths",
                vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(5, 0, 0), new Vector3(6, 0, 0) },
                indices = new[] { 0, 1, 2, 3 },
            },
            new FillCase
            {
                name = "two 3-point open paths",
                vertices = new[]
                {
                    new Vector3(0, 0, 0), new Vector3(1, 1, 0), new Vector3(2, 0, 0),
                    new Vector3(5, 0, 0), new Vector3(6, 1, 0), new Vector3(7, 0, 0),
                },
                indices = new[] { 0, 1, 1, 2, 3, 4, 4, 5 },
            },
            new FillCase
            {
                name = "one 3-point open path",
                vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 1, 0), new Vector3(2, 0, 0) },
                indices = new[] { 0, 1, 1, 2 },
            },
            new FillCase
            {
                name = "open path then square",
                vertices = new[]
                {
                    new Vector3(-5, 0, 0), new Vector3(-4, 0, 0),
                    new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
                },
                indices = new[] { 0, 1, 2, 3, 3, 4, 4, 5, 5, 2 },
                closedVertices = k_Square,
                closedIndices = k_SquareIndices,
            },
            new FillCase
            {
                name = "square then open path",
                vertices = new[]
                {
                    new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
                    new Vector3(4, 0, 0), new Vector3(5, 0, 0),
                },
                indices = new[] { 0, 1, 1, 2, 2, 3, 3, 0, 4, 5 },
                closedVertices = k_Square,
                closedIndices = k_SquareIndices,
            },
        };

        public enum FillPath
        {
            Radii,
            LinesTrimmed,
            LinesUntrimmed,
        }

        static NativeArray<ShadowUtility.ShadowMeshVertex> LegacyVertices(ShadowMesh2D shadowMesh) =>
            (NativeArray<ShadowUtility.ShadowMeshVertex>)typeof(ShadowMesh2D).GetField("m_NativeVertices", k_Private).GetValue(shadowMesh);

        // Counter-clockwise, as the Collider provider passes it. On the Lines path that reverses each
        // shape, so an open path's first edge starts on its last vertex.
        static void BuildForFill(ShadowMesh2D shadowMesh, FillPath path, Vector3[] vertices, int[] indices, bool createInteriorGeometry)
        {
            using var nativeVertices = new NativeArray<Vector3>(vertices, Allocator.Temp);
            using var nativeIndices = new NativeArray<int>(indices, Allocator.Temp);
            using var radii = new NativeArray<float>(vertices.Length, Allocator.Temp);

            if (path == FillPath.Radii)
            {
                shadowMesh.SetShape(nativeVertices, nativeIndices, radii, Matrix4x4.identity,
                    ShadowShape2D.WindingOrder.CounterClockwise, true, createInteriorGeometry);
            }
            else
            {
                shadowMesh.SetShape(nativeVertices, nativeIndices, ShadowShape2D.OutlineTopology.Lines,
                    ShadowShape2D.WindingOrder.CounterClockwise, allowTrimming: path == FillPath.LinesTrimmed,
                    createInteriorGeometry: createInteriorGeometry);
            }
        }

        // Fill vertex and index counts: what the build with fill adds to the build without it. Also
        // checks that every fill index points at a fill vertex.
        static (int vertices, int indices) LegacyFillCounts(FillPath path, Vector3[] vertices, int[] indices, string name)
        {
            var withoutFill = new ShadowMesh2D();
            var withFill = new ShadowMesh2D();
            try
            {
                BuildForFill(withoutFill, path, vertices, indices, false);
                Assert.DoesNotThrow(() => BuildForFill(withFill, path, vertices, indices, true), $"{name}: building with fill threw.");

                Assert.IsTrue(IsBuilt(withFill), $"{name}: produced no shadow geometry with fill.");
                int outlineVertexCount = LegacyVertices(withoutFill).Length;
                int outlineIndexCount = Indices(withoutFill).Length;
                int vertexCount = LegacyVertices(withFill).Length;
                NativeArray<int> fillIndices = Indices(withFill);

                for (int i = outlineIndexCount; i < fillIndices.Length; i++)
                {
                    Assert.That(fillIndices[i] >= outlineVertexCount && fillIndices[i] < vertexCount,
                        $"{name}: fill index #{i} (value {fillIndices[i]}) is not a fill vertex; fill vertices are {outlineVertexCount}..{vertexCount - 1}.");
                }

                return (vertexCount - outlineVertexCount, fillIndices.Length - outlineIndexCount);
            }
            finally
            {
                Destroy(withoutFill);
                Destroy(withFill);
            }
        }

        // GenerateInteriorMesh sized its tessellation input by the edge count and indexed it by vertex.
        // An open path has one more vertex than edges, so two or more open paths threw
        // IndexOutOfRangeException. Untrimmed Lines threw for one open path too, because reversing it
        // starts it on its last vertex. Now only closed shapes are filled. Without com.unity.2d.common
        // no fill is built, so the counts are 0 on both sides, and only the build itself is checked.
        [Test]
        public void LegacyFill_FillsOnlyTheClosedShapes([ValueSource(nameof(k_FillCases))] FillCase fillCase, [Values] FillPath path)
        {
            Shadow2DGeometry.globalGeneratorOverride = LegacyShadowGeometryGenerator.k_Id;
            string name = $"Legacy fill, {fillCase.name}, {path}";

            var (fillVertexCount, fillIndexCount) = LegacyFillCounts(path, fillCase.vertices, fillCase.indices, name);

            int expectedVertexCount = 0;
            int expectedIndexCount = 0;
            if (fillCase.closedVertices != null)
                (expectedVertexCount, expectedIndexCount) = LegacyFillCounts(path, fillCase.closedVertices, fillCase.closedIndices, $"{name}, closed shapes alone");

            Assert.AreEqual(expectedVertexCount, fillVertexCount, $"{name}: the fill should have the closed shapes' fill vertices and no others.");
            Assert.AreEqual(expectedIndexCount, fillIndexCount, $"{name}: the fill should have the closed shapes' fill indices and no others.");
        }

        // A loop that ends on a separate vertex at its first point's position is closed, as in
        // SoftShadowGeometryGenerator.IsOpenShape, so Legacy fills it like the same loop closed by index.
        [Test]
        public void LegacyFill_PathEndingOnACopyOfItsFirstPoint_IsFilledLikeTheClosedLoop()
        {
            Shadow2DGeometry.globalGeneratorOverride = LegacyShadowGeometryGenerator.k_Id;

            Vector3[] loop = { new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(1, 0, 0) };
            Vector3[] path = { loop[0], loop[1], loop[2], loop[0] };

            var copyFill = LegacyFillCounts(FillPath.LinesUntrimmed, path, new[] { 0, 1, 1, 2, 2, 3 }, "Path ending on a copy of its first point");
            var loopFill = LegacyFillCounts(FillPath.LinesUntrimmed, loop, new[] { 0, 1, 1, 2, 2, 0 }, "Loop closed by index");

            Assert.AreEqual(loopFill, copyFill, "A path ending on a copy of its first point should be filled like the closed loop.");
        }
    }
}
