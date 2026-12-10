using NUnit.Framework;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.NativeRenderPassCompiler;
using UnityEngine.Rendering.Universal;

namespace UnityEngine.Rendering.Tests
{
    class DrawScreenSpaceUIPassTests
    {
        // Any size shared by both targets lets them merge.
        const int k_Width = 2220;
        const int k_Height = 1080;

        class FinalBlitPassData
        {
        }

        RenderGraph m_RenderGraph;
        DrawScreenSpaceUIPass m_Pass;
        Material m_SeedBlitMaterial;
        RTHandle m_Backbuffer;
        RTHandle m_CompositeBuffer;
        RTHandle m_CameraColor;
        bool? m_PreviousCompilationCaching;

        [SetUp]
        public void SetUp()
        {
            m_PreviousCompilationCaching = RenderGraph.s_EnableCompilationCachingForTests;
            RenderGraph.s_EnableCompilationCachingForTests = false;
            m_RenderGraph = new RenderGraph("DrawScreenSpaceUIPassTests");
            var shader = Shader.Find("Hidden/InternalErrorShader");
            Assert.IsNotNull(shader);
            m_SeedBlitMaterial = new Material(shader);
            m_Pass = new DrawScreenSpaceUIPass(RenderPassEvent.AfterRendering, seedBlitMaterial: m_SeedBlitMaterial);
            m_Backbuffer = RTHandles.Alloc(BuiltinRenderTextureType.CameraTarget, "Backbuffer");
            m_CompositeBuffer = RTHandles.Alloc(new RenderTargetIdentifier(Shader.PropertyToID("_TestOverlayCompositeBuffer")), "OverlayCompositeBuffer");
            m_CameraColor = RTHandles.Alloc(new RenderTargetIdentifier(Shader.PropertyToID("_TestCameraColor")), "CameraColor");
        }

        [TearDown]
        public void TearDown()
        {
            // The tests record and compile without executing the graph
            m_RenderGraph.RenderGraphState = RenderGraphState.Idle;
            m_RenderGraph.Cleanup();
            m_Pass.Dispose();
            m_Backbuffer.Release();
            m_CompositeBuffer.Release();
            m_CameraColor.Release();
            Object.DestroyImmediate(m_SeedBlitMaterial);
            RenderGraph.s_EnableCompilationCachingForTests = m_PreviousCompilationCaching;
        }

        static RenderTargetInfo ScreenSizedTargetInfo()
        {
            return new RenderTargetInfo
            {
                width = k_Width,
                height = k_Height,
                volumeDepth = 1,
                msaaSamples = 1,
                format = GraphicsFormat.R8G8B8A8_SRGB,
            };
        }

        // Records the composite seed blit followed by a raster pass on the backbuffer, the order URP records the
        // seed and the final blit in, and returns the compiled graph.
        CompilerContextData RecordSeedThenFinalBlit(bool keepOutOfNativeRenderPass)
        {
            var info = ScreenSizedTargetInfo();
            var backbuffer = m_RenderGraph.ImportTexture(m_Backbuffer, info, new ImportResourceParams());
            var composite = m_RenderGraph.ImportTexture(m_CompositeBuffer, info, new ImportResourceParams());
            var cameraColor = m_RenderGraph.ImportTexture(m_CameraColor, info, new ImportResourceParams());

            m_Pass.AddViewportBlitPass(m_RenderGraph, cameraColor, composite, new Rect(0, 0, k_Width, k_Height),
                sampler: null, passName: "Seed", keepOutOfNativeRenderPass: keepOutOfNativeRenderPass);

            using (var builder = m_RenderGraph.AddRasterRenderPass<FinalBlitPassData>("FinalBlit", out _))
            {
                builder.UseTexture(cameraColor, AccessFlags.Read);
                builder.SetRenderAttachment(backbuffer, 0, AccessFlags.Write);
                builder.SetRenderFunc((FinalBlitPassData data, RasterGraphContext context) => { });
                builder.AllowPassCulling(false);
            }

            return m_RenderGraph.CompileNativeRenderGraph(m_RenderGraph.ComputeGraphHash()).contextData;
        }

        [Test]
        public void ViewportBlit_ByDefault_MergesIntoTheBackbufferNativeRenderPass()
        {
            var ctx = RecordSeedThenFinalBlit(keepOutOfNativeRenderPass: false);

            ref readonly var seed = ref ctx.passData.ElementAt(0);
            ref readonly var finalBlit = ref ctx.passData.ElementAt(1);
            Assert.IsFalse(seed.culled);
            Assert.AreEqual(RenderGraphPassType.Raster, seed.type);
            Assert.AreEqual(finalBlit.nativePassIndex, seed.nativePassIndex,
                "The test setup must reproduce the merge that keepOutOfNativeRenderPass exists to prevent.");
        }

        [Test]
        public void ViewportBlit_KeptOutOfNativeRenderPass_DoesNotShareTheBackbufferNativeRenderPass()
        {
            var ctx = RecordSeedThenFinalBlit(keepOutOfNativeRenderPass: true);

            ref readonly var seed = ref ctx.passData.ElementAt(0);
            ref readonly var finalBlit = ref ctx.passData.ElementAt(1);
            Assert.IsFalse(seed.culled, "The seed blit writes an imported buffer and must still run.");

            foreach (var nativePass in ctx.GetNativePasses())
            {
                bool containsSeed = seed.passId >= nativePass.firstGraphPass && seed.passId <= nativePass.lastGraphPass;
                bool containsFinalBlit = finalBlit.passId >= nativePass.firstGraphPass && finalBlit.passId <= nativePass.lastGraphPass;
                Assert.IsFalse(containsSeed && containsFinalBlit, "The seed blit shares a native render pass with the backbuffer pass.");
            }
        }

        [TestCase(SwapchainPreTransform.Identity, false)]
        [TestCase(SwapchainPreTransform.Rotate90, true)]
        [TestCase(SwapchainPreTransform.Rotate180, true)]
        [TestCase(SwapchainPreTransform.Rotate270, true)]
        public void SeedBlit_KeptOutOfNativeRenderPass_WheneverTheBackbufferIsPreTransformed(SwapchainPreTransform preTransform, bool expected)
        {
            Assert.AreEqual(expected, DrawScreenSpaceUIPass.KeepsSeedOutOfNativeRenderPass(preTransform));
        }
    }
}
