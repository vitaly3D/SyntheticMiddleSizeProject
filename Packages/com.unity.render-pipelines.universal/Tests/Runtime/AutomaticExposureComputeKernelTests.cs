#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal.Tests
{
    class AutomaticExposureComputeKernelTests
    {
        const string k_OtherApiKernelsPath = "Packages/com.unity.render-pipelines.universal/Tests/Runtime/AutomaticExposureOtherApiKernels.compute";

        [Description("Devices that run compute shaders measure the exposure with the compute shader of automatic exposure.")]
        [Test]
        public void SupportsComputeKernels_AutomaticExposureShader_IsTrue()
        {
            if (!SystemInfo.supportsComputeShaders)
                Assert.Ignore("This device does not run compute shaders.");
            if (!GraphicsSettings.TryGetRenderPipelineSettings<UniversalRenderPipelineAutomaticExposureResources>(out var resources) ||
                resources.automaticExposureCS == null)
                Assert.Ignore("The project has no automatic exposure resources.");

            Assert.That(AutomaticExposurePass.SupportsComputeKernels(resources.automaticExposureCS), Is.True);
        }

        [Description("Graphics APIs that the compute shader is not compiled for, such as GLES and WebGPU, measure the exposure with the fragment shader.")]
        [Test]
        public void SupportsComputeKernels_KernelsOfOtherGraphicsApis_IsFalse()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU)
                Assert.Ignore("The test shader is compiled for this graphics API.");

            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(k_OtherApiKernelsPath);
            Assert.That(shader, Is.Not.Null);

            Assert.That(AutomaticExposurePass.SupportsComputeKernels(shader), Is.False);
        }
    }
}
#endif
