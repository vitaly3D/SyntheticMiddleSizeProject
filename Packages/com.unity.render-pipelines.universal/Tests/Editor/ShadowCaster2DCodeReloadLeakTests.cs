using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace UnityEditor.Rendering.Universal.Tests
{
    /// <summary>
    /// UUM-163595: a script recompile must not report the geometry buffers of a ShadowCaster2D in the
    /// scene as leaked Persistent allocations. The code reload runs the leak check at domain unload
    /// without running finalizers first, so buffers that only a finalizer frees are still allocated
    /// when the check runs.
    /// </summary>
    /// <remarks>
    /// These tests copy what a reload does to one caster, in the engine's order: the
    /// beforeAssemblyReload handler, OnDisable for every enabled behaviour, the backup's
    /// OnBeforeSerialize, then the leak check. They call ReleaseBeforeCodeReload on their own mesh
    /// only, never the global sweep, so no other caster in the Editor is touched.
    /// </remarks>
    [TestFixture]
    class ShadowCaster2DCodeReloadLeakTests
    {
        NativeLeakDetectionMode m_PreviousLeakDetectionMode;
        GameObject m_GameObject;

        static readonly Vector3[] k_SquareVertices =
        {
            new Vector3(-1, -1, 0), new Vector3(-1, 1, 0), new Vector3(1, 1, 0), new Vector3(1, -1, 0),
        };
        static readonly int[] k_SquareIndices = { 0, 1, 1, 2, 2, 3, 3, 0 };

        [SetUp]
        public void SetUp()
        {
            m_PreviousLeakDetectionMode = UnsafeUtility.GetLeakDetectionMode();

            // With stack traces, the log names the call that made each leaked allocation.
            UnsafeUtility.SetLeakDetectionMode(NativeLeakDetectionMode.EnabledWithStackTrace);

            // Run pending finalizers now, so none of them frees memory while the test counts.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            // Start counting from zero, as the Editor does once a domain has loaded.
            UnsafeUtility.ForgiveLeaks();
        }

        [TearDown]
        public void TearDown()
        {
            // A real reload drops the domain that holds this flag. Here the Editor goes on.
            ShadowMesh2D.s_ReleaseOnSerialize = false;

            if (m_GameObject != null)
                Object.DestroyImmediate(m_GameObject);

            UnsafeUtility.ForgiveLeaks();
            UnsafeUtility.SetLeakDetectionMode(m_PreviousLeakDetectionMode);
        }

        static bool HasGeometryBuffers(ShadowMesh2D shadowMesh)
        {
            const BindingFlags k_Private = BindingFlags.Instance | BindingFlags.NonPublic;
            var vertices = (NativeArray<ShadowUtility.ShadowMeshVertex>)typeof(ShadowMesh2D).GetField("m_NativeVertices", k_Private).GetValue(shadowMesh);
            var indices = (NativeArray<int>)typeof(ShadowMesh2D).GetField("m_NativeIndices", k_Private).GetValue(shadowMesh);
            var customVertices = (NativeArray<float>)typeof(ShadowMesh2D).GetField("m_NativeCustomVertices", k_Private).GetValue(shadowMesh);
            return vertices.IsCreated || indices.IsCreated || customVertices.IsCreated;
        }

        ShadowCaster2D CreateCaster()
        {
            m_GameObject = new GameObject("ShadowCaster2D");
            var shadowCaster = m_GameObject.AddComponent<ShadowCaster2D>();

            // These tests round-trip geometry through m_Vertices and m_Indices. A generator that
            // does not persist geometry, or a global override, leaves those arrays unset.
            Assume.That(Shadow2DGeometry.globalGeneratorOverride, Is.Null, "A global generator override is active.");
            Assume.That(ShadowGeometryGeneratorRegistry.Get(shadowCaster.m_ShadowMesh.activeGeneratorId).persistsGeometry, Is.True,
                "The project's shadow geometry generator does not persist geometry.");

            return shadowCaster;
        }

        // A reload deserializes the caster, and ShadowMesh2D.OnAfterDeserialize allocates its
        // geometry buffers. That is the call the leak in the ticket points to.
        static void SimulateRestore(ShadowCaster2D shadowCaster)
        {
            shadowCaster.OnBeforeSerialize();
            shadowCaster.OnAfterDeserialize();

            Assert.IsTrue(HasGeometryBuffers(shadowCaster.m_ShadowMesh), "The restore made no geometry buffers to free.");
            Assert.IsTrue(ShadowMesh2D.IsTrackedForCodeReload(shadowCaster.m_ShadowMesh),
                "A mesh that allocated in OnAfterDeserialize is not tracked for the code reload sweep.");
        }

        // The beforeAssemblyReload handler, for this caster's mesh only.
        static void ReleaseBeforeCodeReload(ShadowCaster2D shadowCaster)
        {
            ShadowMesh2D.ReleaseBeforeCodeReload(new[] { shadowCaster.m_ShadowMesh });

            Assert.IsTrue(ShadowMesh2D.s_ReleaseOnSerialize, "The release did not arm OnBeforeSerialize for the rest of the reload.");
            Assert.IsFalse(HasGeometryBuffers(shadowCaster.m_ShadowMesh), "The release left geometry buffers allocated.");
        }

        // The backup's OnBeforeSerialize, which comes after every beforeAssemblyReload subscriber
        // and every OnDisable.
        static void SimulateBackup(ShadowCaster2D shadowCaster)
        {
            shadowCaster.OnBeforeSerialize();

            // Checked on the mesh itself too, because CheckForLeaks counts the whole Editor.
            Assert.IsFalse(HasGeometryBuffers(shadowCaster.m_ShadowMesh), "The backup left geometry buffers allocated.");
        }

        // Then domainUnloadComplete runs this same check, with no finalizer pass before it.
        static void AssertNoLeaks()
        {
            int leaks = UnsafeUtility.CheckForLeaks();

            Assert.AreEqual(0, leaks,
                "ShadowCaster2D still holds Persistent allocations when the code reload checks for leaks.");
        }

        [Test]
        public void CodeReload_DoesNotReportShadowCaster2DGeometryAsLeaked()
        {
            var shadowCaster = CreateCaster();
            SimulateRestore(shadowCaster);

            ReleaseBeforeCodeReload(shadowCaster);

            // Before the domain unloads, the Editor disables every enabled behaviour
            // (CodeReloadSerialization::RemoveBehavioursFromManager) and then backs it up.
            shadowCaster.enabled = false;
            SimulateBackup(shadowCaster);

            // This also counts the mesh that Reset dropped when AddComponent ran.
            AssertNoLeaks();
        }

        [Test]
        public void CodeReload_DisabledCaster_DoesNotReportGeometryAsLeaked()
        {
            var shadowCaster = CreateCaster();

            // A caster that is disabled in the scene gets no OnDisable at reload, but its restore
            // still allocates.
            shadowCaster.enabled = false;
            SimulateRestore(shadowCaster);

            ReleaseBeforeCodeReload(shadowCaster);
            SimulateBackup(shadowCaster);

            AssertNoLeaks();
        }

        [Test]
        public void CodeReload_GeometryBuiltAfterTheRelease_IsFreedByTheBackup()
        {
            var shadowCaster = CreateCaster();
            SimulateRestore(shadowCaster);

            ReleaseBeforeCodeReload(shadowCaster);

            // A later beforeAssemblyReload subscriber (a scene save bakes casters) or a provider's
            // Disabled can build the shape again after the release.
            using (var vertices = new NativeArray<Vector3>(k_SquareVertices, Allocator.Temp))
            using (var indices = new NativeArray<int>(k_SquareIndices, Allocator.Temp))
                shadowCaster.m_ShadowMesh.SetShapeWithLines(vertices, indices, false);

            Assert.IsTrue(HasGeometryBuffers(shadowCaster.m_ShadowMesh), "SetShape made no geometry buffers to free.");

            // The backup's OnBeforeSerialize comes after all of that.
            shadowCaster.enabled = false;
            SimulateBackup(shadowCaster);

            AssertNoLeaks();
        }

        [Test]
        public void ReleaseBeforeCodeReload_KeepsTheUploadedMeshDrawing()
        {
            var shadowCaster = CreateCaster();

            Mesh mesh = shadowCaster.mesh;
            int vertexCount = mesh.vertexCount;
            Assert.Greater(vertexCount, 0, "The caster built an empty shadow mesh.");
            Assert.IsTrue(ShadowMesh2D.IsTrackedForCodeReload(shadowCaster.m_ShadowMesh),
                "A mesh that built its shape is not tracked for the code reload sweep.");

            ReleaseBeforeCodeReload(shadowCaster);

            Assert.AreSame(mesh, shadowCaster.mesh, "The release replaced the uploaded mesh.");
            Assert.AreEqual(vertexCount, shadowCaster.mesh.vertexCount, "The release changed the uploaded mesh.");
        }

        [Test]
        public void ReleaseBeforeCodeReload_ThenRoundTrip_RestoresTheSameGeometry()
        {
            var shadowCaster = CreateCaster();
            int vertexCount = shadowCaster.mesh.vertexCount;
            Assert.Greater(vertexCount, 0, "The caster built an empty shadow mesh.");

            ReleaseBeforeCodeReload(shadowCaster);

            // The backup finds no buffers, so it keeps the arrays the release wrote.
            shadowCaster.OnBeforeSerialize();

            // The new domain starts with the flag off and no uploaded mesh.
            ShadowMesh2D.s_ReleaseOnSerialize = false;
            shadowCaster.m_ShadowMesh.DestroyMesh();
            shadowCaster.OnAfterDeserialize();

            Assert.AreEqual(vertexCount, shadowCaster.mesh.vertexCount, "The geometry did not survive the release and the round trip.");
        }

        /// <summary>
        /// Real code reloads and a real Play Mode entry, so this also checks the
        /// beforeAssemblyReload wiring and the engine's order. It reads the leak report from the
        /// Editor log, because the check runs in the domain that is being dropped.
        /// </summary>
        /// <remarks>
        /// Locals and fields do not survive a domain reload in a test, so state that must cross one
        /// is kept in SessionState.
        /// </remarks>
        [TestFixture]
        internal class RealCodeReload
        {
            const string k_CasterName = "UUM-163595 ShadowCaster2D";
            const string k_MarkerKey = "UUM-163595.Marker";
            const string k_LeakDetectionModeKey = "UUM-163595.LeakDetectionMode";
            const string k_EnterPlayModeOptionsKey = "UUM-163595.EnterPlayModeOptionsEnabled";
            const int k_NotSaved = -1;
            const double k_LogTimeoutSeconds = 30;

            [TearDown]
            public void TearDown()
            {
                GameObject gameObject = GameObject.Find(k_CasterName);
                if (gameObject != null)
                    Object.DestroyImmediate(gameObject);

                int enterPlayModeOptionsEnabled = SessionState.GetInt(k_EnterPlayModeOptionsKey, k_NotSaved);
                if (enterPlayModeOptionsEnabled != k_NotSaved)
                    EditorSettings.enterPlayModeOptionsEnabled = enterPlayModeOptionsEnabled != 0;

                int leakDetectionMode = SessionState.GetInt(k_LeakDetectionModeKey, k_NotSaved);
                if (leakDetectionMode != k_NotSaved)
                    UnsafeUtility.SetLeakDetectionMode((NativeLeakDetectionMode)leakDetectionMode);

                SessionState.EraseInt(k_EnterPlayModeOptionsKey);
                SessionState.EraseInt(k_LeakDetectionModeKey);
                SessionState.EraseString(k_MarkerKey);
            }

            static void LogBeginMarker()
            {
                string marker = Guid.NewGuid().ToString("N");
                SessionState.SetString(k_MarkerKey, marker);
                Debug.Log(BeginMarker(marker));
            }

            static string BeginMarker(string marker) => $"UUM-163595 check begins {marker}";
            static string EndMarker(string marker) => $"UUM-163595 check ends {marker}";

            // The log text between the two markers, or null if the end marker has not been
            // written to the file yet.
            static string ReadLogBetweenMarkers(string marker)
            {
                string text;
                using (var stream = new FileStream(Application.consoleLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                    text = reader.ReadToEnd();

                int begin = text.IndexOf(BeginMarker(marker), StringComparison.Ordinal);
                if (begin < 0)
                    return null;

                int end = text.IndexOf(EndMarker(marker), begin, StringComparison.Ordinal);
                if (end < 0)
                    return null;

                return text.Substring(begin, end - begin).Replace("\r\n", "\n");
            }

            static readonly string[] k_LeakHeaders = { "leak(s) from callstack", "leak at address", "Leak Detected" };

            static int NextLeakHeader(string log, int from)
            {
                int next = -1;
                foreach (string header in k_LeakHeaders)
                {
                    int index = log.IndexOf(header, from, StringComparison.Ordinal);
                    if (index >= 0 && (next < 0 || index < next))
                        next = index;
                }

                return next;
            }

            // Each leak stack runs from its header to the next header or the next blank line.
            static void AssertNoShadowGeometryLeaks(string log, string when)
            {
                var offending = new List<string>();
                int start = NextLeakHeader(log, 0);
                while (start >= 0)
                {
                    int next = NextLeakHeader(log, start + 1);
                    int blankLine = log.IndexOf("\n\n", start, StringComparison.Ordinal);
                    int end = next < 0 ? log.Length : next;
                    if (blankLine >= 0 && blankLine < end)
                        end = blankLine;

                    string stack = log.Substring(start, end - start);
                    if (stack.Contains("ShadowMesh2D") || stack.Contains("ShadowUtility"))
                        offending.Add(stack);

                    start = next;
                }

                Assert.IsEmpty(offending, $"{when} reported ShadowCaster2D geometry as leaked:\n{string.Join("\n\n", offending)}");
            }

            [UnityTest]
            [Timeout(600000)]
            public IEnumerator CodeReloadsAndPlayModeEntry_DoNotReportShadowCaster2DGeometryAsLeaked()
            {
                if (string.IsNullOrEmpty(Application.consoleLogPath) || !File.Exists(Application.consoleLogPath))
                    Assert.Ignore("This test reads the leak report from the Editor log, and this Editor writes none.");

                // CLILeakDetectionSwapper applies this variable again on every domain load, so the
                // mode this test sets would not hold across the reloads.
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UNITY_JOBS_NATIVE_LEAK_DETECTION_MODE")))
                    Assert.Ignore("UNITY_JOBS_NATIVE_LEAK_DETECTION_MODE resets the leak detection mode on every domain load.");

                SessionState.SetInt(k_LeakDetectionModeKey, (int)UnsafeUtility.GetLeakDetectionMode());
                SessionState.SetInt(k_EnterPlayModeOptionsKey, EditorSettings.enterPlayModeOptionsEnabled ? 1 : 0);

                // The mode is native state, so it holds across the reloads. Changing it forgives
                // older allocations, and so does the call after it, so only this test's count.
                UnsafeUtility.SetLeakDetectionMode(NativeLeakDetectionMode.EnabledWithStackTrace);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                UnsafeUtility.ForgiveLeaks();

                new GameObject(k_CasterName).AddComponent<ShadowCaster2D>();

                // The first reload drops the caster that AddComponent built. The second one is the
                // ticket's case: the caster was restored, so it allocated in OnAfterDeserialize.
                LogBeginMarker();
                EditorUtility.RequestScriptReload();
                yield return new WaitForDomainReload();

                Assert.IsNotNull(GameObject.Find(k_CasterName), "The caster did not survive the first code reload.");
                Assert.AreEqual(NativeLeakDetectionMode.EnabledWithStackTrace, UnsafeUtility.GetLeakDetectionMode());
                EditorUtility.RequestScriptReload();
                yield return new WaitForDomainReload();

                {
                    string marker = SessionState.GetString(k_MarkerKey, null);
                    Assert.IsNotNull(marker, "The log marker was lost across the code reloads.");
                    Debug.Log(EndMarker(marker));

                    string log = null;
                    double deadline = EditorApplication.timeSinceStartup + k_LogTimeoutSeconds;
                    while ((log = ReadLogBetweenMarkers(marker)) == null && EditorApplication.timeSinceStartup < deadline)
                        yield return null;

                    Assert.IsNotNull(log, "The Editor log never showed the end marker.");
                    AssertNoShadowGeometryLeaks(log, "A code reload");
                }

                // Entering Play Mode with domain reload on is a code reload too.
                Assert.IsNotNull(GameObject.Find(k_CasterName), "The caster did not survive the second code reload.");
                EditorSettings.enterPlayModeOptionsEnabled = false;
                LogBeginMarker();
                yield return new EnterPlayMode();
                yield return new ExitPlayMode();

                {
                    string marker = SessionState.GetString(k_MarkerKey, null);
                    Assert.IsNotNull(marker, "The log marker was lost across the Play Mode entry.");
                    Debug.Log(EndMarker(marker));

                    string log = null;
                    double deadline = EditorApplication.timeSinceStartup + k_LogTimeoutSeconds;
                    while ((log = ReadLogBetweenMarkers(marker)) == null && EditorApplication.timeSinceStartup < deadline)
                        yield return null;

                    Assert.IsNotNull(log, "The Editor log never showed the end marker.");
                    AssertNoShadowGeometryLeaks(log, "Entering Play Mode with domain reload");
                }
            }
        }
    }
}
