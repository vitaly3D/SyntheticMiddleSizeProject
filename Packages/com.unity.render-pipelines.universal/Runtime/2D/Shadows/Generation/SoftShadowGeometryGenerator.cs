using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine.Rendering;
using static UnityEngine.Rendering.Universal.ShadowUtility;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Soft shadow geometry: hard body quads plus a trailing penumbra band, a fin at every
    /// silhouette pole, and fans that round the convex corners, the concave corners and the
    /// fin-to-band joins.
    /// </summary>
    /// <remarks>
    /// The mesh is light-independent. Every vertex carries a 13-float payload describing its own
    /// caster-space position, its four outline neighbours, its role and its fan parameter; the vertex
    /// program derives the projection, the facing tests, the silhouette-pole test, the corner
    /// classification, the radius budget and the fillet from those alone. Roles that do not apply for
    /// the current light collapse onto a degenerate position, so their triangles have zero area — at
    /// the default segment count roughly two thirds of vertices collapse on a typical caster.
    ///
    /// The design and its verification live in
    /// <c>docs/shadow-fins-rework/simulation-reports/</c>: report 24 (handoff v2) is the spec,
    /// reports 27 to 29 correct it. Where they disagree, <c>sim/sim_shader.py</c> wins — it is the
    /// reference this was transliterated from, and
    /// <c>SoftShadowVertexReference</c> / <c>softshadow_goldens.txt</c> in the
    /// UniversalGraphicsTest_2D project pin the agreement.
    ///
    /// Not Burst-compiled yet, deliberately: correctness first. Everything is <c>NativeArray</c>
    /// so the path is already GC-free, and the kernels are shaped to move into a
    /// <c>[BurstCompile]</c> type without restructuring.
    /// </remarks>
    [System.Serializable]
    class SoftShadowGeometryGenerator : ShadowGeometryGenerator
    {
        internal const string k_Id = "Unity.SoftShadow";

        internal override string id => k_Id;

        internal override int version => 1;

        internal override string displayName => "Soft Shadow";

        // The payload is large relative to the outline it comes from -- 52 bytes across 11 + 4*S
        // vertices per outline vertex -- and it would be stored as YAML in every scene and prefab
        // holding a caster. Rebuilding on load is cheaper than carrying that, and handoff v2 section
        // 12 asks for a regeneration-on-load path regardless.
        internal override bool persistsGeometry => false;

        internal override bool usesFanSegments => true;

        // Vertex roles. Stored as a float in tangent.x, so these are the values the shader compares
        // against and the integers the golden file records. Interior fill reuses Outline: it wants
        // exactly what Outline produces -- the unprojected position, fully opaque.
        internal const int k_RoleOutline = 0;
        internal const int k_RoleHard = 1;
        internal const int k_RoleBandIn = 2;
        internal const int k_RoleBandOut = 3;
        internal const int k_RoleFinL = 4;
        internal const int k_RoleFinR = 5;
        internal const int k_RoleJoinIn = 6;
        internal const int k_RoleJoinOut = 7;
        internal const int k_RoleConvex = 8;
        internal const int k_RoleConcave = 9;
        internal const int k_RoleHardOpq = 10;

        // Roles that exist exactly once per outline vertex, before the four fans.
        const int k_FixedRolesPerVertex = 7;

        // A closed ring with fewer edges is a degenerate stub, such as {a,b,b,a} (UUM-152375). Open
        // paths never hit this limit: EmitOrClear first walks each one out and back into a ring of
        // at least 4 edges (UUM-163208). EmitOrClear drops the short closed rings before anything
        // else sees the outline, so buffer sizing, emission, interior fill and bounds all agree by
        // construction. If they disagreed, the uninitialized index buffer would keep garbage slots
        // and the mesh upload would throw, or the fill and bounds would cover a ring that was never
        // emitted.
        const int k_MinRingEdges = 3;

        internal const int k_FloatsPerVertex = 14;

        /// <summary>
        /// The per-vertex payload. Field order is the vertex layout's order and the two must agree —
        /// <c>SetVertexBufferData</c> takes its element size from <c>sizeof(T)</c> and knows nothing
        /// about the declared attributes, so a mismatch throws at upload.
        /// </summary>
        /// <remarks>
        /// Handoff v2 section 9 specifies 13 floats and notes that <c>windingSign</c> is constant per
        /// caster and "could move to a uniform, saving a float". It is kept per-vertex here anyway,
        /// for a reason the spec does not raise: winding is derived from a ring's signed area, and a
        /// caster may carry several rings. One uniform would be wrong for any ring whose winding
        /// differs — and an inverted winding inverts the concave/convex classification, which
        /// shortens bands at convex corners and leaves holes (handoff v2 section 6). Outlines with
        /// holes are out of scope today, so a uniform would probably survive; it would fail silently
        /// when that changed. Four bytes is a cheap price for a self-contained payload.
        /// </remarks>
        [StructLayout(LayoutKind.Sequential)]
        internal struct SoftShadowMeshVertex
        {
            public float3 position;    // v.xy, 0        -- z stays 0; POSITION-only consumers read it
            public float4 tangent;     // role, fanParam, prev.xy
            public float3 next;        // next.xy, windingSign
            public float4 neighbor2;   // prev2.xy, next2.xy
        }

        static VertexAttributeDescriptor[] s_VertexLayout = CreateVertexLayout();

        static VertexAttributeDescriptor[] CreateVertexLayout()
        {
            // One interleaved stream, 52 bytes. TEXCOORD0 and COLOR are deliberately left free:
            // Shadow2DCasterVertex.hlsl claims both under SHADOW_SPRITE_CASTER, and the caster passes
            // are shared verbatim with this generator's shader. Every semantic here is one a
            // ShaderGraph SubTarget can request, which matters for the eventual master node.
            return new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position,  VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Tangent,   VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4),
            };
        }

