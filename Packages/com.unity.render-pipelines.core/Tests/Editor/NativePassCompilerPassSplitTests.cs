using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Unity.Scripting.LifecycleManagement;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.NativeRenderPassCompiler;
using UnityEngine.TestTools;

namespace UnityEngine.Rendering.Tests
{
    // Records whether the hook PassSplitControllerRegistry recommends for registering controllers runs before tests do.
    // It deliberately does not register anything, that would add controllers to every RenderGraph of the other tests.
    static partial class PassSplitRegistrationHookProbe
    {
        [NoAutoStaticsCleanup]
        internal static int codeInitializingCallCount;

        [OnCodeInitializing]
        static void OnCodeInitializing() => codeInitializingCallCount++;
    }

    class NativePassCompilerPassSplitTests
    {
        // Calls received by every test controller, in order
        static readonly List<string> s_Events = new List<string>();

        static readonly Recorder s_GCAllocRecorder = Recorder.Get("GC.Alloc");

        class PassSplitTestPassData
        {
            public TextureHandle[] textures = new TextureHandle[8];
        }

        // Shared base holding the configuration of a test controller. The statics live per closed generic type, so
        // every derived controller gets its own independent configuration and recording.
        class TestPassSplitController<T> : IPassSplitController where T : TestPassSplitController<T>
        {
            public static Func<RenderGraph, bool> isActive;
            public static Action<NativePassMergeInfo, NativePassSplitBuilder> split;
            public static Action endSplit;
            public static int policyHash;

            public static int splitCallCount;
            public static readonly List<int> observedSubPassCounts = new List<int>();
            public static readonly List<int> observedGraphPassCounts = new List<int>();
            public static readonly List<int> observedNativePassIndices = new List<int>();
            public static readonly List<int> observedNativePassCounts = new List<int>();

            public static void Reset()
            {
                isActive = null;
                split = null;
                endSplit = null;
                policyHash = 0;
                splitCallCount = 0;
                observedSubPassCounts.Clear();
                observedGraphPassCounts.Clear();
                observedNativePassIndices.Clear();
                observedNativePassCounts.Clear();
            }

            public bool IsActive(RenderGraph renderGraph) => isActive == null || isActive(renderGraph);

            public void BeginSplit(int nativePassCount) => s_Events.Add($"{typeof(T).Name}.BeginSplit({nativePassCount})");

            public void EndSplit()
            {
                s_Events.Add($"{typeof(T).Name}.EndSplit");
                endSplit?.Invoke();
            }

            public void SplitNativePass(in NativePassMergeInfo mergedPass, in NativePassSplitBuilder splits)
            {
                s_Events.Add($"{typeof(T).Name}.SplitNativePass({mergedPass.nativePassIndex})");
                splitCallCount++;
                observedSubPassCounts.Add(mergedPass.subPassCount);
                observedGraphPassCounts.Add(mergedPass.graphPassCount);
                observedNativePassIndices.Add(mergedPass.nativePassIndex);
                observedNativePassCounts.Add(mergedPass.nativePassCount);
                split?.Invoke(mergedPass, splits);
            }

            public int GetPolicyHash() => policyHash;
        }

        class ControllerA : TestPassSplitController<ControllerA>
        {
        }

        class ControllerB : TestPassSplitController<ControllerB>
        {
        }

        class ControllerC : TestPassSplitController<ControllerC>
        {
        }

        class TestRenderTargets
        {
            public TextureHandle depth;
            public TextureHandle[] colors = new TextureHandle[8];
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            NativePassCompiler.s_ForceGenerateAuditsForTests = true;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            NativePassCompiler.s_ForceGenerateAuditsForTests = false;
        }

        [SetUp]
        public void SetUp()
        {
            // Core tests also run in URP projects, whose global settings enable compilation caching
            RenderGraph.s_EnableCompilationCachingForTests = false;

            PassSplitControllerRegistry.Clear();
            ControllerA.Reset();
            ControllerB.Reset();
            ControllerC.Reset();
            s_Events.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            // Unregisters the graphs and releases the compiler's persistent native allocations, also when a test threw
            foreach (var renderGraph in m_RenderGraphs)
            {
                // The tests record and compile without ending the recording
                renderGraph.RenderGraphState = RenderGraphState.Idle;
                renderGraph.Cleanup();
            }
            m_RenderGraphs.Clear();

            PassSplitControllerRegistry.Clear();
            ControllerA.Reset();
            ControllerB.Reset();
            ControllerC.Reset();
            s_Events.Clear();
            RenderGraph.s_EnableCompilationCachingForTests = null;
            NativePassCompiler.s_SupportsMemorylessTexturesOverride = null;
        }

        readonly List<RenderGraph> m_RenderGraphs = new List<RenderGraph>();

        RenderGraph CreateRenderGraph()
        {
            var renderGraph = new RenderGraph();
            m_RenderGraphs.Add(renderGraph);
            return renderGraph;
        }

        class ThrowingPassSplitController : IPassSplitController
        {
            public bool IsActive(RenderGraph renderGraph) => throw new InvalidOperationException("IsActive failed on purpose");

            public void SplitNativePass(in NativePassMergeInfo mergedPass, in NativePassSplitBuilder splits)
            {
            }

            public int GetPolicyHash() => 0;
        }

        static TextureDesc SimpleTextureDesc(string name, GraphicsFormat format)
        {
            var desc = new TextureDesc(1024, 768);
            desc.msaaSamples = MSAASamples.None;
            desc.format = format;
            desc.name = name;
            return desc;
        }

        static TestRenderTargets CreateRenderTargets(RenderGraph g)
        {
            var result = new TestRenderTargets();
            result.depth = g.CreateTexture(SimpleTextureDesc("SplitTestDepth", GraphicsFormat.D24_UNorm));
            for (int i = 0; i < result.colors.Length; ++i)
                result.colors[i] = g.CreateTexture(SimpleTextureDesc("SplitTestColor" + i, GraphicsFormat.R8G8B8A8_UNorm));

            return result;
        }

        // Records numPasses raster passes that all merge into a single native render pass, alternating between one
        // and two color attachments so that every graph pass also opens its own native subpass.
        static void AddOneSubPassPerGraphPass(RenderGraph g, TestRenderTargets targets, int numPasses, string namePrefix = "Pass")
        {
            for (int i = 0; i < numPasses; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>(namePrefix + i, out _))
                {
                    builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                    builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                    if ((i & 1) == 1)
                        builder.SetRenderAttachment(targets.colors[1], 1, AccessFlags.Write);

                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }
        }

        static void AddComputePass(RenderGraph g, TextureHandle texture, string name = "ComputePass")
        {
            using (var builder = g.AddComputePass<PassSplitTestPassData>(name, out _))
            {
                builder.UseTexture(texture, AccessFlags.ReadWrite);
                builder.SetRenderFunc((PassSplitTestPassData data, ComputeGraphContext context) => { });
                builder.AllowPassCulling(false);
            }
        }

        static List<NativePassData> Compile(RenderGraph g)
        {
            var result = g.CompileNativeRenderGraph(g.ComputeGraphHash());
            return result.contextData.GetNativePasses();
        }

        [Test]
        public void RecommendedRegistrationHookRunsBeforeTests()
        {
            Assert.Greater(PassSplitRegistrationHookProbe.codeInitializingCallCount, 0,
                "[OnCodeInitializing] did not run after scripts were loaded, so it cannot be recommended for registering controllers.");
        }

        [Test]
        public void RegisteringATypeTwiceIsIgnored()
        {
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            // As happens when registering from code that runs on every Play mode entry
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            Assert.AreEqual(2, PassSplitControllerRegistry.count);

            // The first registration keeps its place in the evaluation order
            var controllers = PassSplitControllerRegistry.CreateControllers();
            Assert.IsInstanceOf<ControllerA>(controllers[0]);
            Assert.IsInstanceOf<ControllerB>(controllers[1]);

            // Clearing forgets the types too, so they can be registered again
            PassSplitControllerRegistry.Clear();
            PassSplitControllerRegistry.Register<ControllerA>();
            Assert.AreEqual(1, PassSplitControllerRegistry.count);
        }

        [Test]
        public void UnregisteringATypeKeepsTheOthersInOrder()
        {
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();
            PassSplitControllerRegistry.Register<ControllerC>();

            Assert.IsTrue(PassSplitControllerRegistry.Unregister<ControllerB>());
            Assert.IsFalse(PassSplitControllerRegistry.Unregister<ControllerB>(), "A type that is not registered cannot be unregistered.");

            var controllers = PassSplitControllerRegistry.CreateControllers();
            Assert.AreEqual(2, controllers.Count);
            Assert.IsInstanceOf<ControllerA>(controllers[0]);
            Assert.IsInstanceOf<ControllerC>(controllers[1]);

            // Registering it again puts it last
            PassSplitControllerRegistry.Register<ControllerB>();
            Assert.IsInstanceOf<ControllerB>(PassSplitControllerRegistry.CreateControllers()[2]);
        }

