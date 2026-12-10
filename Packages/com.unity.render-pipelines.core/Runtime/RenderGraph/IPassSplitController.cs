using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine.Rendering.RenderGraphModule.NativeRenderPassCompiler;

namespace UnityEngine.Rendering.RenderGraphModule
{
    /// <summary>
    /// Implement this interface and register it with <see cref="PassSplitControllerRegistry"/> to control how the
    /// native render passes the compiler merged are split again.
    /// </summary>
    /// <remarks>
    /// Merging is a two phase process. The compiler first merges raster passes maximally and aggressively into
    /// native render passes without consulting user code. Controllers then inspect the finished native render
    /// passes and request cut points where the grouping is inappropriate for the project or for the device.
    /// </remarks>
    public interface IPassSplitController
    {
        /// <summary>
        /// Returns true if this controller should be active for the given RenderGraph.
        /// Called once per RenderGraph instance at creation time. Use it to check platform, device
        /// capabilities, etc. If it returns false, <see cref="SplitNativePass"/> is never called for this
        /// controller.
        /// The render graph is still being constructed when this is called, so only read its name and settings.
        /// A controller whose constructor or <see cref="IsActive"/> throws is logged and skipped.
        /// </summary>
        /// <param name="renderGraph">The render graph this controller instance was created for.</param>
        /// <returns>True to activate this controller for the given render graph.</returns>
        bool IsActive(RenderGraph renderGraph);

        /// <summary>
        /// Called once per compilation, before the first <see cref="SplitNativePass"/> call of this controller, even
        /// when there is no merged native render pass to review. Reset any state kept across
        /// <see cref="SplitNativePass"/> calls here. Not called when the render graph reuses a cached compilation.
        /// </summary>
        /// <param name="nativePassCount">Number of native render passes in the graph, see <see cref="NativePassMergeInfo.nativePassCount"/>.</param>
        void BeginSplit(int nativePassCount) { }

        /// <summary>
        /// Called once per compilation, after the last <see cref="SplitNativePass"/> call of this controller. Info
        /// structs kept from those calls can still be read here, they become invalid when this method returns.
        /// Not called when a <see cref="SplitNativePass"/> call throws, so it's best to reset state in <see cref="BeginSplit"/>
        /// rather than here.
        /// </summary>
        void EndSplit() { }

        /// <summary>
        /// Called once for every merged native render pass, in execution order, after the compiler finished
        /// merging. Inspect the merged pass and request cut points through <paramref name="splits"/> to break it
        /// into several smaller native render passes.
        ///
        /// Only called for native render passes that contain more than one graph pass: a single-pass native
        /// render pass has nothing to cut.
        ///
        /// Cuts are cumulative and can only divide further: after a controller requests cuts, the native render
        /// passes are rebuilt keeping every existing boundary, so passes are never regrouped. A controller cannot undo
        /// a cut requested by another controller and cannot request additional merging.
        ///
        /// Cuts that would separate the uses of an attachment requested as memoryless (see
        /// <see cref="ResourceMergeInfo.isMemoryless"/>), or start a native render pass at a pass that resolves
        /// multisampled attachments in the shader, are refused because those attachments only exist in tile memory.
        /// </summary>
        /// <param name="mergedPass">The finished native render pass (group of merged subpasses).</param>
        /// <param name="splits">Collects the cut points requested for this native render pass.</param>
        void SplitNativePass(in NativePassMergeInfo mergedPass, in NativePassSplitBuilder splits);

        /// <summary>
        /// Hash of this controller's configuration. When an identical hash is returned the split controller needs to take the exact same splitting
        /// decisions given an identical input graph. So the hash must change whenever <see cref="SplitNativePass"/> split decisions would change,
        /// for instance when the controller reads configuration or changes its member fields that affect its split decisions.
        /// Used for render graph compilation cache invalidation.
        ///
        /// Pass and resource names are not part of the render graph hash. A controller that matches on names assumes
        /// they are stable for a given graph, which holds for the constant names the render pipelines record.
        /// </summary>
        /// <returns>A hash representing the current configuration of this controller.</returns>
        int GetPolicyHash();
    }

    /// <summary>
    /// A static registry allowing <see cref="IPassSplitController"/> implementations to be registered from any
    /// assembly, without requiring access to the <see cref="RenderGraph"/> instances they apply to.
    /// </summary>
    /// <remarks>
    /// Registration order is also evaluation order: the compiler re-derives the native render pass grouping after
    /// each controller, so a controller registered later sees the groups the earlier controllers produced.
    ///
    /// A <see cref="RenderGraph"/> creates its controllers when it is constructed, so register before the render
    /// graph you want to affect is created, for instance from a method marked with
    /// <see cref="Unity.Scripting.LifecycleManagement.OnCodeInitializingAttribute"/>. It runs after every script load,
    /// in the Editor (in both Edit mode and Play mode) and in Players.
    ///
    /// Registrations last until scripts are unloaded. Entering or exiting Play mode does not clear them, and
    /// registering a type that is already registered is ignored, so registering from code that runs more than once
    /// is safe.
    /// </remarks>
    public static partial class PassSplitControllerRegistry
    {
        // Registrations are meant to outlive Play mode sessions, they are released before scripts unload instead
        [NoAutoStaticsCleanup]
        static readonly List<Type> s_Types = new List<Type>();

