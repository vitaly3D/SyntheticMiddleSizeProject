using System;
using System.Runtime.CompilerServices;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule.NativeRenderPassCompiler;

namespace UnityEngine.Rendering.RenderGraphModule
{
    /// <summary>
    /// Read-only information about a single render graph resource in the context of a split decision.
    /// Returned by the accessor methods of <see cref="NativePassMergeInfo"/>, <see cref="SubPassMergeInfo"/>
    /// and <see cref="GraphPassMergeInfo"/>.
    /// </summary>
    /// <remarks>
    /// Valid for the duration of the current controller's split (see <see cref="IPassSplitController.EndSplit"/>), so
    /// it can be kept from one <see cref="IPassSplitController.SplitNativePass"/> call to the next, for instance to
    /// compare resources between native render passes. The native render passes are regrouped after each
    /// controller, so reading it later is invalid and throws when checks are enabled.
    /// </remarks>
    public readonly struct ResourceMergeInfo
    {
        internal readonly CompilerContextData m_Context;
        internal readonly int m_Generation;
        internal readonly ResourceHandle m_Handle;
        internal readonly AccessFlags m_AccessFlags;
        internal readonly int m_MipLevel;
        internal readonly int m_DepthSlice;
        internal readonly bool m_IsShadingRateImage;

        internal ResourceMergeInfo(CompilerContextData context, int generation, in ResourceHandle handle, AccessFlags accessFlags, int mipLevel, int depthSlice, bool isShadingRateImage = false)
        {
            m_Context = context;
            m_Generation = generation;
            m_Handle = handle;
            m_AccessFlags = accessFlags;
            m_MipLevel = mipLevel;
            m_DepthSlice = depthSlice;
            m_IsShadingRateImage = isShadingRateImage;
        }

        CompilerContextData context
        {
            get
            {
                PassSplitInfoUtils.CheckGeneration(m_Context, m_Generation);
                return m_Context;
            }
        }

        /// <summary>Whether this wrapper points at an actual resource.</summary>
        public bool isValid => m_Context != null && m_Handle.IsValid();

        /// <summary>
        /// Whether this and <paramref name="other"/> refer to the same render graph resource, for instance the same
        /// render target bound by two passes. The resource version, the access flags and the bound mip level and slice
        /// are ignored.
        /// </summary>
        /// <param name="other">The resource to compare with.</param>
        /// <returns>True if both refer to the same resource.</returns>
        public bool IsSameResource(in ResourceMergeInfo other) =>
            isValid && other.isValid && context == other.context &&
            m_Handle.index == other.m_Handle.index && m_Handle.type == other.m_Handle.type;

        /// <summary>
        /// Whether this and <paramref name="other"/> refer to the same resource bound at the same mip level and depth
        /// slice, i.e. what the compiler treats as the same attachment. The resource version and the access flags are
        /// ignored as by design they may be different in two passes.
        /// </summary>
        /// <param name="other">The resource to compare with.</param>
        /// <returns>True if both refer to the same subresource.</returns>
        public bool IsSameSubResource(in ResourceMergeInfo other) =>
            IsSameResource(other) && m_MipLevel == other.m_MipLevel && m_DepthSlice == other.m_DepthSlice;

        /// <summary>Resource name (e.g. "_CameraColorTexture"). Returns the name string the resource was created or imported with, or an empty string if it has none.</summary>
        public string name => m_Context != null ? PassSplitInfoUtils.ResourceName(context, m_Handle) : "";

        /// <summary>How this resource is accessed (Read, Write, ReadWrite, etc.).</summary>
        public AccessFlags access => m_AccessFlags;

        /// <summary>Mip level for this attachment binding.</summary>
        public int mipLevel => m_MipLevel;

        /// <summary>Depth slice for this attachment binding, -1 when all slices are bound.</summary>
        public int depthSlice => m_DepthSlice;

        /// <summary>Pixel format.</summary>
        public GraphicsFormat format => unversionedRef.graphicsFormat;

        /// <summary>Width in pixels.</summary>
        public int width => unversionedRef.width;

        /// <summary>Height in pixels.</summary>
        public int height => unversionedRef.height;

        /// <summary>Volume depth (1 for 2D textures).</summary>
        public int volumeDepth => unversionedRef.volumeDepth;

        /// <summary>MSAA sample count.</summary>
        public int samples => unversionedRef.msaaSamples;

        /// <summary>
        /// Whether this resource was requested as memoryless, by importing a memoryless surface or through its
        /// descriptor (<see cref="TextureDesc.memoryless"/>). Its contents only live in tile memory, so cuts that would
        /// separate its uses are refused. Textures the compiler itself makes memoryless because they are created and
        /// released inside one native render pass are only detected after the split, and report false here.
        /// </summary>
        public bool isMemoryless => unversionedRef.memoryLess;

        /// <summary>Whether this resource is imported (externally managed).</summary>
        public bool isImported => unversionedRef.isImported;

        /// <summary>Whether this resource is the backbuffer.</summary>
        public bool isBackBuffer => unversionedRef.isBackBuffer;

        /// <summary>
        /// Whether this attachment is the shading rate image of the native render pass it was obtained from, see
        /// <see cref="NativePassMergeInfo.attachments"/>. Always false for resources obtained from a subpass or a graph pass.
        /// </summary>
        public bool isShadingRateImage => m_IsShadingRateImage;

        /// <summary>Whether this resource binds to shader texture as multi sampled. See RenderTextureDescriptor.bindMS for details.</summary>
        public bool bindMS => unversionedRef.bindMS;

        /// <summary>
        /// Estimate the tile storage in bytes one pixel of this attachment occupies on chip, for its format and
        /// sample count. This is the value to compare against per pixel limits e.g. <see cref="SystemInfo.maxTiledPixelStorageSize"/>.
        /// </summary>
        /// <returns>The estimated number of bytes of tile memory per pixel.</returns>
        public int EstimateTileStorageBytesPerPixel() =>
            isValid ? PassSplitInfoUtils.EstimateTileStorageBytesPerPixel(unversionedRef) : 0;

        /// <summary>
        /// Estimate the size in bytes of one slice of the bound mip level of this attachment.
        /// Slices are not counted by design, as tile based GPUs generally process the slices of a
        /// layered attachment one at a time.
        /// This method is useful to estimate tile based memory occupied by this resource when bound as an attachment.
        /// It's not to check any memory heap requirements it does not consider slices and mips memory use.
        /// </summary>
        /// <returns>The estimated number of bytes of one slice of the bound subresource.</returns>
        public long EstimateAttachmentBytes() =>
            isValid ? PassSplitInfoUtils.EstimateAttachmentBytes(unversionedRef, m_MipLevel) : 0;

        // Indexes the resource table directly rather than going through CompilerContextData.UnversionedResourceData,
        // which takes the handle by 'in' and so cannot have its result returned by reference from a struct member
        ref readonly ResourceUnversionedData unversionedRef
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => ref context.resources.unversionedData[m_Handle.iType].ElementAt(m_Handle.index);
        }
    }

    /// <summary>
    /// Read-only information about a merged native render pass produced by the compiler.
    /// Wraps the group of merged subpasses a <see cref="IPassSplitController"/> may split.
    /// </summary>
    /// <remarks>
    /// Valid for the duration of the current controller's split (see <see cref="IPassSplitController.EndSplit"/>), so
    /// it can be kept from one <see cref="IPassSplitController.SplitNativePass"/> call to the next. The native render
    /// passes are regrouped after each controller, so reading it later throws when checks are enabled.
    /// </remarks>
    public readonly struct NativePassMergeInfo
    {
        internal readonly CompilerContextData m_Context;
        internal readonly int m_NativePassIdx;
        internal readonly int m_Generation;
        internal readonly int m_ValidNativePassIdx;
        internal readonly int m_ValidNativePassCount;

        internal NativePassMergeInfo(CompilerContextData context, int nativePassIdx, int generation, int validNativePassIdx, int validNativePassCount)
        {
            m_Context = context;
            m_NativePassIdx = nativePassIdx;
            m_Generation = generation;
            m_ValidNativePassIdx = validNativePassIdx;
            m_ValidNativePassCount = validNativePassCount;
        }

        CompilerContextData context
        {
            get
            {
                PassSplitInfoUtils.CheckGeneration(m_Context, m_Generation);
                return m_Context;
            }
        }

        /// <summary>
        /// Number of native subpasses in this native render pass. Zero for a native render pass that only
        /// contains passes without attachments. Each subpass may consist of one or more graph passes with the same attachments.
        /// </summary>
        public int subPassCount => PassSplitInfoUtils.SubPassCount(context, m_NativePassIdx);

        /// <summary>Number of (non-culled) graph passes merged into this native render pass.</summary>
        public int graphPassCount => PassSplitInfoUtils.GraphPassCount(context, m_NativePassIdx);

        /// <summary>Number of attachments used by the whole native render pass.</summary>
        public int attachmentCount => PassSplitInfoUtils.AttachmentCount(context, m_NativePassIdx);

        /// <summary>Width in pixels of the attachments of this native render pass.</summary>
        public int width => PassSplitInfoUtils.NativePassWidth(context, m_NativePassIdx);

        /// <summary>Height in pixels of the attachments of this native render pass.</summary>
        public int height => PassSplitInfoUtils.NativePassHeight(context, m_NativePassIdx);

        /// <summary>MSAA sample count of this native render pass.</summary>
        public int samples => PassSplitInfoUtils.NativePassSamples(context, m_NativePassIdx);

        /// <summary>Whether this native render pass binds a depth attachment.</summary>
        public bool hasDepth => PassSplitInfoUtils.NativePassHasDepth(context, m_NativePassIdx);

        /// <summary>Whether this native render pass uses foveated rasterization.</summary>
        public bool hasFoveatedRasterization => PassSplitInfoUtils.NativePassHasFoveatedRasterization(context, m_NativePassIdx);

        /// <summary>
        /// Whether this native render pass binds a shading rate image for variable rate shading. The image is one of the
        /// <see cref="attachments"/>, see <see cref="ResourceMergeInfo.isShadingRateImage"/>.
        /// </summary>
        public bool hasShadingRateImage => PassSplitInfoUtils.NativePassHasShadingRateImage(context, m_NativePassIdx);

        /// <summary>
        /// Index of this native render pass among all native render passes of the graph, in [0, nativePassCount).
        /// Native render passes holding a single graph pass are counted but not split candidates, so the values a controller
        /// sees can have gaps.
        /// </summary>
        public int nativePassIndex => m_ValidNativePassIdx;

        /// <summary>Total number of native render passes the compiler produced for this graph.</summary>
        public int nativePassCount => m_ValidNativePassCount;

        /// <summary>Get the i-th native subpass, in execution order.</summary>
        /// <param name="subPassIndex">Index in [0, subPassCount).</param>
        /// <returns>Read-only information about the subpass.</returns>
        public SubPassMergeInfo GetSubPass(int subPassIndex)
        {
            PassSplitInfoUtils.CheckRange(subPassIndex, subPassCount, nameof(subPassIndex));
            return new SubPassMergeInfo(context, m_NativePassIdx, m_Generation, subPassIndex);
        }

        /// <summary>Get the i-th merged graph pass, in execution order.</summary>
        /// <param name="graphPassIndex">Index in [0, graphPassCount).</param>
        /// <returns>Read-only information about the graph pass.</returns>
        public GraphPassMergeInfo GetGraphPass(int graphPassIndex)
        {
            PassSplitInfoUtils.CheckRange(graphPassIndex, graphPassCount, nameof(graphPassIndex));
            var graphPassId = PassSplitInfoUtils.NonCulledGraphPassIdxToGraphPassId(context, m_NativePassIdx, graphPassIndex);
            return new GraphPassMergeInfo(context, m_NativePassIdx, m_Generation, graphPassId);
        }

        /// <summary>Get resource info for the i-th attachment.</summary>
        /// <param name="attachmentIndex">Index in [0, attachmentCount).</param>
        /// <returns>Read-only information about the attachment.</returns>
        public ResourceMergeInfo GetAttachment(int attachmentIndex)
        {
            PassSplitInfoUtils.CheckRange(attachmentIndex, attachmentCount, nameof(attachmentIndex));
            return PassSplitInfoUtils.NativePassAttachment(context, m_NativePassIdx, attachmentIndex);
        }

        /// <summary>Allocation-free enumerable over the native subpasses of this native render pass.</summary>
        public SubPassEnumerable subPasses => new SubPassEnumerable(this);

        /// <summary>Allocation-free enumerable over the graph passes of this native render pass.</summary>
        public GraphPassEnumerable graphPasses => new GraphPassEnumerable(this, -1);

        /// <summary>
        /// Allocation-free enumerable over the attachments of this native render pass. Includes the shading rate image
        /// when variable rate shading is used, which the tile storage estimates leave out. Use
        /// <see cref="ResourceMergeInfo.isShadingRateImage"/> to skip it.
        /// </summary>
        public ResourceEnumerable attachments =>
            new ResourceEnumerable(context, m_NativePassIdx, m_Generation, ResourceListKind.NativePassAttachment, -1, -1, attachmentCount);

        /// <summary>
        /// Estimate the tile storage in bytes one pixel occupies on chip for the union of the attachments used by
        /// the subpasses from firstSubPass to lastSubPass, inclusive. Attachments shared by several subpasses are
        /// counted once, depth is included when the native render pass has depth. This is the number to compare
        /// against a per pixel tile memory budget when sizing a candidate group before cutting.
        /// </summary>
        /// <param name="firstSubPass">First subpass of the range, inclusive.</param>
        /// <param name="lastSubPass">Last subpass of the range, inclusive.</param>
        /// <returns>The estimated number of bytes of tile memory per pixel the range occupies.</returns>
        public int EstimateTileStorageBytesPerPixel(in SubPassMergeInfo firstSubPass, in SubPassMergeInfo lastSubPass) =>
            (int)PassSplitInfoUtils.Estimate(context, m_NativePassIdx, SubPassRangeMask(firstSubPass, lastSubPass), perPixel: true);

        /// <summary>
        /// Estimate the tile storage in bytes one pixel occupies on chip across all attachments of this native
        /// render pass, see <see cref="ResourceMergeInfo.EstimateTileStorageBytesPerPixel"/>.
        /// </summary>
        /// <returns>The estimated number of bytes of tile memory per pixel this native render pass occupies.</returns>
        public int EstimateTileStorageBytesPerPixel() =>
            (int)PassSplitInfoUtils.Estimate(context, m_NativePassIdx, AllAttachmentsMask(), perPixel: true);

        /// <summary>
        /// Estimate the size in bytes of the union of the attachments used by the subpasses from firstSubPass to
        /// lastSubPass, inclusive, counting attachments shared by several subpasses once. See
        /// <see cref="ResourceMergeInfo.EstimateAttachmentBytes"/> for how a single attachment is sized.
        /// </summary>
        /// <param name="firstSubPass">First subpass of the range, inclusive.</param>
        /// <param name="lastSubPass">Last subpass of the range, inclusive.</param>
        /// <returns>The estimated number of bytes of the attachments the range binds.</returns>
        public long EstimateAttachmentBytes(in SubPassMergeInfo firstSubPass, in SubPassMergeInfo lastSubPass) =>
            PassSplitInfoUtils.Estimate(context, m_NativePassIdx, SubPassRangeMask(firstSubPass, lastSubPass), perPixel: false);

        /// <summary>
        /// Estimate the size in bytes of all attachments of this native render pass, see
        /// <see cref="ResourceMergeInfo.EstimateAttachmentBytes"/> for how a single attachment is sized.
        /// </summary>
        /// <returns>The estimated number of bytes of the attachments this native render pass binds.</returns>
        public long EstimateAttachmentBytes() =>
            PassSplitInfoUtils.Estimate(context, m_NativePassIdx, AllAttachmentsMask(), perPixel: false);

        uint AllAttachmentsMask() => (1u << attachmentCount) - 1u;

        uint SubPassRangeMask(in SubPassMergeInfo firstSubPass, in SubPassMergeInfo lastSubPass)
        {
            var firstSubPassIdx = firstSubPass.subPassIndex;
            var lastSubPassIdx = lastSubPass.subPassIndex;
            if (lastSubPassIdx < firstSubPassIdx)
                (firstSubPassIdx, lastSubPassIdx) = (lastSubPassIdx, firstSubPassIdx);

            var attachmentMask = 0u;
            for (int subPassIdx = firstSubPassIdx; subPassIdx <= lastSubPassIdx; ++subPassIdx)
                attachmentMask |= PassSplitInfoUtils.SubPassAttachmentMask(context, m_NativePassIdx, subPassIdx);

            return attachmentMask;
        }
    }

    /// <summary>
    /// Read-only information about one native subpass inside a merged native render pass.
    /// Native subpasses are the primary axis for splitting: they are the granularity at which attachments are
    /// bound and at which tile cost is paid. Each subpass may consist of one or more graph passes with the same attachments.
    /// </summary>
    /// <remarks>
    /// Valid for the duration of the current controller's split (see <see cref="IPassSplitController.EndSplit"/>), but
    /// can only be passed to <see cref="NativePassSplitBuilder"/> during the
    /// <see cref="IPassSplitController.SplitNativePass"/> call that produced it. Reading it after the split ends
    /// throws when checks are enabled.
    /// </remarks>
    public readonly struct SubPassMergeInfo
    {
        internal readonly CompilerContextData m_Context;
        internal readonly int m_NativePassIdx;
        internal readonly int m_Generation;
        internal readonly int m_SubPassIdx;

        internal SubPassMergeInfo(CompilerContextData context, int nativePassIdx, int generation, int subPassIdx)
        {
            m_Context = context;
            m_NativePassIdx = nativePassIdx;
            m_Generation = generation;
            m_SubPassIdx = subPassIdx;
        }

        CompilerContextData context
        {
            get
            {
                PassSplitInfoUtils.CheckGeneration(m_Context, m_Generation);
                return m_Context;
            }
        }

        /// <summary>Index of this subpass in the parent native render pass, in [0, subPassCount).</summary>
        public int subPassIndex => m_SubPassIdx;

        /// <summary>MRT count for this subpass.</summary>
        public int colorAttachmentCount => PassSplitInfoUtils.SubPassDesc(context, m_NativePassIdx, m_SubPassIdx).colorOutputs.Length;

        /// <summary>Framebuffer fetch input count for this subpass.</summary>
        public int inputAttachmentCount => PassSplitInfoUtils.SubPassDesc(context, m_NativePassIdx, m_SubPassIdx).inputs.Length;

        /// <summary>Whether depth is bound. Depth is shared by the whole native render pass.</summary>
        public bool hasDepth => PassSplitInfoUtils.NativePassHasDepth(context, m_NativePassIdx);

        /// <summary>Whether this subpass only reads depth.</summary>
        public bool isDepthReadOnly => (flags & SubPassFlags.ReadOnlyDepth) != 0;

        /// <summary>The native subpass flags the compiler derived for this subpass.</summary>
        public SubPassFlags flags => PassSplitInfoUtils.SubPassDesc(context, m_NativePassIdx, m_SubPassIdx).flags;

        /// <summary>
        /// Number of graph passes folded into this subpass. More than one means they used identical
        /// attachments, or had no attachments at all.
        /// </summary>
        public int graphPassCount => PassSplitInfoUtils.SubPassGraphPassCount(context, m_NativePassIdx, m_SubPassIdx);

        /// <summary>Get resource info for the i-th color attachment.</summary>
        /// <param name="colorAttachmentIndex">Index in [0, colorAttachmentCount).</param>
        /// <returns>Read-only information about the attachment.</returns>
        public ResourceMergeInfo GetColorAttachment(int colorAttachmentIndex)
        {
            PassSplitInfoUtils.CheckRange(colorAttachmentIndex, colorAttachmentCount, nameof(colorAttachmentIndex));
            return PassSplitInfoUtils.SubPassColorAttachment(context, m_NativePassIdx, m_SubPassIdx, colorAttachmentIndex);
        }

        /// <summary>Get resource info for the i-th input attachment.</summary>
        /// <param name="inputAttachmentIndex">Index in [0, inputAttachmentCount).</param>
        /// <returns>Read-only information about the attachment.</returns>
        public ResourceMergeInfo GetInputAttachment(int inputAttachmentIndex)
        {
            PassSplitInfoUtils.CheckRange(inputAttachmentIndex, inputAttachmentCount, nameof(inputAttachmentIndex));
            return PassSplitInfoUtils.SubPassInputAttachment(context, m_NativePassIdx, m_SubPassIdx, inputAttachmentIndex);
        }

        /// <summary>Get resource info for the depth attachment.</summary>
        /// <returns>Read-only information about the depth attachment, or a default (invalid) value when the native render pass has no depth.</returns>
        public ResourceMergeInfo GetDepthAttachment() => PassSplitInfoUtils.NativePassDepthAttachment(context, m_NativePassIdx);

        /// <summary>Get the i-th graph pass folded into this subpass.</summary>
        /// <param name="graphPassIndexInSubPass">Index in [0, graphPassCount).</param>
        /// <returns>Read-only information about the graph pass.</returns>
        public GraphPassMergeInfo GetGraphPass(int graphPassIndexInSubPass)
        {
            PassSplitInfoUtils.CheckRange(graphPassIndexInSubPass, graphPassCount, nameof(graphPassIndexInSubPass));
            var graphPassId = PassSplitInfoUtils.GraphPassIdxInSubPassToGraphPassId(context, m_NativePassIdx, m_SubPassIdx, graphPassIndexInSubPass);
            return new GraphPassMergeInfo(context, m_NativePassIdx, m_Generation, graphPassId);
        }

        /// <summary>Allocation-free enumerable over the color attachments of this subpass.</summary>
        public ResourceEnumerable colorAttachments =>
            new ResourceEnumerable(context, m_NativePassIdx, m_Generation, ResourceListKind.SubPassColorAttachment, m_SubPassIdx, -1, colorAttachmentCount);

        /// <summary>Allocation-free enumerable over the input attachments of this subpass.</summary>
        public ResourceEnumerable inputAttachments =>
            new ResourceEnumerable(context, m_NativePassIdx, m_Generation, ResourceListKind.SubPassInputAttachment, m_SubPassIdx, -1, inputAttachmentCount);

        /// <summary>Allocation-free enumerable over the graph passes folded into this subpass.</summary>
        public GraphPassEnumerable graphPasses =>
            new GraphPassEnumerable(new NativePassMergeInfo(context, m_NativePassIdx, m_Generation, 0, 0), m_SubPassIdx);

        /// <summary>
        /// Estimate the tile storage in bytes one pixel of this subpass' attachments occupies on chip, depth
        /// included, see <see cref="ResourceMergeInfo.EstimateTileStorageBytesPerPixel"/>.
        /// </summary>
        /// <returns>The estimated number of bytes of tile memory per pixel this subpass occupies.</returns>
        public int EstimateTileStorageBytesPerPixel() =>
            (int)PassSplitInfoUtils.Estimate(context, m_NativePassIdx, AttachmentMask(), perPixel: true);

        /// <summary>
        /// Estimate the size in bytes of this subpass' attachments, depth included, see
        /// <see cref="ResourceMergeInfo.EstimateAttachmentBytes"/> for how a single attachment is sized.
        /// </summary>
        /// <returns>The estimated number of bytes of the attachments this subpass binds.</returns>
        public long EstimateAttachmentBytes() =>
            PassSplitInfoUtils.Estimate(context, m_NativePassIdx, AttachmentMask(), perPixel: false);

        uint AttachmentMask() => PassSplitInfoUtils.SubPassAttachmentMask(context, m_NativePassIdx, m_SubPassIdx);
    }

    /// <summary>
    /// Read-only information about a single render graph pass inside a merged native render pass.
    /// </summary>
    /// <remarks>
    /// Valid for the duration of the current controller's split (see <see cref="IPassSplitController.EndSplit"/>), but
    /// can only be passed to <see cref="NativePassSplitBuilder"/> during the
    /// <see cref="IPassSplitController.SplitNativePass"/> call that produced it. Reading it after the split ends
    /// throws when checks are enabled.
    /// </remarks>
    public readonly struct GraphPassMergeInfo
    {
        internal readonly CompilerContextData m_Context;
        internal readonly int m_NativePassIdx;
        internal readonly int m_Generation;
        internal readonly int m_GraphPassId;

        internal GraphPassMergeInfo(CompilerContextData context, int nativePassIdx, int generation, int graphPassId)
        {
            m_Context = context;
            m_NativePassIdx = nativePassIdx;
            m_Generation = generation;
            m_GraphPassId = graphPassId;
        }

        CompilerContextData context
        {
            get
            {
                PassSplitInfoUtils.CheckGeneration(m_Context, m_Generation);
                return m_Context;
            }
        }

        /// <summary>Name of the graph pass. Returns the name string the pass was recorded with, without allocating.</summary>
        /// <remarks>The name is the internal name used by URP. It may not exactly match the name shown in the UI (e.g graph viewer) as UI auto sanitized names. E.g. "DrawSkybox" is shown as "Draw Skybox" in the viewer.</remarks>
        public string name => PassSplitInfoUtils.GraphPassName(context, m_GraphPassId);

        /// <summary>
        /// Position in the parent native render pass' graph pass list, in [0, graphPassCount).
        /// Informational only.
        /// </summary>
        public int graphPassIndex => PassSplitInfoUtils.GraphPassIdToNonCulledGraphPassIdx(context, m_GraphPassId);

        /// <summary>
        /// The subpass this pass was folded into, or -1 for a pass without attachments recorded before the
        /// first subpass was opened. Informational only.
        /// </summary>
        public int subPassIndex => PassSplitInfoUtils.PassRef(context, m_GraphPassId).nativeSubPassIndex;

        /// <summary>Width in pixels of the attachments of this pass.</summary>
        public int width => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoWidth;

        /// <summary>Height in pixels of the attachments of this pass.</summary>
        public int height => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoHeight;

        /// <summary>Volume depth of the attachments of this pass.</summary>
        public int volumeDepth => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoVolumeDepth;

        /// <summary>MSAA sample count of the attachments of this pass.</summary>
        public int samples => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoSamples;

        /// <summary>Whether this pass binds a depth attachment.</summary>
        public bool hasDepth => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoHasDepth;

        /// <summary>MRT count of this pass, depth excluded.</summary>
        public int colorAttachmentCount => PassSplitInfoUtils.GraphPassColorAttachmentCount(context, m_GraphPassId);

        /// <summary>Framebuffer fetch input count of this pass.</summary>
        public int fragmentInputCount => PassSplitInfoUtils.PassRef(context, m_GraphPassId).numFragmentInputs;

        /// <summary>Number of textures this pass samples rather than binds as an attachment.</summary>
        public int sampledTextureCount => PassSplitInfoUtils.PassRef(context, m_GraphPassId).numSampledOnlyRaster;

        /// <summary>Number of random access (UAV) resources this pass uses.</summary>
        public int randomAccessResourceCount => PassSplitInfoUtils.PassRef(context, m_GraphPassId).numRandomAccessResources;

        /// <summary>Whether this pass runs on the async compute queue.</summary>
        public bool isAsyncCompute => PassSplitInfoUtils.PassRef(context, m_GraphPassId).asyncCompute;

        /// <summary>Whether this pass uses foveated rasterization.</summary>
        public bool hasFoveatedRasterization => PassSplitInfoUtils.PassRef(context, m_GraphPassId).hasFoveatedRasterization;

        /// <summary>Whether this pass binds a shading rate image.</summary>
        public bool hasShadingRateImage => PassSplitInfoUtils.PassRef(context, m_GraphPassId).fragmentInfoHasShadingRateImage;

        /// <summary>Whether this pass sets shading rate states.</summary>
        public bool hasShadingRateStates => PassSplitInfoUtils.PassRef(context, m_GraphPassId).hasShadingRateStates;

        /// <summary>The extended feature flags this pass was recorded with.</summary>
        public ExtendedFeatureFlags extendedFeatureFlags => PassSplitInfoUtils.PassRef(context, m_GraphPassId).extendedFeatureFlags;

        /// <summary>Get resource info for the i-th color attachment.</summary>
        /// <param name="colorAttachmentIndex">Index in [0, colorAttachmentCount).</param>
        /// <returns>Read-only information about the attachment.</returns>
        public ResourceMergeInfo GetColorAttachment(int colorAttachmentIndex)
        {
            PassSplitInfoUtils.CheckRange(colorAttachmentIndex, colorAttachmentCount, nameof(colorAttachmentIndex));
            return PassSplitInfoUtils.GraphPassColorAttachment(context, m_GraphPassId, colorAttachmentIndex);
        }

        /// <summary>Get resource info for the depth attachment.</summary>
        /// <returns>Read-only information about the depth attachment, or a default (invalid) value when this pass has no depth.</returns>
        public ResourceMergeInfo GetDepthAttachment() => PassSplitInfoUtils.GraphPassDepthAttachment(context, m_GraphPassId);

        /// <summary>Get resource info for the i-th fragment input.</summary>
        /// <param name="fragmentInputIndex">Index in [0, fragmentInputCount).</param>
        /// <returns>Read-only information about the fragment input.</returns>
        public ResourceMergeInfo GetFragmentInput(int fragmentInputIndex)
        {
            PassSplitInfoUtils.CheckRange(fragmentInputIndex, fragmentInputCount, nameof(fragmentInputIndex));
            return PassSplitInfoUtils.GraphPassFragmentInput(context, m_GraphPassId, fragmentInputIndex);
        }

        /// <summary>Allocation-free enumerable over the color attachments of this pass.</summary>
        public ResourceEnumerable colorAttachments =>
            new ResourceEnumerable(context, m_NativePassIdx, m_Generation, ResourceListKind.GraphPassColorAttachment, -1, m_GraphPassId, colorAttachmentCount);

        /// <summary>Allocation-free enumerable over the fragment inputs of this pass.</summary>
        public ResourceEnumerable fragmentInputs =>
            new ResourceEnumerable(context, m_NativePassIdx, m_Generation, ResourceListKind.GraphPassFragmentInput, -1, m_GraphPassId, fragmentInputCount);

        /// <summary>
        /// Estimate the tile storage in bytes one pixel of this pass's attachments occupies on chip: depth, color
        /// attachments and fragment inputs, each bound subresource counted once. See
        /// <see cref="ResourceMergeInfo.EstimateTileStorageBytesPerPixel"/>.
        /// </summary>
        /// <returns>The estimated number of bytes of tile memory per pixel this pass occupies.</returns>
        public int EstimateTileStorageBytesPerPixel() => (int)PassSplitInfoUtils.GraphPassEstimate(context, m_GraphPassId, perPixel: true);

        /// <summary>
        /// Estimate the size in bytes of this pass's attachments: depth, color attachments and fragment inputs,
        /// each bound subresource counted once. See <see cref="ResourceMergeInfo.EstimateAttachmentBytes"/> for how
        /// a single attachment is sized.
        /// </summary>
        /// <returns>The estimated number of bytes of the attachments this pass binds.</returns>
        public long EstimateAttachmentBytes() => PassSplitInfoUtils.GraphPassEstimate(context, m_GraphPassId, perPixel: false);
    }

    internal enum ResourceListKind
    {
        NativePassAttachment,
        SubPassColorAttachment,
        SubPassInputAttachment,
        GraphPassColorAttachment,
        GraphPassFragmentInput,
    }

    /// <summary>Allocation-free enumerable over a list of <see cref="ResourceMergeInfo"/>.</summary>
    public readonly struct ResourceEnumerable
    {
        readonly CompilerContextData m_Context;
        readonly int m_NativePassIdx;
        readonly int m_Generation;
        readonly ResourceListKind m_Kind;
        readonly int m_SubPassIdx;
        readonly int m_GraphPassId;
        readonly int m_Count;

        internal ResourceEnumerable(CompilerContextData context, int nativePassIdx, int generation, ResourceListKind kind, int subPassIdx, int graphPassId, int count)
        {
            m_Context = context;
            m_NativePassIdx = nativePassIdx;
            m_Generation = generation;
            m_Kind = kind;
            m_SubPassIdx = subPassIdx;
            m_GraphPassId = graphPassId;
            m_Count = count;
        }

        CompilerContextData context
        {
            get
            {
                PassSplitInfoUtils.CheckGeneration(m_Context, m_Generation);
                return m_Context;
            }
        }

        /// <summary>Number of elements this enumerable produces.</summary>
        public int count => m_Count;

        /// <summary>Returns an enumerator over the resources.</summary>
        /// <returns>A struct enumerator that does not allocate.</returns>
        public Enumerator GetEnumerator() => new Enumerator(this);

        /// <summary>Allocation-free enumerator over a list of <see cref="ResourceMergeInfo"/>.</summary>
        public struct Enumerator
        {
            ResourceEnumerable m_Owner;
            int m_ResourceIdx;

            internal Enumerator(in ResourceEnumerable owner)
            {
                m_Owner = owner;
                m_ResourceIdx = -1;
            }

            /// <summary>The resource the enumerator currently points at.</summary>
            public ResourceMergeInfo Current => m_Owner.Get(m_ResourceIdx);

            /// <summary>Advances the enumerator.</summary>
            /// <returns>True while the enumerator points at a valid element.</returns>
            public bool MoveNext() => ++m_ResourceIdx < m_Owner.m_Count;
        }

        ResourceMergeInfo Get(int resourceIdx)
        {
            switch (m_Kind)
            {
                case ResourceListKind.NativePassAttachment:
                    return PassSplitInfoUtils.NativePassAttachment(context, m_NativePassIdx, resourceIdx);

                case ResourceListKind.SubPassColorAttachment:
                    return PassSplitInfoUtils.SubPassColorAttachment(context, m_NativePassIdx, m_SubPassIdx, resourceIdx);

                case ResourceListKind.SubPassInputAttachment:
                    return PassSplitInfoUtils.SubPassInputAttachment(context, m_NativePassIdx, m_SubPassIdx, resourceIdx);

                case ResourceListKind.GraphPassColorAttachment:
                    return PassSplitInfoUtils.GraphPassColorAttachment(context, m_GraphPassId, resourceIdx);

                case ResourceListKind.GraphPassFragmentInput:
                    return PassSplitInfoUtils.GraphPassFragmentInput(context, m_GraphPassId, resourceIdx);

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
    }

    /// <summary>Allocation-free enumerable over the native subpasses of a native render pass.</summary>
    public readonly struct SubPassEnumerable
    {
        readonly NativePassMergeInfo m_NativePass;

        internal SubPassEnumerable(in NativePassMergeInfo nativePass)
        {
            m_NativePass = nativePass;
        }

        /// <summary>Number of elements this enumerable produces.</summary>
        public int count => m_NativePass.subPassCount;

        /// <summary>Returns an enumerator over the subpasses.</summary>
        /// <returns>A struct enumerator that does not allocate.</returns>
        public Enumerator GetEnumerator() => new Enumerator(m_NativePass);

        /// <summary>Allocation-free enumerator over the native subpasses of a native render pass.</summary>
        public struct Enumerator
        {
            NativePassMergeInfo m_NativePass;
            int m_SubPassIdx;

            internal Enumerator(in NativePassMergeInfo nativePass)
            {
                m_NativePass = nativePass;
                m_SubPassIdx = -1;
            }

            /// <summary>The subpass the enumerator currently points at.</summary>
            public SubPassMergeInfo Current => m_NativePass.GetSubPass(m_SubPassIdx);

            /// <summary>Advances the enumerator.</summary>
            /// <returns>True while the enumerator points at a valid element.</returns>
            public bool MoveNext() => ++m_SubPassIdx < m_NativePass.subPassCount;
        }
    }

    /// <summary>Allocation-free enumerable over the graph passes of a native render pass or of one of its subpasses.</summary>
    public readonly struct GraphPassEnumerable
    {
        readonly NativePassMergeInfo m_NativePass;
        readonly int m_SubPassIdx;

        internal GraphPassEnumerable(in NativePassMergeInfo nativePass, int subPassIdx)
        {
            m_NativePass = nativePass;
            m_SubPassIdx = subPassIdx;
        }

        /// <summary>Number of elements this enumerable produces.</summary>
        public int count => GetCount();

        /// <summary>Returns an enumerator over the graph passes.</summary>
        /// <returns>A struct enumerator that does not allocate.</returns>
        public Enumerator GetEnumerator() => new Enumerator(this);

        /// <summary>Allocation-free enumerator over the graph passes of a native render pass or of one of its subpasses.</summary>
        public struct Enumerator
        {
            GraphPassEnumerable m_Owner;
            int m_GraphPassIdx;

            internal Enumerator(in GraphPassEnumerable owner)
            {
                m_Owner = owner;
                m_GraphPassIdx = -1;
            }

            /// <summary>The graph pass the enumerator currently points at.</summary>
            public GraphPassMergeInfo Current => m_Owner.Get(m_GraphPassIdx);

            /// <summary>Advances the enumerator.</summary>
            /// <returns>True while the enumerator points at a valid element.</returns>
            public bool MoveNext() => ++m_GraphPassIdx < m_Owner.GetCount();
        }

        int GetCount() => m_SubPassIdx < 0 ? m_NativePass.graphPassCount : m_NativePass.GetSubPass(m_SubPassIdx).graphPassCount;

        GraphPassMergeInfo Get(int graphPassIdx) =>
            m_SubPassIdx < 0 ? m_NativePass.GetGraphPass(graphPassIdx) : m_NativePass.GetSubPass(m_SubPassIdx).GetGraphPass(graphPassIdx);
    }

    // Shared, allocation-free accessors used by the public *MergeInfo views. Keeping them here rather than in the
    // structs lets the enumerators reuse the exact same lookups as the indexed accessors.
    static class PassSplitInfoUtils
    {
        // Unlike most RenderGraph validation, CheckRange and CheckGeneration are not stripped without
        // UNITY_ENABLE_CHECKS. Controllers are usually only active on device, where release players never run the
        // checks, and a stale or out of range info struct would silently read recycled native memory. They only run
        // during uncached compiles.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CheckRange(int index, int count, string name)
        {
            if ((uint)index >= (uint)count)
                throw new ArgumentOutOfRangeException(name, $"Index must be in range of [0, {count}[.");
        }

        internal static void CheckGeneration(CompilerContextData context, int generation)
        {
            if (context != null && context.splitPolicyGeneration != generation)
            {
                throw new InvalidOperationException(
                    "This pass split info struct is no longer valid. Info structs can be read until the end of the " +
                    "IPassSplitController sweep that produced them (EndSplit). The native render passes are regrouped " +
                    "after each controller, so they cannot be kept for later controllers, compilations or frames.");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref PassData PassRef(CompilerContextData context, int graphPassId) => ref context.passData.ElementAt(graphPassId);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref NativePassData NativePassRef(CompilerContextData context, int nativePassIdx) => ref context.nativePassData.ElementAt(nativePassIdx);

        // Reads names from the recorded graph rather than from CompilerContextData.passNames/resourceNames, which are
        // only filled with UNITY_ENABLE_CHECKS and so are empty in release players
        internal static string GraphPassName(CompilerContextData context, int graphPassId)
        {
            var renderPasses = context.splitPolicyRenderPasses;
            return (renderPasses != null ? renderPasses[graphPassId].name : context.GetPassName(graphPassId)) ?? "";
        }

        internal static string ResourceName(CompilerContextData context, in ResourceHandle handle)
        {
            if (!handle.IsValid())
                return "";

            var resources = context.splitPolicyResources;
            // Created textures without a name in their TextureDesc have a null name
            return (resources != null ? resources.GetRenderGraphResourceName(handle) : context.GetResourceName(handle)) ?? "";
        }

        internal static int SubPassCount(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).numNativeSubPasses;

        internal static int GraphPassCount(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).numGraphPasses;

        internal static int AttachmentCount(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).fragments.size;

        internal static int NativePassWidth(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).width;

        internal static int NativePassHeight(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).height;

        internal static int NativePassSamples(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).samples;

        internal static bool NativePassHasDepth(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).hasDepth;

        internal static bool NativePassHasFoveatedRasterization(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).hasFoveatedRasterization;

        internal static bool NativePassHasShadingRateImage(CompilerContextData context, int nativePassIdx) => NativePassRef(context, nativePassIdx).hasShadingRateImage;

        internal static ref SubPassDescriptor SubPassDesc(CompilerContextData context, int nativePassIdx, int subPassIdx)
        {
            ref var nativePass = ref NativePassRef(context, nativePassIdx);
            return ref context.nativeSubPassData.ElementAt(nativePass.firstNativeSubPass + subPassIdx);
        }

        // Only ever called through an info struct that just validated its generation, so the current one is its own
        internal static ResourceMergeInfo MakeResourceInfo(CompilerContextData context, in PassFragmentData fragment, bool isShadingRateImage = false) =>
            new ResourceMergeInfo(context, context.splitPolicyGeneration, fragment.resource, fragment.accessFlags, fragment.mipLevel, fragment.depthSlice, isShadingRateImage);

        internal static ResourceMergeInfo NativePassAttachment(CompilerContextData context, int nativePassIdx, int attachmentIdx)
        {
            ref var nativePass = ref NativePassRef(context, nativePassIdx);
            return MakeResourceInfo(context, nativePass.fragments[attachmentIdx], attachmentIdx == nativePass.shadingRateImageIndex);
        }

        internal static ResourceMergeInfo NativePassDepthAttachment(CompilerContextData context, int nativePassIdx)
        {
            ref var nativePass = ref NativePassRef(context, nativePassIdx);
            if (!nativePass.hasDepth)
                return default;

            // Depth is by design always attachment 0 of a native render pass
            return MakeResourceInfo(context, nativePass.fragments[0]);
        }

        internal static ResourceMergeInfo SubPassColorAttachment(CompilerContextData context, int nativePassIdx, int subPassIdx, int colorAttachmentIdx)
        {
            var attachmentIdx = SubPassDesc(context, nativePassIdx, subPassIdx).colorOutputs[colorAttachmentIdx];
            return NativePassAttachment(context, nativePassIdx, attachmentIdx);
        }

        internal static ResourceMergeInfo SubPassInputAttachment(CompilerContextData context, int nativePassIdx, int subPassIdx, int inputAttachmentIdx)
        {
            var attachmentIdx = SubPassDesc(context, nativePassIdx, subPassIdx).inputs[inputAttachmentIdx];
            return NativePassAttachment(context, nativePassIdx, attachmentIdx);
        }

        internal static int GraphPassColorAttachmentCount(CompilerContextData context, int graphPassId)
        {
            ref var pass = ref PassRef(context, graphPassId);
            return pass.numFragments - (pass.fragmentInfoHasDepth ? 1 : 0);
        }

        internal static ResourceMergeInfo GraphPassColorAttachment(CompilerContextData context, int graphPassId, int colorAttachmentIdx)
        {
            ref var pass = ref PassRef(context, graphPassId);
            var colorOffset = pass.fragmentInfoHasDepth ? 1 : 0;
            return MakeResourceInfo(context, context.fragmentData.ElementAt(pass.firstFragment + colorOffset + colorAttachmentIdx));
        }

        internal static ResourceMergeInfo GraphPassDepthAttachment(CompilerContextData context, int graphPassId)
        {
            ref var pass = ref PassRef(context, graphPassId);
            if (!pass.fragmentInfoHasDepth)
                return default;

            return MakeResourceInfo(context, context.fragmentData.ElementAt(pass.firstFragment));
        }

        internal static ResourceMergeInfo GraphPassFragmentInput(CompilerContextData context, int graphPassId, int fragmentInputIdx)
        {
            ref var pass = ref PassRef(context, graphPassId);
            return MakeResourceInfo(context, context.fragmentData.ElementAt(pass.firstFragmentInput + fragmentInputIdx));
        }

        internal static long GraphPassEstimate(CompilerContextData context, int graphPassId, bool perPixel)
        {
            ref var pass = ref PassRef(context, graphPassId);
            var fragments = pass.Fragments(context);

            var total = 0L;
            foreach (ref readonly var fragment in fragments)
                total += Estimate(context, fragment, perPixel);

            foreach (ref readonly var fragmentInput in pass.FragmentInputs(context))
            {
                // A fragment input that this pass also binds as a render attachment only occupies tile memory once
                var alreadyCounted = false;
                foreach (ref readonly var fragment in fragments)
                {
                    if (!PassFragmentData.SameSubResource(fragment, fragmentInput))
                        continue;

                    alreadyCounted = true;
                    break;
                }

                if (!alreadyCounted)
                    total += Estimate(context, fragmentInput, perPixel);
            }

            return total;
        }

        // Graph passes are identified in three ways in the helpers below:
        // - graphPassId: index into CompilerContextData.passData, i.e. the whole graph, culled passes included.
        // - nonCulledGraphPassIdx: position among the non-culled graph passes of a native render pass, the value
        //   GraphPassMergeInfo.graphPassIndex reports. A native render pass spans a range of graph pass ids that can
        //   include culled passes, which are not part of it, so the two differ.
        // - graphPassIdxInSubPass: position among the graph passes of one native subpass.
        internal static int NonCulledGraphPassIdxToGraphPassId(CompilerContextData context, int nativePassIdx, int nonCulledGraphPassIdx) =>
            context.splitPolicyLookup.NonCulledGraphPassIdxToGraphPassId(nativePassIdx, nonCulledGraphPassIdx);

        internal static int GraphPassIdToNonCulledGraphPassIdx(CompilerContextData context, int graphPassId) =>
            context.splitPolicyLookup.GraphPassIdToNonCulledGraphPassIdx(graphPassId);

        internal static int SubPassGraphPassCount(CompilerContextData context, int nativePassIdx, int subPassIdx) =>
            context.splitPolicyLookup.SubPassGraphPassCount(SubPassIdxToNativeSubPassDataIdx(context, nativePassIdx, subPassIdx));

        internal static int GraphPassIdxInSubPassToGraphPassId(CompilerContextData context, int nativePassIdx, int subPassIdx, int graphPassIdxInSubPass) =>
            context.splitPolicyLookup.GraphPassIdxInSubPassToGraphPassId(SubPassIdxToNativeSubPassDataIdx(context, nativePassIdx, subPassIdx), graphPassIdxInSubPass);

        // The subpasses of all native render passes are packed in CompilerContextData.nativeSubPassData
        static int SubPassIdxToNativeSubPassDataIdx(CompilerContextData context, int nativePassIdx, int subPassIdx) =>
            NativePassRef(context, nativePassIdx).firstNativeSubPass + subPassIdx;

        // The graph pass that opens the given native subpass: graph passes without attachments only ever trail the
        // subpass that was open when they were merged, so the first graph pass of a subpass is the one opening it
        internal static int SubPassIdxToOpeningGraphPassId(CompilerContextData context, int nativePassIdx, int subPassIdx) =>
            GraphPassIdxInSubPassToGraphPassId(context, nativePassIdx, subPassIdx, 0);

        // The graph pass following graphPassId in the same native render pass, or -1 when graphPassId is its last one.
        // Steps in non-culled index space: graphPassId + 1 can be a culled pass, or a pass of another native render pass.
        internal static int NextNonCulledGraphPassId(CompilerContextData context, int nativePassIdx, int graphPassId)
        {
            var nextNonCulledGraphPassIdx = GraphPassIdToNonCulledGraphPassIdx(context, graphPassId) + 1;
            return nextNonCulledGraphPassIdx < NativePassRef(context, nativePassIdx).numGraphPasses
                ? NonCulledGraphPassIdxToGraphPassId(context, nativePassIdx, nextNonCulledGraphPassIdx)
                : -1;
        }

        internal static uint SubPassAttachmentMask(CompilerContextData context, int nativePassIdx, int subPassIdx)
        {
            ref var desc = ref SubPassDesc(context, nativePassIdx, subPassIdx);

            var attachmentMask = 0u;
            for (int colorAttachmentIdx = 0; colorAttachmentIdx < desc.colorOutputs.Length; ++colorAttachmentIdx)
            {
                var attachmentIdx = desc.colorOutputs[colorAttachmentIdx];
                if (attachmentIdx >= 0)
                    attachmentMask |= 1u << attachmentIdx;
            }

            for (int inputAttachmentIdx = 0; inputAttachmentIdx < desc.inputs.Length; ++inputAttachmentIdx)
            {
                var attachmentIdx = desc.inputs[inputAttachmentIdx];
                if (attachmentIdx >= 0)
                    attachmentMask |= 1u << attachmentIdx;
            }

            // Depth is shared by the whole native render pass and always lives at attachment 0
            if (NativePassHasDepth(context, nativePassIdx))
                attachmentMask |= 1u;

            return attachmentMask;
        }

        internal static long Estimate(CompilerContextData context, int nativePassIdx, uint attachmentMask, bool perPixel)
        {
            ref var nativePass = ref NativePassRef(context, nativePassIdx);

            var total = 0L;
            for (int attachmentIdx = 0; attachmentIdx < nativePass.fragments.size; ++attachmentIdx)
            {
                // The shading rate image is read by the rasterizer, it does not take tile memory
                if ((attachmentMask & (1u << attachmentIdx)) == 0 || attachmentIdx == nativePass.shadingRateImageIndex)
                    continue;

                total += Estimate(context, nativePass.fragments[attachmentIdx], perPixel);
            }

            return total;
        }

        static long Estimate(CompilerContextData context, in PassFragmentData fragment, bool perPixel)
        {
            ref readonly var resource = ref context.UnversionedResourceData(fragment.resource);
            return perPixel ? EstimateTileStorageBytesPerPixel(resource) : EstimateAttachmentBytes(resource, fragment.mipLevel);
        }

        internal static int EstimateTileStorageBytesPerPixel(in ResourceUnversionedData resource) =>
            SystemInfo.GetTiledRenderTargetStorageSize(resource.graphicsFormat, resource.msaaSamples);

        // One slice of the bound mip level: tile based GPUs process the slices of a layered attachment one at a time
        internal static long EstimateAttachmentBytes(in ResourceUnversionedData resource, int mipLevel)
        {
            long width = Math.Max(1, resource.width >> mipLevel);
            long height = Math.Max(1, resource.height >> mipLevel);
            return EstimateTileStorageBytesPerPixel(resource) * width * height;
        }
    }

    // Native render passes span a range of graph pass ids that can include culled passes, which are not part of them.
    // This lookup lists the non-culled graph passes of every native render pass once per controller sweep, so the info
    // structs can index them directly instead of scanning the range on every access. See the conversion helpers of
    // PassSplitInfoUtils for the index spaces involved. Compiler owned and reused, the arrays only grow.
    internal sealed class PassSplitLookup
    {
        // Non-culled graph pass ids, grouped per native render pass in execution order
        int[] m_NonCulledGraphPassIds = Array.Empty<int>();

        // Per nativePassIdx, where the entries of that native render pass start in m_NonCulledGraphPassIds
        int[] m_FirstEntryPerNativePassIdx = Array.Empty<int>();

        // Per graphPassId, its nonCulledGraphPassIdx. Only written for non-culled graph passes of a native render pass
        int[] m_NonCulledGraphPassIdxPerGraphPassId = Array.Empty<int>();

        // Per nativeSubPassDataIdx (index into CompilerContextData.nativeSubPassData), where the graph passes of that
        // subpass start in m_NonCulledGraphPassIds, and how many there are. They are contiguous, as subpass indices never
        // decrease within a native render pass.
        int[] m_FirstEntryPerNativeSubPassDataIdx = Array.Empty<int>();
        int[] m_GraphPassCountPerNativeSubPassDataIdx = Array.Empty<int>();

        internal void Build(CompilerContextData context)
        {
            EnsureCapacity(ref m_NonCulledGraphPassIds, context.passData.Length);
            EnsureCapacity(ref m_NonCulledGraphPassIdxPerGraphPassId, context.passData.Length);
            EnsureCapacity(ref m_FirstEntryPerNativePassIdx, context.nativePassData.Length);
            EnsureCapacity(ref m_FirstEntryPerNativeSubPassDataIdx, context.nativeSubPassData.Length);
            EnsureCapacity(ref m_GraphPassCountPerNativeSubPassDataIdx, context.nativeSubPassData.Length);

            var entryCount = 0;
            for (int nativePassIdx = 0; nativePassIdx < context.nativePassData.Length; ++nativePassIdx)
            {
                ref var nativePass = ref context.nativePassData.ElementAt(nativePassIdx);
                if (!nativePass.IsValid())
                    continue;

                m_FirstEntryPerNativePassIdx[nativePassIdx] = entryCount;

                var nonCulledGraphPassIdx = 0;
                var nextSubPassIdx = 0;
                for (int graphPassId = nativePass.firstGraphPass; graphPassId <= nativePass.lastGraphPass; ++graphPassId)
                {
                    ref var pass = ref context.passData.ElementAt(graphPassId);
                    if (pass.culled)
                        continue;

                    // The first graph pass of each subpass opens it; -1 marks leading passes without attachments that
                    // were merged before the first subpass was opened and belong to no subpass
                    while (nextSubPassIdx <= pass.nativeSubPassIndex)
                    {
                        var nativeSubPassDataIdx = nativePass.firstNativeSubPass + nextSubPassIdx++;
                        m_FirstEntryPerNativeSubPassDataIdx[nativeSubPassDataIdx] = entryCount;
                        m_GraphPassCountPerNativeSubPassDataIdx[nativeSubPassDataIdx] = 0;
                    }

                    if (pass.nativeSubPassIndex >= 0)
                        m_GraphPassCountPerNativeSubPassDataIdx[nativePass.firstNativeSubPass + pass.nativeSubPassIndex]++;

                    m_NonCulledGraphPassIds[entryCount++] = graphPassId;
                    m_NonCulledGraphPassIdxPerGraphPassId[graphPassId] = nonCulledGraphPassIdx++;
                }

                Debug.Assert(nonCulledGraphPassIdx == nativePass.numGraphPasses, "Native render pass graph pass count out of sync with its range.");
            }
        }

        internal int NonCulledGraphPassIdxToGraphPassId(int nativePassIdx, int nonCulledGraphPassIdx) =>
            m_NonCulledGraphPassIds[m_FirstEntryPerNativePassIdx[nativePassIdx] + nonCulledGraphPassIdx];

        internal int GraphPassIdToNonCulledGraphPassIdx(int graphPassId) => m_NonCulledGraphPassIdxPerGraphPassId[graphPassId];

        internal int SubPassGraphPassCount(int nativeSubPassDataIdx) => m_GraphPassCountPerNativeSubPassDataIdx[nativeSubPassDataIdx];

        internal int GraphPassIdxInSubPassToGraphPassId(int nativeSubPassDataIdx, int graphPassIdxInSubPass) =>
            m_NonCulledGraphPassIds[m_FirstEntryPerNativeSubPassDataIdx[nativeSubPassDataIdx] + graphPassIdxInSubPass];

        static void EnsureCapacity(ref int[] array, int size)
        {
            if (array.Length < size)
                array = new int[Math.Max(size, array.Length * 2)];
        }
    }
}