        [Test]
        public void UnregisteringDoesNotAffectExistingRenderGraphs()
        {
            PassSplitControllerRegistry.Register<ControllerA>();
            var existing = CreateRenderGraph();

            PassSplitControllerRegistry.Unregister<ControllerA>();
            var created = CreateRenderGraph();

            Assert.AreEqual(1, existing.m_ActivePassSplitControllers.Count);
            Assert.AreEqual(0, created.m_ActivePassSplitControllers.Count);
        }

        [Test]
        public void ControllerRegistration()
        {
            Assert.AreEqual(0, PassSplitControllerRegistry.count);

            PassSplitControllerRegistry.Register<ControllerA>();
            Assert.AreEqual(1, PassSplitControllerRegistry.count);

            var controllers = PassSplitControllerRegistry.CreateControllers();
            Assert.AreEqual(1, controllers.Count);
            Assert.IsInstanceOf<ControllerA>(controllers[0]);

            // A new instance is created per call, so per RenderGraph
            var otherControllers = PassSplitControllerRegistry.CreateControllers();
            Assert.AreNotSame(controllers[0], otherControllers[0]);

            PassSplitControllerRegistry.Clear();
            Assert.AreEqual(0, PassSplitControllerRegistry.count);
            Assert.AreEqual(0, PassSplitControllerRegistry.CreateControllers().Count);
        }

        [Test]
        public void IsActiveFiltersControllers()
        {
            ControllerA.isActive = _ => true;
            ControllerB.isActive = _ => false;

            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();

            Assert.AreEqual(1, g.m_ActivePassSplitControllers.Count);
            Assert.IsInstanceOf<ControllerA>(g.m_ActivePassSplitControllers[0]);
        }

        [Test]
        public void NoControllersIsANoOp()
        {
            var reference = CreateRenderGraph();
            var referenceTargets = CreateRenderTargets(reference);
            AddOneSubPassPerGraphPass(reference, referenceTargets, 4);
            var referencePasses = Compile(reference);

            // Same graph, but with a controller that never requests a cut
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);
            var passes = Compile(g);

            Assert.AreEqual(referencePasses.Count, passes.Count);
            for (int i = 0; i < passes.Count; ++i)
            {
                Assert.AreEqual(referencePasses[i].numGraphPasses, passes[i].numGraphPasses);
                Assert.AreEqual(referencePasses[i].numNativeSubPasses, passes[i].numNativeSubPasses);
                Assert.AreEqual(referencePasses[i].attachments.size, passes[i].attachments.size);
                Assert.AreEqual(referencePasses[i].breakAudit.reason, passes[i].breakAudit.reason);
            }
        }

        [Test]
        public void OnlyMergedPassesAreReviewed()
        {
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            AddOneSubPassPerGraphPass(g, targets, 3);

            // Breaks the merge, so what follows is a stand-alone native render pass
            AddComputePass(g, targets.colors[0]);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("StandAlonePass", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.ReadWrite);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(1, ControllerA.splitCallCount);
            Assert.AreEqual(new[] { 3 }, ControllerA.observedGraphPassCounts.ToArray());

            // The ordinal covers every native render pass, including the ones that are not reviewed
            Assert.AreEqual(new[] { 0 }, ControllerA.observedNativePassIndices.ToArray());
            Assert.AreEqual(new[] { 2 }, ControllerA.observedNativePassCounts.ToArray());
        }