        [NoAutoStaticsCleanup]
        static readonly List<Func<IPassSplitController>> s_Factories = new List<Func<IPassSplitController>>();

        /// <summary>
        /// Register a controller type. A new instance is created per <see cref="RenderGraph"/>. Registering a type
        /// that is already registered is ignored and keeps its original position in the evaluation order.
        /// </summary>
        /// <typeparam name="T">The controller type to register.</typeparam>
        public static void Register<T>() where T : IPassSplitController, new()
        {
            if (s_Types.Contains(typeof(T)))
                return;

            s_Types.Add(typeof(T));
            s_Factories.Add(static () => new T());
        }

        /// <summary>
        /// Unregister a controller type. The other registered types keep their relative evaluation order. Existing
        /// <see cref="RenderGraph"/> instances keep the controllers they already created.
        /// </summary>
        /// <typeparam name="T">The controller type to unregister.</typeparam>
        /// <returns>True if the type was registered.</returns>
        public static bool Unregister<T>() where T : IPassSplitController
        {
            var typeIdx = s_Types.IndexOf(typeof(T));
            if (typeIdx < 0)
                return false;

            s_Types.RemoveAt(typeIdx);
            s_Factories.RemoveAt(typeIdx);
            return true;
        }

        /// <summary>
        /// Remove all registered controller types. Existing <see cref="RenderGraph"/> instances keep the
        /// controllers they already created.
        /// </summary>
        public static void Clear()
        {
            s_Types.Clear();
            s_Factories.Clear();
        }

        // The factories create types of the assemblies being unloaded, holding on to them would keep those alive
        [OnCodeUnloading]
        static void OnCodeUnloading() => Clear();

        /// <summary>Number of registered controller types.</summary>
        public static int count => s_Factories.Count;

        // Each RenderGraph instance gets its own controller set
        internal static List<IPassSplitController> CreateControllers()
        {
            var controllers = new List<IPassSplitController>(s_Factories.Count);
            for (int i = 0; i < s_Factories.Count; ++i)
                controllers.Add(s_Factories[i]());

            return controllers;
        }

        // Runs inside the RenderGraph constructor, so a controller that throws is skipped rather than preventing the
        // render pipeline from being created
        internal static List<IPassSplitController> CreateActiveControllers(RenderGraph renderGraph)
        {
            var active = new List<IPassSplitController>();
            for (int i = 0; i < s_Factories.Count; ++i)
            {
                try
                {
                    var controller = s_Factories[i]();
                    if (controller.IsActive(renderGraph))
                        active.Add(controller);
                }
                catch (Exception e)
                {
                    Debug.LogError($"The pass split controller '{s_Types[i].Name}' was skipped because it threw while being created.");
                    Debug.LogException(e);
                }
            }

            return active;
        }
    }