#if UNITY_EDITOR
        // Generator instances are static and survive "Enter Play Mode without Domain Reload", so
        // rebuild rather than trusting the field initializer to re-run.
        [RuntimeInitializeOnLoadMethod]
        static void ResetStaticsOnLoad()
        {
            s_VertexLayout = CreateVertexLayout();
        }
#endif

        internal override VertexAttributeDescriptor[] vertexLayout => s_VertexLayout;

        // ------------------------------------------------------------------------------------
        // Payload slot layout
        //
        // Deterministic, so an index is arithmetic rather than a dictionary lookup. The ORDER differs
        // from sim_shader.build_mesh's -- nothing depends on vertex order, and the golden test keys on
        // (vertexIndex, role, k) rather than position in the buffer.
        // ------------------------------------------------------------------------------------

        static int VerticesPerOutlineVertex(int segments) => k_FixedRolesPerVertex + 4 * (segments + 1);

        static int TrianglesPerOutlineVertex(int segments) => 5 + 4 * segments;

        static int SlotOf(int role, int k, int segments)
        {
            switch (role)
            {
                case k_RoleOutline:  return 0;
                case k_RoleHard:     return 1;
                case k_RoleHardOpq:  return 2;
                case k_RoleBandIn:   return 3;
                case k_RoleBandOut:  return 4;
                case k_RoleFinL:     return 5;
                case k_RoleFinR:     return 6;
                case k_RoleJoinIn:   return 7 + k;
                case k_RoleJoinOut:  return 8 + segments + k;
                case k_RoleConvex:   return 9 + 2 * segments + k;
                case k_RoleConcave:  return 10 + 3 * segments + k;
                default:             return 0;
            }
        }

        // ------------------------------------------------------------------------------------
        // Build
        // ------------------------------------------------------------------------------------

        internal override void Build(ref ShadowShapeInput input, ref ShadowGeometryResult result)
        {
            switch (input.kind)
            {
                case ShadowShapeKind.RadiiWithTransform:
                    BuildFromRadii(ref input, ref result, applyOutputTransform: true);
                    break;
                case ShadowShapeKind.Radii:
                    BuildFromRadii(ref input, ref result, applyOutputTransform: false);
                    break;
                case ShadowShapeKind.Topology:
                    BuildFromTopology(ref input, ref result);
                    break;
                case ShadowShapeKind.Direct:
                    BuildDirect(ref input, ref result);
                    break;
            }
        }

        void BuildFromRadii(ref ShadowShapeInput input, ref ShadowGeometryResult result,
                            bool applyOutputTransform)
        {
            result.isTransformable = applyOutputTransform || !input.inWorldSpace;

            bool reverseWindingOrder = input.windingOrder == ShadowShape2D.WindingOrder.CounterClockwise;

            if (result.trimEdge == ShadowMesh2D.k_TrimEdgeUninitialized)
                result.trimEdge = input.initialTrim;

            // Fewer than one index pair makes no edge, and GenerateShapeWithRadii reads in pairs.
            if (input.indices.Length < 2)
            {
                result.cleared = true;
                return;
            }

            ShadowShapeExpansion.GenerateShapeWithRadii(
                input.vertices, input.indices, input.radii, reverseWindingOrder,
                out NativeArray<Vector3> generatedVertices, out NativeArray<int> generatedIndices);

            if (applyOutputTransform)
            {
                for (int i = 0; i < generatedVertices.Length; i++)
                    generatedVertices[i] = input.outputTransform.MultiplyPoint(generatedVertices[i]);
            }

            ShadowUtility.CalculateEdgesFromLines(ref generatedIndices, out var edges,
                                                  out var shapeStarts, out var isClosed);

            if (reverseWindingOrder)
                ShadowUtility.ReverseWindingOrder(ref shapeStarts, ref edges);

            ShadowUtility.ClipEdges(ref generatedVertices, ref edges, ref shapeStarts, ref isClosed,
                                    result.trimEdge, out var clippedVertices, out var clippedEdges,
                                    out var clippedStarts);

            EmitOrClear(ref input, ref result, clippedVertices, clippedEdges, clippedStarts);

            clippedVertices.Dispose();
            clippedEdges.Dispose();
            clippedStarts.Dispose();
            edges.Dispose();
            shapeStarts.Dispose();
            isClosed.Dispose();
            generatedVertices.Dispose();
            generatedIndices.Dispose();
        }

        void BuildFromTopology(ref ShadowShapeInput input, ref ShadowGeometryResult result)
        {
            result.isTransformable = !input.inWorldSpace;

            // Lines need at least one index pair: CalculateEdgesFromLines writes one shape even for none.
            int minIndices = input.topology == ShadowShape2D.OutlineTopology.Lines ? 2 : 1;
            if (input.vertices.Length == 0 || !input.indices.IsCreated || input.indices.Length < minIndices)
            {
                result.cleared = true;
                return;
            }

            if (result.trimEdge == ShadowMesh2D.k_TrimEdgeUninitialized)
                result.trimEdge = input.initialTrim;

            NativeArray<Vector3> vertices = input.vertices;
            bool disposeVertices = false;
            NativeArray<ShadowEdge> edges;
            NativeArray<int> shapeStarts;
            NativeArray<bool> isClosed;

            if (input.topology == ShadowShape2D.OutlineTopology.Triangles)
            {
                ShadowUtility.CalculateEdgesFromTriangles(ref vertices, ref input.indices, true,
                                                          out var newVertices, out edges,
                                                          out shapeStarts, out isClosed);
                vertices = newVertices;
                disposeVertices = true;
            }
            else
            {
                ShadowUtility.CalculateEdgesFromLines(ref input.indices, out edges, out shapeStarts,
                                                      out isClosed);
            }

            if (input.windingOrder == ShadowShape2D.WindingOrder.CounterClockwise)
                ShadowUtility.ReverseWindingOrder(ref shapeStarts, ref edges);

            if (input.allowTrimming)
            {
                ShadowUtility.ClipEdges(ref vertices, ref edges, ref shapeStarts, ref isClosed,
                                        result.trimEdge, out var clippedVertices,
                                        out var clippedEdges, out var clippedStarts);
                EmitOrClear(ref input, ref result, clippedVertices, clippedEdges, clippedStarts);
                clippedVertices.Dispose();
                clippedEdges.Dispose();
                clippedStarts.Dispose();
            }
            else
            {
                EmitOrClear(ref input, ref result, vertices, edges, shapeStarts);
            }

            result.uploadMesh = true;

            if (disposeVertices)
                vertices.Dispose();
            edges.Dispose();
            shapeStarts.Dispose();
            isClosed.Dispose();
        }

        void BuildDirect(ref ShadowShapeInput input, ref ShadowGeometryResult result)
        {
            result.isTransformable = !input.inWorldSpace;

            if (!input.indices.IsCreated || input.indices.Length < 2)
            {
                result.localBounds = new Bounds();
                result.localBoundsAssigned = true;
                result.cleared = true;
                return;
            }

            // The index pairs carry no loop boundaries, so split them into loops the way the Lines
            // path does. Each loop then gets its own ring and its own open test in EmitOrClear. As
            // one shape, a square plus a triangle would be walked as a single polygon with false
            // edges between them. A trailing unpaired index is ignored.
            NativeArray<int> pairs = input.indices.GetSubArray(0, input.indices.Length & ~1);
            ShadowUtility.CalculateEdgesFromLines(ref pairs, out var edges, out var shapeStarts,
                                                  out var isClosed);

            EmitOrClear(ref input, ref result, input.vertices, edges, shapeStarts);

            result.uploadMesh = true;
            edges.Dispose();
            shapeStarts.Dispose();
            isClosed.Dispose();
        }

        void EmitOrClear(ref ShadowShapeInput input, ref ShadowGeometryResult result,
                         NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges,
                         NativeArray<int> shapeStarts)
        {
            int ringTotal = 0;
            int ringCount = 0;
            int openCount = 0;
            int midpointCount = 0;
            for (int s = 0; s < shapeStarts.Length; s++)
            {
                int n = RingLength(s, edges.Length, shapeStarts);
                bool open = IsOpenShape(vertices, edges, shapeStarts[s], n);
                int ringLength = EmittedRingLength(n, open);
                if (ringLength == 0)
                    continue;

                ringTotal += ringLength;
                ringCount++;
                if (open)
                {
                    openCount++;
                    if (n == 1)
                        midpointCount++;
                }
            }

            if (ringTotal == 0)
            {
                // Clipped away to nothing, or only degenerate closed stubs are left. Drop the
                // geometry rather than leaving the previous mesh rendering. Clear() marks the mesh
                // dirty itself, so markDirty is deliberately not set here.
                result.localBounds = new Bounds();
                result.localBoundsAssigned = true;
                result.cleared = true;
                return;
            }

            if (ringCount == shapeStarts.Length && openCount == 0)
            {
                Emit(ref input, ref result, vertices, edges, shapeStarts, default, ringTotal);
            }
            else
            {
                // Copy out only the rings to emit, so the later passes never see the rest. An open
                // path (an EdgeCollider2D, say) has one edge fewer than its points. The ring walk
                // only reads each edge's v0, so as-is it would lose the last point and wrap back
                // with a false closing edge. Instead the path is walked out and back:
                // v0..vm, then vm-1..v1. Every point is kept and no closing edge is made. A single
                // edge (a,b) is split at its midpoint into a,mid,b,mid, so no ring is shorter than
                // k_MinRingEdges.
                var keptEdges = new NativeArray<ShadowEdge>(ringTotal, Allocator.Temp,
                                                            NativeArrayOptions.UninitializedMemory);
                var keptStarts = new NativeArray<int>(ringCount, Allocator.Temp,
                                                      NativeArrayOptions.UninitializedMemory);
                var keptOpen = new NativeArray<bool>(ringCount, Allocator.Temp,
                                                     NativeArrayOptions.UninitializedMemory);
                NativeArray<Vector3> keptVertices = vertices;
                if (midpointCount > 0)
                {
                    keptVertices = new NativeArray<Vector3>(vertices.Length + midpointCount,
                                                            Allocator.Temp,
                                                            NativeArrayOptions.UninitializedMemory);
                    NativeArray<Vector3>.Copy(vertices, keptVertices, vertices.Length);
                }

                int head = 0;
                int ring = 0;
                int midpoint = vertices.Length;
                for (int s = 0; s < shapeStarts.Length; s++)
                {
                    int start = shapeStarts[s];
                    int n = RingLength(s, edges.Length, shapeStarts);
                    bool open = IsOpenShape(vertices, edges, start, n);
                    int ringLength = EmittedRingLength(n, open);
                    if (ringLength == 0)
                        continue;

                    keptStarts[ring] = head;
                    keptOpen[ring] = open;
                    ring++;

                    if (open && n == 1)
                    {
                        ShadowEdge e = edges[start];
                        keptVertices[midpoint] = 0.5f * (vertices[e.v0] + vertices[e.v1]);
                        keptEdges[head] = new ShadowEdge(e.v0, midpoint);
                        keptEdges[head + 1] = new ShadowEdge(midpoint, e.v1);
                        keptEdges[head + 2] = new ShadowEdge(e.v1, midpoint);
                        keptEdges[head + 3] = new ShadowEdge(midpoint, e.v0);
                        midpoint++;
                    }
                    else
                    {
                        NativeArray<ShadowEdge>.Copy(edges, start, keptEdges, head, n);
                        if (open)
                        {
                            for (int i = 0; i < n; i++)
                            {
                                ShadowEdge e = edges[start + n - 1 - i];
                                keptEdges[head + n + i] = new ShadowEdge(e.v1, e.v0);
                            }
                        }
                    }
                    head += ringLength;
                }

                Emit(ref input, ref result, keptVertices, keptEdges, keptStarts, keptOpen, ringTotal);
                keptEdges.Dispose();
                keptStarts.Dispose();
                keptOpen.Dispose();
                if (midpointCount > 0)
                    keptVertices.Dispose();
            }

            result.localBoundsAssigned = true;
            result.markDirty = true;
        }

        // Tested on the edges, so it needs no isClosed flags. ClipEdges does not return them, and
        // SetShapeDirect has none. Closed rings from Clipper, CalculateEdgesFromLines and the
        // triangle outlines all end on the vertex they start from. A path whose last point is a
        // separate vertex at the first point's position is closed too: walking its v0s with
        // wraparound gives exactly its own edges, so it keeps its interior fill. Below
        // k_MinRingEdges such a path would be dropped as a ring, so it stays open instead.
        // The position test is exact, on x and y only, the two components Ring reads. Vector3's !=
        // treats points closer than 1e-5 as equal, a distance that does not scale with the shape.
        // A small open path would then lose its last point and gain a false closing edge, which a
        // large caster scale makes visible.
        static bool IsOpenShape(NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges, int start, int n)
        {
            if (n == 0)
                return false;

            int first = edges[start].v0;
            int last = edges[start + n - 1].v1;
            if (last == first)
                return false;

            if (n < k_MinRingEdges)
                return true;

            Vector3 firstPoint = vertices[first];
            Vector3 lastPoint = vertices[last];
            return firstPoint.x != lastPoint.x || firstPoint.y != lastPoint.y;
        }

        // Edges in the ring emitted for a shape, or 0 if it is dropped. An open path of n edges goes
        // out and back (2n), and a single edge gets a midpoint (4).
        static int EmittedRingLength(int n, bool open)
        {
            if (open)
                return n == 1 ? 4 : 2 * n;
            return n >= k_MinRingEdges ? n : 0;
        }

        // ------------------------------------------------------------------------------------
        // Emission
        // ------------------------------------------------------------------------------------

        // Every ring reaching here is emitted: EmitOrClear has already dropped the ones too small.
        // openRings marks the out-and-back rings made from open paths; when it is not created,
        // every ring is closed.
        void Emit(ref ShadowShapeInput input, ref ShadowGeometryResult result,
                  NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges,
                  NativeArray<int> shapeStarts, NativeArray<bool> openRings, int ringTotal)
        {
            // Clamped again here even though ShadowMesh2D.fanSegments clamps: the value can also
            // arrive straight off disk, and zero is not merely coarse but wrong -- see
            // ShadowMesh2D.k_MinFanSegments.
            int segments = Mathf.Max(ShadowMesh2D.k_MinFanSegments, input.fanSegments);

            int shapeCount = shapeStarts.Length;
            int perVertex = VerticesPerOutlineVertex(segments);
            int perVertexTris = TrianglesPerOutlineVertex(segments);

            int mainVertexCount = ringTotal * perVertex;
            int mainIndexCount = ringTotal * perVertexTris * 3;

            // Interior fill, tessellated up front so the total is known before allocating. Needed
            // only by the caster passes -- Self, UnshadowMark and UnshadowUnmark read POSITION alone,
            // and every projected role shares POSITION with the outline vertex, so without this the
            // caster passes would draw a wholly degenerate mesh and UnshadowMark would mark no
            // stencil. The Collider provider turns createInteriorGeometry on exactly when there is no
            // Renderer, which is exactly when those passes draw this mesh.
            NativeArray<float2> interiorVertices = default;
            NativeArray<int> interiorIndices = default;
            int interiorVertexCount = 0, interiorIndexCount = 0;
            if (input.createInteriorGeometry)
            {
                TessellateInterior(vertices, edges, shapeStarts, openRings,
                                   out interiorVertices, out interiorIndices,
                                   out interiorVertexCount, out interiorIndexCount);
            }

            int vertexCount = mainVertexCount + interiorVertexCount;
            int indexCount = mainIndexCount + interiorIndexCount;

            var floats = new NativeArray<float>(vertexCount * k_FloatsPerVertex,
                                                Allocator.Persistent,
                                                NativeArrayOptions.UninitializedMemory);
            var payloads = floats.Reinterpret<SoftShadowMeshVertex>(sizeof(float));
            var indices = new NativeArray<int>(indexCount, Allocator.Persistent,
                                               NativeArrayOptions.UninitializedMemory);

            int vertexBase = 0;
            int indexHead = 0;
            for (int s = 0; s < shapeCount; s++)
            {
                int start = shapeStarts[s];
                int n = RingLength(s, edges.Length, shapeStarts);

                EmitShape(vertices, edges, start, n, segments, perVertex, payloads, vertexBase,
                          indices, ref indexHead);
                vertexBase += n * perVertex;
            }

            // Interior fill appended after the projected geometry, reusing the Outline role so the
            // vertex program needs no extra branch: Outline returns the unprojected position at full
            // opacity, which is exactly what a caster-pass fill wants.
            for (int i = 0; i < interiorVertexCount; i++)
            {
                // Neighbours are set to the vertex itself and the winding to 1 rather than left
                // uninitialised: the Outline role returns before reading either, but a zero-length
                // neighbour difference is the safe value if that ever stops being true, and the
                // buffer is allocated uninitialised.
                float2 p = interiorVertices[i];
                payloads[vertexBase + i] = MakePayload(p, p, p, p, p, 1.0f, k_RoleOutline, 0.0f);
            }
            for (int i = 0; i < interiorIndexCount; i++)
                indices[indexHead + i] = vertexBase + interiorIndices[i];
            indexHead += interiorIndexCount;

            if (interiorVertices.IsCreated) interiorVertices.Dispose();
            if (interiorIndices.IsCreated) interiorIndices.Dispose();

            // Ownership travels in and back out through the result: dispose what we were handed.
            if (result.customVertices.IsCreated)
                result.customVertices.Dispose();
            if (result.indices.IsCreated)
                result.indices.Dispose();
            if (result.vertices.IsCreated)
                result.vertices.Dispose();

            result.customVertices = floats;
            result.customVertexCount = vertexCount;
            result.vertices = default;
            result.indices = indices;
            result.localBounds = OutlineBounds(vertices, edges);
        }

        static int RingLength(int shape, int edgeCount, NativeArray<int> shapeStarts)
        {
            int start = shapeStarts[shape];
            int end = shape + 1 < shapeStarts.Length ? shapeStarts[shape + 1] : edgeCount;
            return end - start;
        }

        void EmitShape(NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges,
                       int edgeStart, int n, int segments, int perVertex,
                       NativeArray<SoftShadowMeshVertex> payloads, int vertexBase,
                       NativeArray<int> indices, ref int indexHead)
        {
            // Winding sign from the signed area of the ring, matching sim_shader.build_mesh. Constant
            // per shape, which is why the shader takes it as a uniform rather than a payload float.
            double area = 0.0;
            for (int i = 0; i < n; i++)
            {
                float2 a = Ring(vertices, edges, edgeStart, n, i);
                float2 b = Ring(vertices, edges, edgeStart, n, i + 1);
                area += (double)a.x * b.y - (double)b.x * a.y;
            }
            float winding = area < 0.0 ? -1.0f : 1.0f;

            for (int i = 0; i < n; i++)
            {
                float2 v = Ring(vertices, edges, edgeStart, n, i);
                float2 prev = Ring(vertices, edges, edgeStart, n, i - 1);
                float2 next = Ring(vertices, edges, edgeStart, n, i + 1);
                float2 prev2 = Ring(vertices, edges, edgeStart, n, i - 2);
                float2 next2 = Ring(vertices, edges, edgeStart, n, i + 2);

                int b = vertexBase + i * perVertex;

                payloads[b + SlotOf(k_RoleOutline, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleOutline, 0.0f);
                payloads[b + SlotOf(k_RoleHard, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleHard, 0.0f);
                payloads[b + SlotOf(k_RoleHardOpq, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleHardOpq, 0.0f);
                payloads[b + SlotOf(k_RoleBandIn, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleBandIn, 0.0f);
                payloads[b + SlotOf(k_RoleBandOut, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleBandOut, 0.0f);
                payloads[b + SlotOf(k_RoleFinL, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleFinL, 0.0f);
                payloads[b + SlotOf(k_RoleFinR, 0, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleFinR, 0.0f);

                // fanParam is baked as k / segments rather than raw k, so the shader never needs the
                // segment count. With the count being per caster, a uniform could otherwise desync
                // from the mesh on a per-caster basis.
                for (int k = 0; k <= segments; k++)
                {
                    float t = (float)k / segments;
                    payloads[b + SlotOf(k_RoleJoinIn, k, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleJoinIn, t);
                    payloads[b + SlotOf(k_RoleJoinOut, k, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleJoinOut, t);
                    payloads[b + SlotOf(k_RoleConvex, k, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleConvex, t);
                    payloads[b + SlotOf(k_RoleConcave, k, segments)] = MakePayload(v, prev, next, prev2, next2, winding, k_RoleConcave, t);
                }
            }

            // Indices. Body and band are per edge; fin and the three fans are per vertex.
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                int bi = vertexBase + i * perVertex;
                int bj = vertexBase + j * perVertex;

                int oa = bi + SlotOf(k_RoleOutline, 0, segments);
                int ob = bj + SlotOf(k_RoleOutline, 0, segments);
                int ha = bi + SlotOf(k_RoleHard, 0, segments);
                int hb = bj + SlotOf(k_RoleHard, 0, segments);

                // body quad
                Tri(indices, ref indexHead, oa, ha, hb);
                Tri(indices, ref indexHead, hb, ob, oa);

                // band quad. Its inner corners are (0,1) and the body's are (0,0), so they cannot
                // share a vertex -- hence HardOpq at the same position as Hard. Sharing them cost
                // max |diff| 1.0 over ~17000 pixels on a plain square (handoff v2 section 9b).
                int qa = bi + SlotOf(k_RoleHardOpq, 0, segments);
                int qb = bj + SlotOf(k_RoleHardOpq, 0, segments);
                int outA = bi + SlotOf(k_RoleBandOut, 0, segments);
                int inB = bj + SlotOf(k_RoleBandIn, 0, segments);
                Tri(indices, ref indexHead, qa, qb, inB);
                Tri(indices, ref indexHead, inB, outA, qa);
            }

            for (int i = 0; i < n; i++)
            {
                int b = vertexBase + i * perVertex;
                int o = b + SlotOf(k_RoleOutline, 0, segments);
                int h = b + SlotOf(k_RoleHardOpq, 0, segments);

                // fin
                Tri(indices, ref indexHead, o,
                    b + SlotOf(k_RoleFinL, 0, segments),
                    b + SlotOf(k_RoleFinR, 0, segments));

                // join fans. k = 0 coincides with the fin's exterior corner and starts no triangle.
                for (int k = 1; k <= segments; k++)
                {
                    Tri(indices, ref indexHead, h,
                        b + SlotOf(k_RoleJoinIn, k - 1, segments),
                        b + SlotOf(k_RoleJoinIn, k, segments));
                    Tri(indices, ref indexHead, h,
                        b + SlotOf(k_RoleJoinOut, k - 1, segments),
                        b + SlotOf(k_RoleJoinOut, k, segments));
                }

                for (int k = 0; k < segments; k++)
                {
                    Tri(indices, ref indexHead, h,
                        b + SlotOf(k_RoleConvex, k, segments),
                        b + SlotOf(k_RoleConvex, k + 1, segments));
                    Tri(indices, ref indexHead, h,
                        b + SlotOf(k_RoleConcave, k, segments),
                        b + SlotOf(k_RoleConcave, k + 1, segments));
                }
            }
        }

        static void Tri(NativeArray<int> indices, ref int head, int a, int b, int c)
        {
            indices[head++] = a;
            indices[head++] = b;
            indices[head++] = c;
        }

        // The i-th vertex of a closed ring, wrapping. Edges within a shape are ordered
        // (v0,v1),(v1,v2),...,(vn-1,v0), so taking v0 of each in turn walks the ring.
        static float2 Ring(NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges,
                           int edgeStart, int n, int i)
        {
            int wrapped = ((i % n) + n) % n;
            Vector3 p = vertices[edges[edgeStart + wrapped].v0];
            return new float2(p.x, p.y);
        }

        static SoftShadowMeshVertex MakePayload(float2 v, float2 prev, float2 next,
                                                float2 prev2, float2 next2, float winding,
                                                int role, float fanParam)
        {
            return new SoftShadowMeshVertex
            {
                position = new float3(v.x, v.y, 0.0f),
                tangent = new float4(role, fanParam, prev.x, prev.y),
                next = new float3(next.x, next.y, winding),
                neighbor2 = new float4(prev2.x, prev2.y, next2.x, next2.y),
            };
        }

        // Bounds from the outline, not from the emitted mesh. Every role shares POSITION with its
        // caster-space outline vertex and interior fill is tessellated inside the outline, so the
        // outline's AABB is exactly the mesh's extent -- exact and independent of the segment count.
        static Bounds OutlineBounds(NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges)
        {
            Vector3 first = vertices[edges[0].v0];
            float minX = first.x, minY = first.y, maxX = first.x, maxY = first.y;
            for (int e = 0; e < edges.Length; e++)
            {
                Vector3 p = vertices[edges[e].v0];
                minX = Mathf.Min(minX, p.x);
                minY = Mathf.Min(minY, p.y);
                maxX = Mathf.Max(maxX, p.x);
                maxY = Mathf.Max(maxY, p.y);
            }
            var bounds = new Bounds();
            bounds.SetMinMax(new Vector3(minX, minY, 0.0f), new Vector3(maxX, maxY, 0.0f));
            return bounds;
        }

        // Tessellates the fill like ShadowUtility.GenerateInteriorMesh, but is not a call to it: that
        // function is Burst-typed to ShadowMeshVertex and appends into Legacy's buffers.
        // Each ring is walked through its v0s with wraparound, exactly as EmitShape and OutlineBounds
        // walk it, so the fill never reaches past the bounds. Out-and-back rings from open paths
        // enclose no area and are skipped, as Legacy gives open paths no fill. Vertices are remapped
        // to a compact range because outline vertex indices can exceed the edge count.
        static void TessellateInterior(NativeArray<Vector3> vertices, NativeArray<ShadowEdge> edges,
                                       NativeArray<int> shapeStarts, NativeArray<bool> openRings,
                                       out NativeArray<float2> outVertices,
                                       out NativeArray<int> outIndices,
                                       out int outVertexCount, out int outIndexCount)
        {
            int edgeCount = edges.Length;
            var remap = new NativeArray<int>(vertices.Length, Allocator.Temp,
                                             NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < remap.Length; i++)
                remap[i] = -1;

            var tessInEdges = new NativeArray<int2>(edgeCount, Allocator.Temp,
                                                    NativeArrayOptions.UninitializedMemory);
            var compactVertices = new NativeArray<float2>(edgeCount, Allocator.Temp,
                                                          NativeArrayOptions.UninitializedMemory);
            int tessVertexCount = 0;
            int tessEdgeCount = 0;
            for (int s = 0; s < shapeStarts.Length; s++)
            {
                if (openRings.IsCreated && openRings[s])
                    continue;

                int start = shapeStarts[s];
                int n = RingLength(s, edgeCount, shapeStarts);
                int first = CompactVertex(vertices, edges[start].v0, remap, compactVertices, ref tessVertexCount);
                int a = first;
                for (int i = 0; i < n; i++)
                {
                    int b = i + 1 < n
                        ? CompactVertex(vertices, edges[start + i + 1].v0, remap, compactVertices, ref tessVertexCount)
                        : first;
                    tessInEdges[tessEdgeCount++] = new int2(a, b);
                    a = b;
                }
            }
            outVertexCount = 0;
            outIndexCount = 0;

            // Only open paths: there is nothing to fill, and UTess must not get an empty outline.
            if (tessEdgeCount == 0)
            {
                outVertices = default;
                outIndices = default;
                remap.Dispose();
                tessInEdges.Dispose();
                compactVertices.Dispose();
                return;
            }

            var tessInVertices = compactVertices.GetSubArray(0, tessVertexCount);
            var tessEdges = tessInEdges.GetSubArray(0, tessEdgeCount);

            outVertices = new NativeArray<float2>(tessEdgeCount * 4, Allocator.Persistent,
                                                  NativeArrayOptions.UninitializedMemory);
            outIndices = new NativeArray<int>(tessEdgeCount * 8, Allocator.Persistent,
                                              NativeArrayOptions.UninitializedMemory);
            var tessOutEdges = new NativeArray<int2>(tessEdgeCount * 4, Allocator.Temp,
                                                     NativeArrayOptions.UninitializedMemory);

#if USING_2DCOMMON
            UnityEngine.U2D.Common.UTess.ModuleHandle.Tessellate(
                Allocator.Temp, tessInVertices, tessEdges, ref outVertices, out outVertexCount,
                ref outIndices, out outIndexCount, ref tessOutEdges, out _, false);
#endif

            remap.Dispose();
            tessInEdges.Dispose();
            compactVertices.Dispose();
            tessOutEdges.Dispose();
        }

        static int CompactVertex(NativeArray<Vector3> vertices, int vertex, NativeArray<int> remap,
                                 NativeArray<float2> compactVertices, ref int compactCount)
        {
            if (remap[vertex] < 0)
            {
                Vector3 p = vertices[vertex];
                compactVertices[compactCount] = new float2(p.x, p.y);
                remap[vertex] = compactCount++;
            }
            return remap[vertex];
        }

        // ------------------------------------------------------------------------------------
        // Upload
        // ------------------------------------------------------------------------------------

        internal override void UploadMesh(ref Mesh mesh, in ShadowGeometryResult result)
        {
            if (mesh == null)
                mesh = new Mesh();

            if (!result.customVertices.IsCreated || result.customVertexCount == 0 ||
                !result.indices.IsCreated || result.indices.Length == 0)
            {
                mesh.Clear();
                return;
            }

            mesh.SetVertexBufferParams(result.customVertexCount, vertexLayout);

            // Reinterpret aliases the same allocation and shares its safety handle, so this view is
            // transient and must never be disposed -- ShadowMesh2D owns the float buffer.
            var typed = result.customVertices.Reinterpret<SoftShadowMeshVertex>(sizeof(float));
            mesh.SetVertexBufferData(typed, 0, 0, result.customVertexCount);

            mesh.SetIndexBufferParams(result.indices.Length, IndexFormat.UInt32);
            mesh.SetIndexBufferData(result.indices, 0, 0, result.indices.Length);

            // Bounds are deliberately left unset -- see the UUM-151894 note in
            // ShadowUtility.GenerateShadowMesh. Assigning them makes PS4 drop the draw, and
            // nothing consumes them.
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, result.indices.Length));
            mesh.subMeshCount = 1;
        }

#if UNITY_EDITOR
        internal override void DrawPreviewOutline(Mesh mesh, Matrix4x4 previewMat, float trimDistance)
        {
            if (mesh == null || mesh.vertexCount == 0)
                return;

            // Decodes this generator's own encoding: an outline edge is one joining two vertices
            // whose role is Outline. Every other role shares POSITION with its outline vertex, so
            // filtering on the role rather than the position is what keeps this from drawing the
            // whole soup.
            Vector3[] positions = mesh.vertices;
            Vector4[] tangents = mesh.tangents;
            int[] triangles = mesh.triangles;
            if (tangents == null || tangents.Length != positions.Length)
                return;

            Handles.color = Color.white;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int v0 = triangles[i], v1 = triangles[i + 1], v2 = triangles[i + 2];
                DrawIfOutlineEdge(positions, tangents, previewMat, v0, v1);
                DrawIfOutlineEdge(positions, tangents, previewMat, v1, v2);
                DrawIfOutlineEdge(positions, tangents, previewMat, v2, v0);
            }
        }

        static void DrawIfOutlineEdge(Vector3[] positions, Vector4[] tangents, Matrix4x4 previewMat,
                                      int a, int b)
        {
            if ((int)tangents[a].x != k_RoleOutline || (int)tangents[b].x != k_RoleOutline)
                return;
            if (positions[a] == positions[b])
                return;

            Handles.DrawAAPolyLine(4,
                new[] { previewMat.MultiplyPoint(positions[a]), previewMat.MultiplyPoint(positions[b]) });
        }
#endif
    }
}