        [Test]
        public void SplitBeforeSubPassBreaksNativePass()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(2, passes[0].numGraphPasses);
            Assert.AreEqual(2, passes[0].numNativeSubPasses);
            Assert.AreEqual(2, passes[1].numGraphPasses);
            Assert.AreEqual(2, passes[1].numNativeSubPasses);
        }

        [Test]
        public void SplitAfterSubPassBreaksNativePass()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitAfterSubPass(mergedPass.GetSubPass(0));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(1, passes[0].numGraphPasses);
            Assert.AreEqual(3, passes[1].numGraphPasses);
        }

        [Test]
        public void SplitBeforeGraphPassCutsInsideASubPass()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeGraphPass(mergedPass.GetGraphPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            // Two passes with identical attachments fold into a single native subpass
            for (int i = 0; i < 2; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass" + i, out _))
                {
                    builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                    builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }

            var passes = Compile(g);

            Assert.AreEqual(1, ControllerA.splitCallCount);
            Assert.AreEqual(new[] { 1 }, ControllerA.observedSubPassCounts.ToArray());

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(1, passes[0].numGraphPasses);
            Assert.AreEqual(1, passes[0].numNativeSubPasses);
            Assert.AreEqual(1, passes[1].numGraphPasses);
            Assert.AreEqual(1, passes[1].numNativeSubPasses);
        }

        [Test]
        public void TrailingStateOnlyPassStaysWithPreviousGroup()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            // No attachments at all, this one only records state
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("StateOnlyPass", out _))
            {
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[1], 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);

            // Pass0 plus the state only pass
            Assert.AreEqual(2, passes[0].numGraphPasses);
            Assert.AreEqual(1, passes[0].numNativeSubPasses);
            Assert.AreEqual(1, passes[1].numGraphPasses);
            Assert.AreEqual(1, passes[1].numNativeSubPasses);
        }

        [Test]
        public void RepeatedAndSharedCutsProduceASingleBreak()
        {
            ControllerA.split = (mergedPass, splits) =>
            {
                var subPass = mergedPass.GetSubPass(2);
                splits.SplitBeforeSubPass(subPass);
                splits.SplitBeforeSubPass(subPass);
                splits.SplitAfterSubPass(mergedPass.GetSubPass(1));
            };

            // A second controller asking for the very same cut must not change anything
            ControllerB.split = (mergedPass, splits) =>
            {
                if (mergedPass.subPassCount > 2)
                    splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            };

            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(2, passes[0].numGraphPasses);
            Assert.AreEqual(2, passes[1].numGraphPasses);
            Assert.AreEqual(0, passes[0].breakAudit.userPolicyControllerIndex);
        }

        [Test]
        public void SplitBeforeFirstAndAfterLastSubPassAreNoOps()
        {
            ControllerA.split = (mergedPass, splits) =>
            {
                splits.SplitBeforeSubPass(mergedPass.GetSubPass(0));
                splits.SplitAfterSubPass(mergedPass.GetSubPass(mergedPass.subPassCount - 1));
                splits.SplitBeforeGraphPass(mergedPass.GetGraphPass(0));
                splits.SplitAfterGraphPass(mergedPass.GetGraphPass(mergedPass.graphPassCount - 1));
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            Assert.AreEqual(1, passes.Count);
            Assert.AreEqual(4, passes[0].numGraphPasses);
            Assert.AreEqual(PassBreakReason.EndOfGraph, passes[0].breakAudit.reason);
        }

        [Test]
        public void InfoStructFromAnotherNativePassIsRejected()
        {
            SubPassMergeInfo? cached = null;
            ControllerA.split = (mergedPass, splits) =>
            {
                if (cached == null)
                {
                    cached = mergedPass.GetSubPass(0);
                    return;
                }

                // Belongs to the previous native render pass and to an earlier callback
                splits.SplitBeforeSubPass(cached.Value);
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            AddOneSubPassPerGraphPass(g, targets, 2, "First");
            AddComputePass(g, targets.colors[0]);
            AddOneSubPassPerGraphPass(g, targets, 2, "Second");

            Assert.Throws<InvalidOperationException>(() => Compile(g));
        }

        [Test]
        public void ControllersSeeTheGroupingProducedByEarlierControllers()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            Assert.AreEqual(2, passes.Count);

            // A saw the phase 1 grouping, B saw the two groups A produced
            Assert.AreEqual(new[] { 4 }, ControllerA.observedSubPassCounts.ToArray());
            Assert.AreEqual(new[] { 2, 2 }, ControllerB.observedSubPassCounts.ToArray());
            Assert.AreEqual(new[] { 2, 2 }, ControllerB.observedNativePassCounts.ToArray());
            Assert.AreEqual(new[] { 0, 1 }, ControllerB.observedNativePassIndices.ToArray());
        }

        [Test]
        public void CompositionSatisfiesEveryControllerPolicy([Values(false, true)] bool reverseRegistrationOrder)
        {
            // Cap the number of subpasses per native render pass at two
            Action<NativePassMergeInfo, NativePassSplitBuilder> capSubPasses = (mergedPass, splits) =>
            {
                for (int i = 2; i < mergedPass.subPassCount; i += 2)
                    splits.SplitBeforeSubPass(mergedPass.GetSubPass(i));
            };

            // Give the subpass holding Pass2 a native render pass of its own
            Action<NativePassMergeInfo, NativePassSplitBuilder> isolatePass2 = (mergedPass, splits) =>
            {
                foreach (var subPass in mergedPass.subPasses)
                {
                    var isolate = false;
                    foreach (var graphPass in subPass.graphPasses)
                    {
                        if (graphPass.name != "Pass2")
                            continue;

                        isolate = true;
                        break;
                    }

                    if (!isolate)
                        continue;

                    splits.SplitBeforeSubPass(subPass);
                    splits.SplitAfterSubPass(subPass);
                }
            };

            ControllerA.split = reverseRegistrationOrder ? isolatePass2 : capSubPasses;
            ControllerB.split = reverseRegistrationOrder ? capSubPasses : isolatePass2;

            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            // Both policies hold: no group has more than two subpasses and Pass2 sits on its own
            Assert.AreEqual(3, passes.Count);
            Assert.AreEqual(2, passes[0].numGraphPasses);
            Assert.AreEqual(1, passes[1].numGraphPasses);
            Assert.AreEqual(1, passes[2].numGraphPasses);

            foreach (var pass in passes)
                Assert.LessOrEqual(pass.numNativeSubPasses, 2);
        }

        [Test]
        public void UserPolicySplitIsRecordedInTheAuditAndNamesTheController()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var compiler = g.CompileNativeRenderGraph(g.ComputeGraphHash());
            var passes = compiler.contextData.GetNativePasses();

            Assert.AreEqual(2, passes.Count);
            Assert.AreEqual(PassBreakReason.UserPolicySplit, passes[0].breakAudit.reason);
            Assert.AreEqual(0, passes[0].breakAudit.userPolicyControllerIndex);
            Assert.AreEqual(PassBreakReason.EndOfGraph, passes[1].breakAudit.reason);

            var message = NativePassCompiler.MakePassBreakInfoMessage(compiler.contextData, passes[0]);
            Assert.IsTrue(message.Contains(nameof(ControllerA)), $"Expected the break message to name the controller, got: {message}");
        }

        [Test]
        public void PassCompatibilityMessageNamesTheControllersThatSeparatedThePasses()
        {
            // A cuts the first native render pass before Pass1, B then cuts what remains before Pass2
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            ControllerB.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            // Pass0 | Pass1 | Pass2 Pass3
            var ctx = g.CompileNativeRenderGraph(g.ComputeGraphHash()).contextData;
            Assert.AreEqual(3, ctx.GetNativePasses().Count);

            // Next to each other, separated by A
            var adjacentMessage = MakeMergeMessage(ctx, 0, 1);
            StringAssert.Contains($"pass split controller <b>{nameof(ControllerA)}</b>", adjacentMessage);
            StringAssert.DoesNotContain(nameof(ControllerB), adjacentMessage);

            // Further apart, every boundary in between is a controller split, by A and then by B
            var fartherMessage = MakeMergeMessage(ctx, 0, 3);
            StringAssert.Contains($"pass split controllers <b>{nameof(ControllerA)}, {nameof(ControllerB)}</b>", fartherMessage);
        }

        [Test]
        public void PassCompatibilityMessageIgnoresControllersWhenTheCompilerAlsoSeparatesThePasses()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 2);
            AddComputePass(g, targets.colors[0]);
            AddOneSubPassPerGraphPass(g, targets, 1, "After");

            // Pass0 | Pass1 || ComputePass || After0
            var ctx = g.CompileNativeRenderGraph(g.ComputeGraphHash()).contextData;
            Assert.AreEqual(3, ctx.GetNativePasses().Count);

            StringAssert.Contains(nameof(ControllerA), MakeMergeMessage(ctx, 0, 1));

            // The compute pass breaks the native render pass on its own, the controller is not why these are apart
            var message = MakeMergeMessage(ctx, 0, 3);
            StringAssert.DoesNotContain(nameof(ControllerA), message);
            StringAssert.Contains("not recorded consecutively", message);
        }

        // The message the Render Graph Viewer shows for two passes, which reports raw compatibility and ignores the
        // controllers, so the passes are expected to be compatible
        static string MakeMergeMessage(CompilerContextData ctx, int prevGraphPassId, int graphPassId)
        {
            var prevPass = ctx.passData[prevGraphPassId];
            var pass = ctx.passData[graphPassId];
            var mergeResult = NativePassData.CanMerge(ctx, prevPass.nativePassIndex, pass.passId);
            Assert.AreEqual(PassBreakReason.Merged, mergeResult.reason, $"Pass {graphPassId} cannot merge with pass {prevGraphPassId}.");

            return NativePassCompiler.MakePassMergeMessage(ctx, pass, prevPass, mergeResult);
        }

        [Test]
        public void LoadAndStoreActionsFollowTheSplit()
        {
            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachment(targets.colors[1], 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var mergedPasses = Compile(g);
            Assert.AreEqual(1, mergedPasses.Count);

            // Same graph, now split between the two passes
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var splitGraph = CreateRenderGraph();
            var splitTargets = CreateRenderTargets(splitGraph);

            using (var builder = splitGraph.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(splitTargets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(splitTargets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = splitGraph.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(splitTargets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(splitTargets.colors[0], 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachment(splitTargets.colors[1], 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var passes = Compile(splitGraph);

            Assert.AreEqual(2, passes.Count);

            // Depth is always attachment 0, the shared color target follows it
            var firstColor = passes[0].attachments[1];
            var secondColor = passes[1].attachments[1];

            Assert.AreNotEqual(RenderBufferStoreAction.DontCare, firstColor.storeAction,
                "The first group has to store the color target now that a later native render pass reads it.");
            Assert.AreEqual(RenderBufferLoadAction.Load, secondColor.loadAction,
                "The second group has to load the color target written by the first one.");
            Assert.IsFalse(firstColor.memoryless);
            Assert.IsFalse(secondColor.memoryless);
        }

        [Test]
        public void PolicyHashInvalidatesTheGraphHash()
        {
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            ControllerA.policyHash = 0;
            var hashBefore = g.ComputeGraphHash();

            ControllerA.policyHash = 17;
            var hashAfter = g.ComputeGraphHash();

            Assert.AreNotEqual(hashBefore, hashAfter);

            ControllerA.policyHash = 0;
            Assert.AreEqual(hashBefore, g.ComputeGraphHash());
        }

        [Test]
        public void PolicyHashChangeRecompilesACachedGraph()
        {
            var previous = RenderGraph.s_EnableCompilationCachingForTests;
            RenderGraph.s_EnableCompilationCachingForTests = true;

            try
            {
                ControllerA.split = (mergedPass, splits) =>
                {
                    if (ControllerA.policyHash != 0)
                        splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
                };
                PassSplitControllerRegistry.Register<ControllerA>();

                var g = CreateRenderGraph();
                var targets = CreateRenderTargets(g);
                AddOneSubPassPerGraphPass(g, targets, 4);

                Assert.AreEqual(1, Compile(g).Count);

                ControllerA.policyHash = 1;
                Assert.AreEqual(2, Compile(g).Count, "Changing the policy hash has to invalidate the cached compilation.");
            }
            finally
            {
                RenderGraph.s_EnableCompilationCachingForTests = previous;
            }
        }

        [Test]
        public void NativePassMergeInfoReflectsTheMergedState()
        {
            var subPassCount = 0;
            var graphPassCount = 0;
            var attachmentCount = 0;
            var width = 0;
            var height = 0;
            var samples = 0;
            var hasDepth = false;

            ControllerA.split = (mergedPass, splits) =>
            {
                subPassCount = mergedPass.subPassCount;
                graphPassCount = mergedPass.graphPassCount;
                attachmentCount = mergedPass.attachmentCount;
                width = mergedPass.width;
                height = mergedPass.height;
                samples = mergedPass.samples;
                hasDepth = mergedPass.hasDepth;
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 3);

            var passes = Compile(g);

            Assert.AreEqual(1, passes.Count);
            Assert.AreEqual(passes[0].numNativeSubPasses, subPassCount);
            Assert.AreEqual(passes[0].numGraphPasses, graphPassCount);
            Assert.AreEqual(passes[0].attachments.size, attachmentCount);
            Assert.AreEqual(3, graphPassCount);
            Assert.AreEqual(3, attachmentCount);
            Assert.AreEqual(1024, width);
            Assert.AreEqual(768, height);
            Assert.AreEqual(1, samples);
            Assert.IsTrue(hasDepth);
        }

        [Test]
        public void SubPassMergeInfoReflectsThePassSetup()
        {
            var colorCounts = new List<int>();
            var inputCounts = new List<int>();
            var graphPassCounts = new List<int>();
            var subPassIndices = new List<int>();
            var hasDepth = new List<bool>();
            var isDepthReadOnly = new List<bool>();

            ControllerA.split = (mergedPass, splits) =>
            {
                foreach (var subPass in mergedPass.subPasses)
                {
                    colorCounts.Add(subPass.colorAttachmentCount);
                    inputCounts.Add(subPass.inputAttachmentCount);
                    graphPassCounts.Add(subPass.graphPassCount);
                    subPassIndices.Add(subPass.subPassIndex);
                    hasDepth.Add(subPass.hasDepth);
                    isDepthReadOnly.Add(subPass.isDepthReadOnly);
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            // One color attachment, written twice so both passes fold into the same subpass
            for (int i = 0; i < 2; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Write" + i, out _))
                {
                    builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                    builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }

            // Framebuffer fetch of the previous color attachment, with read only depth
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Fetch", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Read);
                builder.SetRenderAttachment(targets.colors[1], 0, AccessFlags.Write);
                builder.SetInputAttachment(targets.colors[0], 0, AccessFlags.Read);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var passes = Compile(g);

            Assert.AreEqual(1, passes.Count);
            Assert.AreEqual(2, passes[0].numNativeSubPasses);

            Assert.AreEqual(new[] { 0, 1 }, subPassIndices.ToArray());
            Assert.AreEqual(new[] { 1, 1 }, colorCounts.ToArray());
            Assert.AreEqual(new[] { 0, 1 }, inputCounts.ToArray());
            Assert.AreEqual(new[] { 2, 1 }, graphPassCounts.ToArray());
            Assert.AreEqual(new[] { true, true }, hasDepth.ToArray());
            Assert.AreEqual(new[] { false, true }, isDepthReadOnly.ToArray());
        }

        [Test]
        public void GraphPassMergeInfoReflectsThePassSetup()
        {
            var names = new List<string>();
            var graphPassIndices = new List<int>();
            var subPassIndices = new List<int>();
            var colorCounts = new List<int>();
            var fragmentInputCounts = new List<int>();
            var sizes = new List<int>();
            var hasDepth = new List<bool>();

            ControllerA.split = (mergedPass, splits) =>
            {
                foreach (var graphPass in mergedPass.graphPasses)
                {
                    names.Add(graphPass.name);
                    graphPassIndices.Add(graphPass.graphPassIndex);
                    subPassIndices.Add(graphPass.subPassIndex);
                    colorCounts.Add(graphPass.colorAttachmentCount);
                    fragmentInputCounts.Add(graphPass.fragmentInputCount);
                    sizes.Add(graphPass.width);
                    sizes.Add(graphPass.height);
                    hasDepth.Add(graphPass.hasDepth);
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[1], 0, AccessFlags.Write);
                builder.SetInputAttachment(targets.colors[0], 0, AccessFlags.Read);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            // Trailing pass without any attachments, it folds into whichever subpass was open
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("StateOnlyPass", out _))
            {
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var passes = Compile(g);

            Assert.AreEqual(1, passes.Count);
            Assert.AreEqual(3, passes[0].numGraphPasses);

            Assert.AreEqual(new[] { "Pass0", "Pass1", "StateOnlyPass" }, names.ToArray());
            Assert.AreEqual(new[] { 0, 1, 2 }, graphPassIndices.ToArray());
            Assert.AreEqual(new[] { 0, 1, 1 }, subPassIndices.ToArray());
            Assert.AreEqual(new[] { 1, 1, 0 }, colorCounts.ToArray());
            Assert.AreEqual(new[] { 0, 1, 0 }, fragmentInputCounts.ToArray());
            Assert.AreEqual(new[] { 1024, 768, 1024, 768, 0, 0 }, sizes.ToArray());
            Assert.AreEqual(new[] { true, true, false }, hasDepth.ToArray());

            // A pass that only records state is recognisable from its attachment counts
            Assert.AreEqual(0, colorCounts[2]);
            Assert.AreEqual(0, fragmentInputCounts[2]);
            Assert.IsFalse(hasDepth[2]);
        }

        [Test]
        public void ResourceMergeInfoReflectsTheResourceSetup()
        {
            string depthName = null;
            string colorName = null;
            string inputName = null;
            var depthFormat = GraphicsFormat.None;
            var colorFormat = GraphicsFormat.None;
            var colorAccess = (AccessFlags)0;
            var colorWidth = 0;
            var colorSamples = 0;
            var colorImported = true;
            var colorIsBackBuffer = true;

            ControllerA.split = (mergedPass, splits) =>
            {
                var firstSubPass = mergedPass.GetSubPass(0);
                var depth = firstSubPass.GetDepthAttachment();
                var color = firstSubPass.GetColorAttachment(0);

                depthName = depth.name;
                depthFormat = depth.format;
                colorName = color.name;
                colorFormat = color.format;
                colorAccess = color.access;
                colorWidth = color.width;
                colorSamples = color.samples;
                colorImported = color.isImported;
                colorIsBackBuffer = color.isBackBuffer;

                var lastSubPass = mergedPass.GetSubPass(mergedPass.subPassCount - 1);
                inputName = lastSubPass.GetInputAttachment(0).name;
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[1], 0, AccessFlags.Write);
                builder.SetInputAttachment(targets.colors[0], 0, AccessFlags.Read);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            Compile(g);

            Assert.AreEqual("SplitTestDepth", depthName);
            Assert.AreEqual("SplitTestColor0", colorName);
            Assert.AreEqual("SplitTestColor0", inputName);
            Assert.AreEqual(GraphicsFormat.D24_UNorm, depthFormat);
            Assert.AreEqual(GraphicsFormat.R8G8B8A8_UNorm, colorFormat);
            Assert.IsTrue(colorAccess.HasFlag(AccessFlags.Write));
            Assert.AreEqual(1024, colorWidth);
            Assert.AreEqual(1, colorSamples);
            Assert.IsFalse(colorImported);
            Assert.IsFalse(colorIsBackBuffer);
        }

        [Test]
        public void ControllerThatThrowsWhileBeingCreatedIsSkipped()
        {
            PassSplitControllerRegistry.Register<ThrowingPassSplitController>();
            PassSplitControllerRegistry.Register<ControllerA>();

            LogAssert.Expect(LogType.Error, new Regex(nameof(ThrowingPassSplitController)));
            LogAssert.Expect(LogType.Exception, new Regex("IsActive failed on purpose"));
            var g = CreateRenderGraph();

            Assert.AreEqual(1, g.m_ActivePassSplitControllers.Count);
            Assert.IsInstanceOf<ControllerA>(g.m_ActivePassSplitControllers[0]);
        }

        [Test]
        public void RebuildKeepsTheBoundariesOfTheGroupingItStartedFrom()
        {
            // Pass1 samples A, which Pass0 wrote, so the compiler breaks before it and keeps Pass0 and Pass1 apart
            ControllerA.split = (mergedPass, splits) =>
            {
                foreach (var graphPass in mergedPass.graphPasses)
                {
                    if (graphPass.name == "Pass1")
                        splits.SplitBeforeGraphPass(graphPass);
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var a = g.CreateTexture(SimpleTextureDesc("A", GraphicsFormat.R8G8B8A8_UNorm));
            var b = g.CreateTexture(SimpleTextureDesc("B", GraphicsFormat.R8G8B8A8_UNorm));

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachment(a, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachment(b, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass2", out _))
            {
                builder.UseTexture(a, AccessFlags.Read);
                builder.SetRenderAttachment(b, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var nativePasses = Compile(g);

            // Without the boundary before Pass2, the rebuild would merge Pass1 and Pass2 into a group nobody reviewed.
            // Pass1 no longer shares a native render pass with the writer of A, so the old reason would be stale.
            Assert.AreEqual(3, nativePasses.Count);
            Assert.AreEqual(PassBreakReason.UserPolicySplit, nativePasses[0].breakAudit.reason);
            Assert.AreEqual(PassBreakReason.KeptAfterUserPolicySplit, nativePasses[1].breakAudit.reason);
            Assert.AreEqual(0, nativePasses[1].breakAudit.userPolicyControllerIndex);
        }

        [Test]
        public void KeptBoundaryThatIsStillNeededReportsTheCompilersReason()
        {
            ControllerA.split = (mergedPass, splits) =>
            {
                foreach (var graphPass in mergedPass.graphPasses)
                {
                    if (graphPass.name == "WriterB")
                        splits.SplitBeforeGraphPass(graphPass);
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var a = g.CreateTexture(SimpleTextureDesc("A", GraphicsFormat.R8G8B8A8_UNorm));
            var b = g.CreateTexture(SimpleTextureDesc("B", GraphicsFormat.R8G8B8A8_UNorm));

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("WriterA", out _))
            {
                builder.SetRenderAttachment(a, 0, AccessFlags.Write);
                builder.SetRenderAttachment(b, 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("WriterB", out _))
            {
                builder.SetRenderAttachment(a, 0, AccessFlags.Write);
                builder.SetRenderAttachment(b, 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("ReaderA", out _))
            {
                builder.UseTexture(a, AccessFlags.Read);
                builder.SetRenderAttachment(b, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            var nativePasses = Compile(g);

            // WriterB still writes A, so the kept boundary before ReaderA is needed for the compiler's own reason
            Assert.AreEqual(3, nativePasses.Count);
            Assert.AreEqual(PassBreakReason.UserPolicySplit, nativePasses[0].breakAudit.reason);
            Assert.AreEqual(PassBreakReason.NextPassReadsTexture, nativePasses[1].breakAudit.reason);
        }

        [Test]
        public void RebuildKeepsTheSubPassLimitBoundary()
        {
            // Nine subpasses, the compiler breaks after the eighth because of the subpass limit
            const int k_NumPasses = NativePassCompiler.k_MaxSubpass + 1;

            ControllerA.split = (mergedPass, splits) =>
            {
                if (mergedPass.subPassCount > 4)
                    splits.SplitBeforeSubPass(mergedPass.GetSubPass(4));
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            AddOneSubPassPerGraphPass(g, CreateRenderTargets(g), k_NumPasses);
            var nativePasses = Compile(g);

            Assert.AreEqual(3, nativePasses.Count);
            Assert.AreEqual(4, nativePasses[0].numNativeSubPasses);
            Assert.AreEqual(4, nativePasses[1].numNativeSubPasses);
            Assert.AreEqual(1, nativePasses[2].numNativeSubPasses);
            Assert.AreEqual(PassBreakReason.KeptAfterUserPolicySplit, nativePasses[1].breakAudit.reason);
        }

        [Test]
        public void CutThroughARequestedMemorylessAttachmentIsRefused()
        {
            // The memoryless request is ignored on platforms that don't support memoryless textures
            NativePassCompiler.s_SupportsMemorylessTexturesOverride = true;
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeGraphPass(mergedPass.GetGraphPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var memorylessDesc = SimpleTextureDesc("MemorylessColor", GraphicsFormat.R8G8B8A8_UNorm);
            memorylessDesc.memoryless = RenderTextureMemoryless.Color;
            var memoryless = g.CreateTexture(memorylessDesc);
            var output = g.CreateTexture(SimpleTextureDesc("Output", GraphicsFormat.R8G8B8A8_UNorm));

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Writer", out _))
            {
                builder.SetRenderAttachment(memoryless, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Reader", out _))
            {
                builder.SetInputAttachment(memoryless, 0, AccessFlags.Read);
                builder.SetRenderAttachment(output, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            if (RenderGraph.enableValidityChecks)
                LogAssert.Expect(LogType.Warning, new Regex("MemorylessColor"));

            var nativePasses = Compile(g);

            Assert.AreEqual(1, nativePasses.Count);
            Assert.AreEqual(1, ControllerA.splitCallCount);

            // Recompiling asks for the same refused cut again, which is not logged a second time
            var warningCount = 0;
            Application.LogCallback countWarnings = (condition, stackTrace, type) =>
            {
                if (type == LogType.Warning && condition.Contains("MemorylessColor"))
                    warningCount++;
            };
            Application.logMessageReceived += countWarnings;
            try
            {
                Compile(g);
            }
            finally
            {
                Application.logMessageReceived -= countWarnings;
            }

            Assert.AreEqual(2, ControllerA.splitCallCount);
            Assert.AreEqual(0, warningCount);
        }

        [Test]
        public void CutBeforeAMultisampledShaderResolvePassIsRefused()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeGraphPass(mergedPass.GetGraphPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var msaaDesc = SimpleTextureDesc("MSAAColor", GraphicsFormat.R8G8B8A8_UNorm);
            msaaDesc.msaaSamples = MSAASamples.MSAA4x;
            var msaaColor = g.CreateTexture(msaaDesc);
            var resolvedColor = g.CreateTexture(SimpleTextureDesc("ResolvedColor", GraphicsFormat.R8G8B8A8_UNorm));

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("MSAAPass", out _))
            {
                builder.SetRenderAttachment(msaaColor, 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("ResolvePass", out _))
            {
                builder.SetRenderAttachment(resolvedColor, 0, AccessFlags.Write);
                builder.SetExtendedFeatureFlags(ExtendedFeatureFlags.MultisampledShaderResolve);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            if (RenderGraph.enableValidityChecks)
                LogAssert.Expect(LogType.Warning, new Regex("ResolvePass"));

            var nativePasses = Compile(g);

            Assert.AreEqual(1, nativePasses.Count);
        }

        [Test]
        public void RefusedCutWarningsStopAtTheCap()
        {
            if (!RenderGraph.enableValidityChecks)
                Assert.Ignore("Refused cuts are only logged with validity checks.");

            // More refused cuts than the cap, each before a resolve pass with its own name
            const int k_NumRefusedCuts = 65;

            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeGraphPass(mergedPass.GetGraphPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var msaaDesc = SimpleTextureDesc("MSAAColor", GraphicsFormat.R8G8B8A8_UNorm);
            msaaDesc.msaaSamples = MSAASamples.MSAA4x;
            var msaaColor = g.CreateTexture(msaaDesc);
            var resolvedColor = g.CreateTexture(SimpleTextureDesc("ResolvedColor", GraphicsFormat.R8G8B8A8_UNorm));

            for (int i = 0; i < k_NumRefusedCuts; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("MSAAPass" + i, out _))
                {
                    builder.SetRenderAttachment(msaaColor, 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }

                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("ResolvePass" + i, out _))
                {
                    builder.SetRenderAttachment(resolvedColor, 0, AccessFlags.Write);
                    builder.SetExtendedFeatureFlags(ExtendedFeatureFlags.MultisampledShaderResolve);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }

            var refusedCutWarnings = 0;
            var capWarnings = 0;
            Application.LogCallback countWarnings = (condition, stackTrace, type) =>
            {
                if (type != LogType.Warning)
                    return;

                if (condition.Contains("which was refused"))
                    refusedCutWarnings++;
                else if (condition.Contains("further ones are not logged"))
                    capWarnings++;
            };
            Application.logMessageReceived += countWarnings;
            try
            {
                var nativePasses = Compile(g);
                Assert.AreEqual(k_NumRefusedCuts, nativePasses.Count);
            }
            finally
            {
                Application.logMessageReceived -= countWarnings;
            }

            Assert.AreEqual(NativePassCompiler.k_MaxLoggedRefusedCuts, refusedCutWarnings);
            Assert.AreEqual(1, capWarnings);
        }

        [Test]
        public void BuilderKeptFromAnotherControllersCallIsRejected()
        {
            NativePassSplitBuilder keptBuilder = default;
            var keptBuilderAccepted = false;

            ControllerA.split = (mergedPass, splits) => keptBuilder = splits;
            ControllerB.split = (mergedPass, splits) =>
            {
                // Same native render pass index and current info, only the builder belongs to another call
                try
                {
                    keptBuilder.SplitBeforeSubPass(mergedPass.GetSubPass(1));
                    keptBuilderAccepted = true;
                }
                catch (InvalidOperationException)
                {
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            AddOneSubPassPerGraphPass(g, CreateRenderTargets(g), 3);
            var nativePasses = Compile(g);

            Assert.IsFalse(keptBuilderAccepted);
            Assert.AreEqual(1, nativePasses.Count);
        }

        [Test]
        public void ResourceWithoutANameHasAnEmptyName()
        {
            string colorName = null;
            ControllerA.split = (mergedPass, splits) => colorName = mergedPass.GetSubPass(0).GetColorAttachment(0).name;
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var unnamed = g.CreateTexture(SimpleTextureDesc(null, GraphicsFormat.R8G8B8A8_UNorm));
            for (int i = 0; i < 2; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass" + i, out _))
                {
                    builder.SetRenderAttachment(unnamed, 0, AccessFlags.Write);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }

            Compile(g);

            Assert.AreEqual("", colorName);
        }

        [Test]
        public void ShadingRateImageIsMarkedAmongTheAttachments()
        {
            var hasShadingRateImage = false;
            var shadingRateImageNames = new List<string>();
            var subPassColorIsShadingRateImage = true;

            ControllerA.split = (mergedPass, splits) =>
            {
                hasShadingRateImage = mergedPass.hasShadingRateImage;
                foreach (var attachment in mergedPass.attachments)
                {
                    if (attachment.isShadingRateImage)
                        shadingRateImageNames.Add(attachment.name);
                }

                subPassColorIsShadingRateImage = mergedPass.GetSubPass(0).GetColorAttachment(0).isShadingRateImage;
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var color = g.CreateTexture(SimpleTextureDesc("Color", GraphicsFormat.R8G8B8A8_UNorm));
            var shadingRateImage = g.CreateTexture(SimpleTextureDesc("ShadingRateImage", GraphicsFormat.R8_UInt));
            for (int i = 0; i < 2; ++i)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass" + i, out _))
                {
                    builder.SetRenderAttachment(color, 0, AccessFlags.Write);
                    builder.SetShadingRateImageAttachment(shadingRateImage);
                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(false);
                }
            }

            Compile(g);

            // The compiler only binds the image when the device supports per image tile shading rates
            Assert.AreEqual(1, ControllerA.splitCallCount);
            Assert.AreEqual(ShadingRateInfo.supportsPerImageTile, hasShadingRateImage);
            CollectionAssert.AreEqual(ShadingRateInfo.supportsPerImageTile ? new[] { "ShadingRateImage" } : new string[0], shadingRateImageNames);
            Assert.IsFalse(subPassColorIsShadingRateImage);
        }

        [Test]
        public void TileEstimatesCountSharedAttachmentsOnce()
        {
            var wholePassPerPixel = 0;
            var fullRangePerPixel = 0;
            var firstSubPassPerPixel = 0;
            var sumOfSubPassPerPixel = 0;
            var wholePassBytes = 0L;
            var fullRangeBytes = 0L;
            var firstSubPassBytes = 0L;
            var sumOfAttachmentBytes = 0L;
            var subPassCount = 0;

            ControllerA.split = (mergedPass, splits) =>
            {
                var firstSubPass = mergedPass.GetSubPass(0);
                var lastSubPass = mergedPass.GetSubPass(mergedPass.subPassCount - 1);
                subPassCount = mergedPass.subPassCount;

                wholePassPerPixel = mergedPass.EstimateTileStorageBytesPerPixel();
                fullRangePerPixel = mergedPass.EstimateTileStorageBytesPerPixel(firstSubPass, lastSubPass);
                firstSubPassPerPixel = firstSubPass.EstimateTileStorageBytesPerPixel();

                wholePassBytes = mergedPass.EstimateAttachmentBytes();
                fullRangeBytes = mergedPass.EstimateAttachmentBytes(firstSubPass, lastSubPass);
                firstSubPassBytes = firstSubPass.EstimateAttachmentBytes();

                foreach (var subPass in mergedPass.subPasses)
                    sumOfSubPassPerPixel += subPass.EstimateTileStorageBytesPerPixel();

                foreach (var attachment in mergedPass.attachments)
                    sumOfAttachmentBytes += attachment.EstimateAttachmentBytes();
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 2);

            Compile(g);

            Assert.AreEqual(2, subPassCount);

            // Depth plus two color targets, all bound at full resolution
            const long k_Pixels = 1024L * 768L;
            var depthPerPixel = SystemInfo.GetTiledRenderTargetStorageSize(GraphicsFormat.D24_UNorm, 1);
            var colorPerPixel = SystemInfo.GetTiledRenderTargetStorageSize(GraphicsFormat.R8G8B8A8_UNorm, 1);
            Assert.Greater(colorPerPixel, 0);

            Assert.AreEqual(depthPerPixel + 2 * colorPerPixel, wholePassPerPixel);
            Assert.AreEqual(depthPerPixel + colorPerPixel, firstSubPassPerPixel);
            Assert.AreEqual((depthPerPixel + 2 * colorPerPixel) * k_Pixels, wholePassBytes);
            Assert.AreEqual((depthPerPixel + colorPerPixel) * k_Pixels, firstSubPassBytes);

            // Every attachment is used by at least one subpass, so the full range equals the whole pass estimate
            Assert.AreEqual(wholePassPerPixel, fullRangePerPixel);
            Assert.AreEqual(wholePassBytes, fullRangeBytes);
            Assert.AreEqual(sumOfAttachmentBytes, wholePassBytes);

            // Depth and the first color target are shared by both subpasses, so summing the per subpass estimates
            // double counts them while the range estimate does not
            Assert.Less(fullRangePerPixel, sumOfSubPassPerPixel);
        }

        [Test]
        public void AttachmentBytesFollowTheBoundMipButNotTheSlices()
        {
            var attachmentBytes = new Dictionary<string, long>();
            var attachmentPerPixel = new Dictionary<string, int>();
            var nativePassBytes = new List<long>();
            var graphPassBytes = new List<long>();

            ControllerA.split = (mergedPass, splits) =>
            {
                nativePassBytes.Add(mergedPass.EstimateAttachmentBytes());

                foreach (var attachment in mergedPass.attachments)
                {
                    attachmentBytes[attachment.name] = attachment.EstimateAttachmentBytes();
                    attachmentPerPixel[attachment.name] = attachment.EstimateTileStorageBytesPerPixel();
                }

                foreach (var graphPass in mergedPass.graphPasses)
                    graphPassBytes.Add(graphPass.EstimateAttachmentBytes());
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();

            var mipDesc = SimpleTextureDesc("MipTexture", GraphicsFormat.R8G8B8A8_UNorm);
            mipDesc.useMipMap = true;
            var mipTexture = g.CreateTexture(mipDesc);
            mipDesc.name = "OtherMipTexture";
            var otherMipTexture = g.CreateTexture(mipDesc);

            var arrayDesc = SimpleTextureDesc("ArrayTexture", GraphicsFormat.R8G8B8A8_UNorm);
            arrayDesc.dimension = TextureDimension.Tex2DArray;
            arrayDesc.slices = 4;
            var arrayTexture = g.CreateTexture(arrayDesc);
            arrayDesc.name = "OtherArrayTexture";
            var otherArrayTexture = g.CreateTexture(arrayDesc);

            // First native render pass renders into mip 1, then mips 1 and 2
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Mip0", out _))
            {
                builder.SetRenderAttachment(mipTexture, 0, AccessFlags.Write, 1, -1);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Mip1", out _))
            {
                builder.SetRenderAttachment(mipTexture, 0, AccessFlags.Write, 1, -1);
                builder.SetRenderAttachment(otherMipTexture, 1, AccessFlags.Write, 2, -1);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            AddComputePass(g, mipTexture);

            // Second native render pass renders into every slice of one array, then a single slice of another
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Array0", out _))
            {
                builder.SetRenderAttachment(arrayTexture, 0, AccessFlags.Write, 0, -1);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Array1", out _))
            {
                builder.SetRenderAttachment(arrayTexture, 0, AccessFlags.Write, 0, -1);
                builder.SetRenderAttachment(otherArrayTexture, 1, AccessFlags.Write, 0, 2);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            Compile(g);

            var bytesPerPixel = SystemInfo.GetTiledRenderTargetStorageSize(GraphicsFormat.R8G8B8A8_UNorm, 1);
            Assert.Greater(bytesPerPixel, 0);

            var mip1Bytes = bytesPerPixel * 512L * 384L;
            var mip2Bytes = bytesPerPixel * 256L * 192L;

            // Slices are processed one at a time, so binding all four costs the same as binding one
            var sliceBytes = bytesPerPixel * 1024L * 768L;

            Assert.AreEqual(mip1Bytes, attachmentBytes["MipTexture"]);
            Assert.AreEqual(mip2Bytes, attachmentBytes["OtherMipTexture"]);
            Assert.AreEqual(sliceBytes, attachmentBytes["ArrayTexture"]);
            Assert.AreEqual(sliceBytes, attachmentBytes["OtherArrayTexture"]);

            Assert.AreEqual(new[] { mip1Bytes + mip2Bytes, 2 * sliceBytes }, nativePassBytes.ToArray());
            Assert.AreEqual(new[] { mip1Bytes, mip1Bytes + mip2Bytes, sliceBytes, 2 * sliceBytes }, graphPassBytes.ToArray());

            // The on chip storage of a pixel depends on neither the mip level nor the slices
            foreach (var perPixel in attachmentPerPixel.Values)
                Assert.AreEqual(bytesPerPixel, perPixel);
        }

        [Test]
        public void GraphPassTileEstimatesIncludeFragmentInputs()
        {
            var fetchPassPerPixel = -1;
            var fetchPassBytes = -1L;

            ControllerA.split = (mergedPass, splits) =>
            {
                foreach (var graphPass in mergedPass.graphPasses)
                {
                    if (graphPass.name != "Fetch")
                        continue;

                    fetchPassPerPixel = graphPass.EstimateTileStorageBytesPerPixel();
                    fetchPassBytes = graphPass.EstimateAttachmentBytes();
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Write", out _))
            {
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            // Reads colors[0] through framebuffer fetch and writes colors[1]
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Fetch", out _))
            {
                builder.SetRenderAttachment(targets.colors[1], 0, AccessFlags.Write);
                builder.SetInputAttachment(targets.colors[0], 0, AccessFlags.Read);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            Compile(g);

            // The fragment input occupies tile memory just like a render attachment
            var colorPerPixel = SystemInfo.GetTiledRenderTargetStorageSize(GraphicsFormat.R8G8B8A8_UNorm, 1);
            Assert.AreEqual(2 * colorPerPixel, fetchPassPerPixel);
            Assert.AreEqual(2 * colorPerPixel * 1024L * 768L, fetchPassBytes);
        }

        [Test]
        public void EnumeratorsMatchTheIndexedAccessors()
        {
            var mismatch = (string)null;

            ControllerA.split = (mergedPass, splits) =>
            {
                var subPassIndex = 0;
                foreach (var subPass in mergedPass.subPasses)
                {
                    if (subPass.subPassIndex != mergedPass.GetSubPass(subPassIndex).subPassIndex)
                        mismatch = "subPasses";

                    var colorIndex = 0;
                    foreach (var color in subPass.colorAttachments)
                    {
                        if (color.name != subPass.GetColorAttachment(colorIndex).name)
                            mismatch = "colorAttachments";

                        colorIndex++;
                    }

                    if (colorIndex != subPass.colorAttachmentCount)
                        mismatch = "colorAttachments count";

                    var inputIndex = 0;
                    foreach (var input in subPass.inputAttachments)
                    {
                        if (input.name != subPass.GetInputAttachment(inputIndex).name)
                            mismatch = "inputAttachments";

                        inputIndex++;
                    }

                    if (inputIndex != subPass.inputAttachmentCount)
                        mismatch = "inputAttachments count";

                    var subPassGraphPassIndex = 0;
                    foreach (var graphPass in subPass.graphPasses)
                    {
                        if (graphPass.name != subPass.GetGraphPass(subPassGraphPassIndex).name)
                            mismatch = "SubPass graphPasses";

                        subPassGraphPassIndex++;
                    }

                    if (subPassGraphPassIndex != subPass.graphPassCount)
                        mismatch = "SubPass graphPasses count";

                    subPassIndex++;
                }

                if (subPassIndex != mergedPass.subPassCount)
                    mismatch = "subPasses count";

                var graphPassIndex = 0;
                foreach (var graphPass in mergedPass.graphPasses)
                {
                    if (graphPass.name != mergedPass.GetGraphPass(graphPassIndex).name)
                        mismatch = "graphPasses";

                    graphPassIndex++;
                }

                if (graphPassIndex != mergedPass.graphPassCount)
                    mismatch = "graphPasses count";

                var attachmentIndex = 0;
                foreach (var attachment in mergedPass.attachments)
                {
                    if (attachment.name != mergedPass.GetAttachment(attachmentIndex).name)
                        mismatch = "attachments";

                    attachmentIndex++;
                }

                if (attachmentIndex != mergedPass.attachmentCount)
                    mismatch = "attachments count";
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("Pass1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[1], 0, AccessFlags.Write);
                builder.SetInputAttachment(targets.colors[0], 0, AccessFlags.Read);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            Compile(g);

            Assert.IsNull(mismatch, $"Enumerator and indexed accessor disagree for {mismatch}.");
        }

        // Two merged passes whose attachments cover a created depth, a created color and an imported color target
        static RTHandle AddNamedPasses(RenderGraph g)
        {
            var targets = CreateRenderTargets(g);

            var importedHandle = RTHandles.Alloc(new RenderTargetIdentifier(Shader.PropertyToID("_SplitTestImported")), "SplitTestImported");
            var importInfo = new RenderTargetInfo
            {
                width = 1024,
                height = 768,
                volumeDepth = 1,
                msaaSamples = 1,
                format = GraphicsFormat.R8G8B8A8_UNorm,
            };
            var imported = g.ImportTexture(importedHandle, importInfo, new ImportResourceParams());

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("OpaquePass", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("ShadowPass", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(imported, 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            return importedHandle;
        }

        [Test]
        public void NamesDoNotDependOnTheChecksOnlyNameTables()
        {
            var graphPassNames = new List<string>();
            var attachmentNames = new List<string>();

            ControllerA.split = (mergedPass, splits) =>
            {
                // Release players are built without UNITY_ENABLE_CHECKS and never fill these tables, empty them to
                // read the names exactly as a player would
#if UNITY_ENABLE_CHECKS
                var context = mergedPass.m_Context;
                context.passNames.Clear();
                foreach (var resourceNames in context.resources.resourceNames)
                {
                    resourceNames.Clear();
                }
#endif

                foreach (var graphPass in mergedPass.graphPasses)
                    graphPassNames.Add(graphPass.name);

                foreach (var attachment in mergedPass.attachments)
                    attachmentNames.Add(attachment.name);
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var importedHandle = AddNamedPasses(g);

            try
            {
                Compile(g);
            }
            finally
            {
                RTHandles.Release(importedHandle);
            }

            Assert.AreEqual(new[] { "OpaquePass", "ShadowPass" }, graphPassNames.ToArray());
            Assert.AreEqual(new[] { "SplitTestDepth", "SplitTestColor0", "SplitTestImported" }, attachmentNames.ToArray());
        }

        [Test]
        public void ReadingNamesDoesNotAllocate()
        {
            var totalNameLength = 0;
            var allocationCount = -1;

            ControllerA.split = (mergedPass, splits) =>
            {
                s_GCAllocRecorder.FilterToCurrentThread();
                s_GCAllocRecorder.enabled = false; // flush allocations accumulated outside the measured window
                s_GCAllocRecorder.enabled = true;

                foreach (var graphPass in mergedPass.graphPasses)
                    totalNameLength += graphPass.name.Length;

                foreach (var attachment in mergedPass.attachments)
                    totalNameLength += attachment.name.Length;

                foreach (var subPass in mergedPass.subPasses)
                {
                    foreach (var color in subPass.colorAttachments)
                        totalNameLength += color.name.Length;
                }

                s_GCAllocRecorder.enabled = false;
                allocationCount = s_GCAllocRecorder.sampleBlockCount;
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var importedHandle = AddNamedPasses(g);

            try
            {
                Compile(g);
            }
            finally
            {
                RTHandles.Release(importedHandle);
            }

            Assert.Greater(totalNameLength, 0, "The names were not read.");
            Assert.AreEqual(0, allocationCount, "Reading pass and resource names allocated GC memory.");
        }

        [Test]
        public void ResourceComparisonIgnoresVersionsButNotSubResources()
        {
            var infos = new Dictionary<string, ResourceMergeInfo>();

            ControllerA.split = (mergedPass, splits) =>
            {
                if (mergedPass.nativePassIndex == 0)
                {
                    infos["firstPassColor"] = mergedPass.GetGraphPass(0).GetColorAttachment(0);
                    infos["firstPassDepth"] = mergedPass.GetGraphPass(0).GetDepthAttachment();
                    infos["mip0"] = mergedPass.GetGraphPass(1).GetColorAttachment(1);
                    infos["mip1"] = mergedPass.GetGraphPass(2).GetColorAttachment(1);
                    foreach (var attachment in mergedPass.attachments)
                    {
                        if (attachment.name == "SplitTestColor0")
                            infos["nativePassColor"] = attachment;
                    }
                }
                else
                {
                    infos["secondPassColor"] = mergedPass.GetGraphPass(0).GetColorAttachment(0);
                    infos["importedA"] = mergedPass.GetGraphPass(0).GetColorAttachment(1);
                    infos["importedB"] = mergedPass.GetGraphPass(1).GetColorAttachment(1);
                }
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            var mipDesc = SimpleTextureDesc("MipTexture", GraphicsFormat.R8G8B8A8_UNorm);
            mipDesc.useMipMap = true;
            var mipTexture = g.CreateTexture(mipDesc);

            // The same RTHandle imported twice is two render graph resources
            var importedHandle = RTHandles.Alloc(new RenderTargetIdentifier(Shader.PropertyToID("_SplitTestImported")), "SplitTestImported");
            var importInfo = new RenderTargetInfo { width = 1024, height = 768, volumeDepth = 1, msaaSamples = 1, format = GraphicsFormat.R8G8B8A8_UNorm };
            var importedA = g.ImportTexture(importedHandle, importInfo, new ImportResourceParams());
            var importedB = g.ImportTexture(importedHandle, importInfo, new ImportResourceParams());

            // First native render pass: every pass writes a new version of colors[0], then two mips of one texture
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("A0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("A1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(mipTexture, 1, AccessFlags.Write, 0, -1);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("A2", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(mipTexture, 1, AccessFlags.Write, 1, -1);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            AddComputePass(g, targets.colors[2]);

            // Second native render pass: colors[0] again, plus the two imports of the same RTHandle
            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("B0", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(importedA, 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>("B1", out _))
            {
                builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                builder.SetRenderAttachment(importedB, 1, AccessFlags.Write);
                builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            // Info structs kept from earlier SplitNativePass calls are still readable until the split ends
            var results = new Dictionary<string, bool>();
            ControllerA.endSplit = () =>
            {
                var firstPassColor = infos["firstPassColor"];
                var nativePassColor = infos["nativePassColor"];

                results["differentVersions"] = firstPassColor.m_Handle.version != nativePassColor.m_Handle.version;
                results["sameResourceAcrossVersions"] = firstPassColor.IsSameResource(nativePassColor);
                results["sameSubResourceAcrossVersions"] = firstPassColor.IsSameSubResource(nativePassColor);
                results["sameResourceAcrossNativePasses"] = firstPassColor.IsSameResource(infos["secondPassColor"]);
                results["colorIsDepth"] = firstPassColor.IsSameResource(infos["firstPassDepth"]);
                results["mipsSameResource"] = infos["mip0"].IsSameResource(infos["mip1"]);
                results["mipsSameSubResource"] = infos["mip0"].IsSameSubResource(infos["mip1"]);
                results["importsSameResource"] = infos["importedA"].IsSameResource(infos["importedB"]);
                results["importSameAsItself"] = infos["importedA"].IsSameResource(infos["importedA"]);
            };

            try
            {
                Compile(g);
            }
            finally
            {
                RTHandles.Release(importedHandle);
            }

            Assert.AreEqual(8, infos.Count, "Expected two reviewed native render passes.");
            Assert.AreEqual(9, results.Count, "EndSplit was not called.");

            Assert.IsTrue(results["differentVersions"]);
            Assert.IsTrue(results["sameResourceAcrossVersions"]);
            Assert.IsTrue(results["sameSubResourceAcrossVersions"]);
            Assert.IsTrue(results["sameResourceAcrossNativePasses"]);
            Assert.IsFalse(results["colorIsDepth"]);
            Assert.IsTrue(results["mipsSameResource"]);
            Assert.IsFalse(results["mipsSameSubResource"]);
            Assert.IsFalse(results["importsSameResource"]);
            Assert.IsTrue(results["importSameAsItself"]);

            Assert.IsFalse(default(ResourceMergeInfo).IsSameResource(default));

            // The split is over, a comparison could silently use another compilation's data
            Assert.Throws<InvalidOperationException>(() => infos["firstPassColor"].IsSameResource(infos["secondPassColor"]));
        }

        [Test]
        public void BeginAndEndSplitBracketEveryControllerSweep()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            Compile(g);

            // Each controller gets its own Begin and End around its calls, B after A regrouped the passes
            Assert.AreEqual(new[]
            {
                "ControllerA.BeginSplit(1)",
                "ControllerA.SplitNativePass(0)",
                "ControllerA.EndSplit",
                "ControllerB.BeginSplit(2)",
                "ControllerB.SplitNativePass(0)",
                "ControllerB.SplitNativePass(1)",
                "ControllerB.EndSplit",
            }, s_Events.ToArray());
        }

        [Test]
        public void BeginAndEndSplitAreCalledWithoutMergedNativePasses()
        {
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 1);

            Compile(g);

            Assert.AreEqual(new[] { "ControllerA.BeginSplit(1)", "ControllerA.EndSplit" }, s_Events.ToArray());
        }

        [Test]
        public void InfoStructsAreReadableAcrossCallsButNotAfterTheSplit()
        {
            var keptNativePass = default(NativePassMergeInfo);
            var keptSubPass = default(SubPassMergeInfo);
            var keptGraphPass = default(GraphPassMergeInfo);
            var keptAttachment = default(ResourceMergeInfo);
            var subPassCountReadLater = -1;
            var graphPassNameReadLater = "";
            var attachmentNameReadLater = "";

            ControllerA.split = (mergedPass, splits) =>
            {
                if (mergedPass.nativePassIndex == 0)
                {
                    keptNativePass = mergedPass;
                    keptSubPass = mergedPass.GetSubPass(0);
                    keptGraphPass = mergedPass.GetGraphPass(0);
                    keptAttachment = mergedPass.GetAttachment(0);
                    return;
                }

                // Second native render pass of the same sweep
                subPassCountReadLater = keptNativePass.subPassCount;
                graphPassNameReadLater = keptGraphPass.name;
                attachmentNameReadLater = keptAttachment.name;
            };

            // A later controller must not read what the first one kept, the grouping changed in between
            Exception laterControllerException = null;
            ControllerB.split = (mergedPass, splits) =>
            {
                if (laterControllerException != null)
                    return;

                try
                {
                    _ = keptNativePass.subPassCount;
                }
                catch (Exception e)
                {
                    laterControllerException = e;
                }
            };

            PassSplitControllerRegistry.Register<ControllerA>();
            PassSplitControllerRegistry.Register<ControllerB>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 2, "First");
            AddComputePass(g, targets.colors[0]);
            AddOneSubPassPerGraphPass(g, targets, 2, "Second");

            Compile(g);

            Assert.AreEqual(2, subPassCountReadLater);
            Assert.AreEqual("First0", graphPassNameReadLater);
            Assert.AreEqual("SplitTestDepth", attachmentNameReadLater);

            Assert.IsInstanceOf<InvalidOperationException>(laterControllerException);

            Assert.Throws<InvalidOperationException>(() => _ = keptNativePass.subPassCount);
            Assert.Throws<InvalidOperationException>(() => _ = keptSubPass.colorAttachmentCount);
            Assert.Throws<InvalidOperationException>(() => _ = keptGraphPass.name);
            Assert.Throws<InvalidOperationException>(() => _ = keptAttachment.name);
            Assert.Throws<InvalidOperationException>(() => keptNativePass.GetSubPass(0));
        }

        [Test]
        public void BuilderKeptFromAnEarlierCallIsRejected()
        {
            var keptBuilder = default(NativePassSplitBuilder);
            var keptSubPass = default(SubPassMergeInfo);
            Exception laterCallException = null;
            Exception endSplitException = null;

            ControllerA.split = (mergedPass, splits) =>
            {
                if (mergedPass.nativePassIndex == 0)
                {
                    keptBuilder = splits;
                    keptSubPass = mergedPass.GetSubPass(1);
                    return;
                }

                // Builder and info struct both belong to the first native render pass, which is no longer reviewed
                try
                {
                    keptBuilder.SplitBeforeSubPass(keptSubPass);
                }
                catch (Exception e)
                {
                    laterCallException = e;
                }
            };

            ControllerA.endSplit = () =>
            {
                try
                {
                    keptBuilder.SplitBeforeSubPass(keptSubPass);
                }
                catch (Exception e)
                {
                    endSplitException = e;
                }
            };

            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 2, "First");
            AddComputePass(g, targets.colors[0]);
            AddOneSubPassPerGraphPass(g, targets, 2, "Second");

            var passes = Compile(g);

            Assert.IsInstanceOf<InvalidOperationException>(laterCallException);
            Assert.IsInstanceOf<InvalidOperationException>(endSplitException);

            // Neither request made it through
            Assert.AreEqual(2, passes.Count);
        }

        [Test]
        public void CulledPassesInsideANativeRenderPassAreSkipped()
        {
            var rangeHasCulledPasses = false;
            var graphPassNames = new List<string>();
            var graphPassIndices = new List<int>();
            var subPassGraphPassNames = new List<string>();
            var subPassGraphPassCounts = new List<int>();

            ControllerA.split = (mergedPass, splits) =>
            {
                ref var nativePass = ref mergedPass.m_Context.nativePassData.ElementAt(mergedPass.m_NativePassIdx);
                rangeHasCulledPasses = nativePass.lastGraphPass - nativePass.firstGraphPass + 1 > nativePass.numGraphPasses;

                foreach (var graphPass in mergedPass.graphPasses)
                {
                    graphPassNames.Add(graphPass.name);
                    graphPassIndices.Add(graphPass.graphPassIndex);
                }

                foreach (var subPass in mergedPass.subPasses)
                {
                    subPassGraphPassCounts.Add(subPass.graphPassCount);
                    foreach (var graphPass in subPass.graphPasses)
                        subPassGraphPassNames.Add($"{subPass.subPassIndex}:{graphPass.name}");
                }

                // Both cuts have to step over the culled passes
                splits.SplitAfterGraphPass(mergedPass.GetGraphPass(0));
                splits.SplitBeforeSubPass(mergedPass.GetSubPass(2));
            };
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            var targets = CreateRenderTargets(g);

            void AddRasterPass(string name, bool hasDepthAndColor, bool secondColor, TextureHandle unusedTarget, bool allowCulling)
            {
                using (var builder = g.AddRasterRenderPass<PassSplitTestPassData>(name, out _))
                {
                    if (hasDepthAndColor)
                    {
                        builder.SetRenderAttachmentDepth(targets.depth, AccessFlags.Write);
                        builder.SetRenderAttachment(targets.colors[0], 0, AccessFlags.Write);
                        if (secondColor)
                            builder.SetRenderAttachment(targets.colors[1], 1, AccessFlags.Write);
                    }

                    // Only writes a texture nobody reads, so it gets culled
                    if (unusedTarget.IsValid())
                        builder.SetRenderAttachment(unusedTarget, 0, AccessFlags.Write);

                    builder.SetRenderFunc((PassSplitTestPassData data, RasterGraphContext context) => { });
                    builder.AllowPassCulling(allowCulling);
                }
            }

            AddRasterPass("P0", true, false, TextureHandle.nullHandle, false);
            AddRasterPass("Culled0", false, false, targets.colors[3], true);
            AddRasterPass("P1", true, true, TextureHandle.nullHandle, false);
            AddRasterPass("StateOnly", false, false, TextureHandle.nullHandle, false);
            AddRasterPass("Culled1", false, false, targets.colors[4], true);
            AddRasterPass("P2", true, false, TextureHandle.nullHandle, false);

            var passes = Compile(g);

            Assert.IsTrue(rangeHasCulledPasses, "The test needs culled passes inside the merged native render pass.");

            Assert.AreEqual(new[] { "P0", "P1", "StateOnly", "P2" }, graphPassNames.ToArray());
            Assert.AreEqual(new[] { 0, 1, 2, 3 }, graphPassIndices.ToArray());
            Assert.AreEqual(new[] { 1, 2, 1 }, subPassGraphPassCounts.ToArray());
            Assert.AreEqual(new[] { "0:P0", "1:P1", "1:StateOnly", "2:P2" }, subPassGraphPassNames.ToArray());

            Assert.AreEqual(3, passes.Count);
            Assert.AreEqual(new[] { 1, 2, 1 }, new[] { passes[0].numGraphPasses, passes[1].numGraphPasses, passes[2].numGraphPasses });
        }

        [Test]
        public void SplittingDoesNotRunWhenPassMergingIsDisabled()
        {
            ControllerA.split = (mergedPass, splits) => splits.SplitBeforeSubPass(mergedPass.GetSubPass(1));
            PassSplitControllerRegistry.Register<ControllerA>();

            var g = CreateRenderGraph();
            g.debugParams.disablePassMerging = true;

            var targets = CreateRenderTargets(g);
            AddOneSubPassPerGraphPass(g, targets, 4);

            var passes = Compile(g);

            // Phase 1 only produced single pass groups, so there is nothing to review
            Assert.AreEqual(4, passes.Count);
            Assert.AreEqual(0, ControllerA.splitCallCount);
        }
    }
}