    /// <summary>
    /// Collects the cut points requested for one merged native render pass.
    /// Only valid during the <see cref="IPassSplitController.SplitNativePass"/> call that received it, and only
    /// accepts info structs of the native render pass that call reviews.
    ///
    /// This builder can act both on SubPasses (sets of merged rendergraph passes with the same rendertarget setup) and
    /// actual underlying RenderGraph passes. Generally the subpass workflow is the primary interface and should be used
    /// first but for completeness a rendergraph pass based interface is also available.
    /// </summary>
    /// <remarks>
    /// The builder deliberately does not accept raw indices: every cut is expressed in terms of the info struct
    /// the controller is currently looking at, so the axis (sub-pass idx vs render graph pass idx) is type safe and index mix-ups are
    /// impossible. Requests are idempotent, so controllers never need to know what has already been asked for.
    /// </remarks>
    public readonly struct NativePassSplitBuilder
    {
        internal readonly NativePassSplitSet m_Splits;
        internal readonly int m_NativePassIdx;
        internal readonly int m_CallToken;

        internal NativePassSplitBuilder(NativePassSplitSet splits, int nativePassIdx, int callToken)
        {
            m_Splits = splits;
            m_NativePassIdx = nativePassIdx;
            m_CallToken = callToken;
        }

        /// <summary>
        /// Ensures that a new native render pass starts before this subpass. I.e. a new render pass with this pass as the
        /// first subpass will be generated. Attachments used on both sides of the cut are stored at the end of the
        /// previous native render pass and loaded back into tile memory at the start of the new one.
        /// No-op when this pass is already the first subpass of the render pass.
        /// </summary>
        /// <param name="subPass">The subpass to start a new native render pass at.</param>
        public void SplitBeforeSubPass(in SubPassMergeInfo subPass)
        {
            if (!Validate(subPass.m_NativePassIdx, subPass.m_Generation, nameof(SubPassMergeInfo)))
                return;

            m_Splits.RequestCutBeforeGraphPass(
                PassSplitInfoUtils.SubPassIdxToOpeningGraphPassId(m_Splits.context, m_NativePassIdx, subPass.subPassIndex));
        }

        /// <summary>
        /// Request that a new native render pass starts right after this subpass.
        /// No-op when the subpass is the last one of the native render pass.
        /// </summary>
        /// <param name="subPass">The subpass to end a native render pass with.</param>
        public void SplitAfterSubPass(in SubPassMergeInfo subPass)
        {
            if (!Validate(subPass.m_NativePassIdx, subPass.m_Generation, nameof(SubPassMergeInfo)))
                return;

            var nextSubPassIdx = subPass.subPassIndex + 1;
            if (nextSubPassIdx >= PassSplitInfoUtils.SubPassCount(m_Splits.context, m_NativePassIdx))
                return;

            m_Splits.RequestCutBeforeGraphPass(
                PassSplitInfoUtils.SubPassIdxToOpeningGraphPassId(m_Splits.context, m_NativePassIdx, nextSubPassIdx));
        }

        /// <summary>
        /// This is an expert api, SplitBeforeSubPass should generally be used. Graph pass granularity: unlike
        /// <see cref="SplitBeforeSubPass"/> this can cut inside a subpass, separating graph passes that shared identical attachments, and can start a native render
        /// pass with a pass that has no attachments. Prefer the subpass overloads unless you specifically need
        /// graph pass granularity.
        /// </summary>
        /// <param name="graphPass">The graph pass to start a new native render pass at.</param>
        public void SplitBeforeGraphPass(in GraphPassMergeInfo graphPass)
        {
            if (!Validate(graphPass.m_NativePassIdx, graphPass.m_Generation, nameof(GraphPassMergeInfo)))
                return;

            m_Splits.RequestCutBeforeGraphPass(graphPass.m_GraphPassId);
        }

        /// <summary>
        /// This is an expert api, SplitAfterSubPass should generally be used. See <see cref="SplitAfterSubPass"/>.</summary>
        /// <param name="graphPass">The graph pass to end a native render pass with.</param>
        public void SplitAfterGraphPass(in GraphPassMergeInfo graphPass)
        {
            if (!Validate(graphPass.m_NativePassIdx, graphPass.m_Generation, nameof(GraphPassMergeInfo)))
                return;

            m_Splits.RequestCutBeforeGraphPass(
                PassSplitInfoUtils.NextNonCulledGraphPassId(m_Splits.context, m_NativePassIdx, graphPass.m_GraphPassId));
        }

        bool Validate(int nativePassIdx, int generation, string typeName)
        {
            var splits = m_Splits;
            var valid = splits != null && splits.context != null &&
                m_CallToken == splits.callToken &&
                m_NativePassIdx == splits.nativePassIdx &&
                nativePassIdx == m_NativePassIdx &&
                generation == splits.context.splitPolicyGeneration;
#if UNITY_ENABLE_CHECKS
            if (!valid)
            {
                throw new InvalidOperationException(
                    $"The {typeName} passed to NativePassSplitBuilder does not belong to the native render pass currently " +
                    "being reviewed, or the builder is used outside the SplitNativePass call that received it. Cuts can " +
                    "only be requested on the native render pass being reviewed, during its own SplitNativePass call.");
            }
#endif
            return valid;
        }
    }

    // Compiler owned, reused across native render passes and across frames. Collects the cuts one controller asks
    // for, which the compiler then folds into its cumulative cut set before rebuilding the grouping.
    internal class NativePassSplitSet
    {
        readonly HashSet<int> m_PendingCuts = new HashSet<int>();

        CompilerContextData m_Context;
        int m_NativePassIdx = -1;
        int m_CallToken;

        internal CompilerContextData context => m_Context;

        // The native render pass being reviewed, a builder is only valid while this matches its own
        internal int nativePassIdx => m_NativePassIdx;

        // Identifies one SplitNativePass call, so a builder kept from an earlier call reviewing the same native render
        // pass index is still rejected
        internal int callToken => m_CallToken;

        internal HashSet<int> pendingCuts => m_PendingCuts;

        internal int BeginNativePass(CompilerContextData contextData, int nativePassIdx)
        {
            m_Context = contextData;
            m_NativePassIdx = nativePassIdx;
            m_PendingCuts.Clear();
            return ++m_CallToken;
        }

        internal void RequestCutBeforeGraphPass(int graphPassId)
        {
            if (graphPassId < 0)
                return;

            // A cut at the pass that already opens the native render pass would not split anything
            if (graphPassId == PassSplitInfoUtils.NonCulledGraphPassIdxToGraphPassId(m_Context, m_NativePassIdx, 0))
                return;

            m_PendingCuts.Add(graphPassId);
        }

        internal void ClearPendingCuts() => m_PendingCuts.Clear();

        // No native render pass is under review, so every builder is rejected until the next BeginNativePass
        internal void EndNativePass()
        {
            m_NativePassIdx = -1;
            ++m_CallToken;
            m_PendingCuts.Clear();
        }

        internal void Reset()
        {
            EndNativePass();
            m_Context = null;
        }
    }
}
