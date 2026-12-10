using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEditor.Rendering.Universal.Tests
{
    class ReflectionProbePathTests
    {
        UniversalRenderPipelineAsset m_Asset;

        [SetUp]
        public void SetUp()
        {
            m_Asset = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(m_Asset);
        }

        UniversalLightData CreateLightData(RenderingMode renderingMode)
        {
            return new UniversalLightData
            {
                reflectionProbeBlending = m_Asset.ShouldUseReflectionProbeBlending(),
                reflectionProbeAtlas = m_Asset.ShouldUseReflectionProbeAtlasBlending(renderingMode),
            };
        }

        void Configure(GPUResidentDrawerMode drawerMode, bool blending, bool atlas)
        {
            m_Asset.gpuResidentDrawerMode = drawerMode;
            m_Asset.reflectionProbeBlending = blending;
            m_Asset.reflectionProbeAtlas = atlas;
        }

        static bool UsesClusterLightLoop(RenderingMode renderingMode) =>
            renderingMode == RenderingMode.ForwardPlus || renderingMode == RenderingMode.DeferredPlus;

        [Test]
        public void ProbeBlending_IsOnWhenEnabledOrForcedByGPUResidentDrawer(
            [Values(GPUResidentDrawerMode.Disabled, GPUResidentDrawerMode.InstancedDrawing)] GPUResidentDrawerMode drawerMode,
            [Values] bool blending,
            [Values] bool atlas)
        {
            Configure(drawerMode, blending, atlas);

            bool expected = blending || drawerMode != GPUResidentDrawerMode.Disabled;
            Assert.AreEqual(expected, m_Asset.ShouldUseReflectionProbeBlending());
        }

        [Test]
        public void ProbeAtlas_IsUsedWhenBlendingWithAtlasOrDeferredPlusOrGPUResidentDrawer(
            [Values(GPUResidentDrawerMode.Disabled, GPUResidentDrawerMode.InstancedDrawing)] GPUResidentDrawerMode drawerMode,
            [Values] RenderingMode renderingMode,
            [Values] bool blending,
            [Values] bool atlas)
        {
            Configure(drawerMode, blending, atlas);

            bool expected = drawerMode != GPUResidentDrawerMode.Disabled ||
                (blending && (atlas || renderingMode == RenderingMode.DeferredPlus));
            Assert.AreEqual(expected, m_Asset.ShouldUseReflectionProbeAtlasBlending(renderingMode));
        }

        [Test]
        public void ShaderSamplesTheAtlasOnlyInClusterLightLoopWithAtlasBlending(
            [Values(GPUResidentDrawerMode.Disabled, GPUResidentDrawerMode.InstancedDrawing)] GPUResidentDrawerMode drawerMode,
            [Values] RenderingMode renderingMode,
            [Values] bool blending,
            [Values] bool atlas)
        {
            Configure(drawerMode, blending, atlas);
            var lightData = CreateLightData(renderingMode);

            bool expected = UsesClusterLightLoop(renderingMode) &&
                (drawerMode != GPUResidentDrawerMode.Disabled || (blending && (atlas || renderingMode == RenderingMode.DeferredPlus)));
            Assert.AreEqual(expected, ForwardLights.UsesReflectionProbeAtlas(lightData, UsesClusterLightLoop(renderingMode)));
        }

        [Test]
        public void PerObjectProbesAreRequestedWheneverTheShaderSamplesThem(
            [Values(GPUResidentDrawerMode.Disabled, GPUResidentDrawerMode.InstancedDrawing)] GPUResidentDrawerMode drawerMode,
            [Values] RenderingMode renderingMode,
            [Values] bool blending,
            [Values] bool atlas)
        {
            Configure(drawerMode, blending, atlas);
            var lightData = CreateLightData(renderingMode);

            bool shaderSamplesAtlas = ForwardLights.UsesReflectionProbeAtlas(lightData, UsesClusterLightLoop(renderingMode));
            var perObjectData = UniversalRenderPipeline.GetPerObjectLightFlags(lightData, renderingMode);

            if (!shaderSamplesAtlas)
                Assert.IsTrue((perObjectData & PerObjectData.ReflectionProbes) != 0,
                    "The shader samples unity_SpecCube0/1, so per-object reflection probe data must be requested");
        }
    }
}
