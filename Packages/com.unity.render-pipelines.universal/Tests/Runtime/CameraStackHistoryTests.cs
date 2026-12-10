using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.Universal.Tests
{
    class CameraStackHistoryTests
    {
        const int k_FrameCount = 4;
        // Only the overlay cameras draw this layer.
        const int k_OverlayLayer = 31;

        RenderTexture m_Target;
        GameObject m_BaseCameraObject;
        Camera m_BaseCamera;
        UniversalAdditionalCameraData m_BaseCameraData;
        readonly List<GameObject> m_OverlayCameraObjects = new();
        GameObject m_OverlayQuad;
        Material m_OverlayMaterial;
        readonly List<bool> m_IsHistoryReadable = new();
        readonly List<RTHandle> m_CurrentHistoryTextures = new();

        [SetUp]
        public void SetUp()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
                Assert.Ignore("The camera history belongs to URP.");
            if (asset.scriptableRenderer is not UniversalRenderer)
                Assert.Ignore("The Universal Renderer writes the raw color history.");

            m_Target = new RenderTexture(32, 32, 24, GraphicsFormat.R8G8B8A8_UNorm);
            m_BaseCameraObject = new GameObject("Base Camera");
            m_BaseCamera = m_BaseCameraObject.AddComponent<Camera>();
            m_BaseCamera.targetTexture = m_Target;
            // Only the explicit renders of the tests render the stack.
            m_BaseCamera.enabled = false;
            m_BaseCamera.clearFlags = CameraClearFlags.SolidColor;
            m_BaseCamera.backgroundColor = Color.red;
            m_BaseCamera.cullingMask = ~(1 << k_OverlayLayer);
            m_BaseCameraData = m_BaseCameraObject.AddComponent<UniversalAdditionalCameraData>();

            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        [TearDown]
        public void TearDown()
        {
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            foreach (var overlayCameraObject in m_OverlayCameraObjects)
            {
                Object.DestroyImmediate(overlayCameraObject);
            }
            m_OverlayCameraObjects.Clear();
            Object.DestroyImmediate(m_OverlayQuad);
            Object.DestroyImmediate(m_OverlayMaterial);
            m_IsHistoryReadable.Clear();
            m_CurrentHistoryTextures.Clear();
            Object.DestroyImmediate(m_BaseCameraObject);
            if (m_Target != null)
                m_Target.Release();
            Object.DestroyImmediate(m_Target);
        }

        // A pass of the base camera requests the history while the camera renders and reads what the previous frame
        // wrote, as the SSR pass does with the raw color history.
        void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera != m_BaseCamera)
                return;

            var history = m_BaseCameraData.historyManager;
            history.RequestAccess<RawColorHistory>();
            var colorHistory = history.GetHistoryForRead<RawColorHistory>();
            m_IsHistoryReadable.Add(colorHistory != null);
            m_CurrentHistoryTextures.Add(colorHistory?.GetCurrentTexture());
        }

        [Description("The overlay cameras of a stack render with the history of the base camera, so a history that the base camera requests stays readable on the next frame.")]
        [Test]
        public void Render_CameraStack_KeepsBaseCameraHistoryReadable([Values(0, 1, 2)] int overlayCount)
        {
            IgnoreOnUgkVulkanAndMetal();
            AddOverlayCameras(overlayCount);

            RenderFrames();

            Assert.That(m_IsHistoryReadable[k_FrameCount - 1], Is.True);
        }

        [Description("A frame of a camera stack swaps the history textures once, so each frame writes the texture that the previous frame read as its history.")]
        [Test]
        public void Render_CameraStack_SwapsHistoryOncePerFrame([Values(0, 1, 2)] int overlayCount)
        {
            IgnoreOnUgkVulkanAndMetal();
            AddOverlayCameras(overlayCount);

            RenderFrames();

            Assert.That(m_CurrentHistoryTextures[k_FrameCount - 1], Is.Not.Null);
            Assert.That(m_CurrentHistoryTextures[k_FrameCount - 1], Is.Not.SameAs(m_CurrentHistoryTextures[k_FrameCount - 2]));
        }

        [Description("Only the base camera writes the raw color history, so the history holds the render of the base camera and not the overlays drawn over it.")]
        [Test]
        public void Render_CameraStack_RawColorHistoryHoldsBaseCameraRender([Values(1, 2)] int overlayCount)
        {
            var shader = Shader.Find(ShaderUtils.GetShaderPath(ShaderPathID.Unlit));
            if (shader == null)
                Assert.Ignore("The Unlit shader is not in this build.");
            // ReadPixels needs a synchronous readback, which WebGPU has only in browsers with JSPI.
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.WebGPU)
                Assert.Ignore("The test reads the history back synchronously.");

            m_OverlayMaterial = new Material(shader) { color = Color.green };
            m_OverlayQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_OverlayQuad.layer = k_OverlayLayer;
            m_OverlayQuad.transform.SetPositionAndRotation(new Vector3(0.0f, 0.0f, 2.0f), Quaternion.identity);
            m_OverlayQuad.transform.localScale = new Vector3(10.0f, 10.0f, 1.0f);
            m_OverlayQuad.GetComponent<MeshRenderer>().sharedMaterial = m_OverlayMaterial;
            AddOverlayCameras(overlayCount);

            RenderFrames();

            Assert.That(m_IsHistoryReadable[k_FrameCount - 1], Is.True);
            var color = ReadCenterColor(m_BaseCameraData.historyManager.GetHistoryForRead<RawColorHistory>().GetCurrentTexture());
            Assert.That(color.r, Is.GreaterThan(0.5f), $"The raw color history holds {color}, not the red clear of the base camera.");
            Assert.That(color.g, Is.LessThan(0.5f), $"The raw color history holds {color}, the green quad of an overlay camera.");
        }

        static Color ReadCenterColor(RTHandle texture)
        {
            var target = RenderTexture.GetTemporary(texture.rt.width, texture.rt.height, 0, GraphicsFormat.R8G8B8A8_UNorm);
            var readback = new Texture2D(1, 1, GraphicsFormat.R8G8B8A8_UNorm, TextureCreationFlags.None);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(texture.rt, target);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(target.width / 2, target.height / 2, 1, 1), 0, 0, false);
                return readback.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readback);
            }
        }

        void AddOverlayCameras(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var overlayCameraObject = new GameObject("Overlay Camera " + i);
                m_OverlayCameraObjects.Add(overlayCameraObject);
                var overlayCamera = overlayCameraObject.AddComponent<Camera>();
                overlayCamera.clearFlags = CameraClearFlags.Nothing;
                overlayCamera.cullingMask = 1 << k_OverlayLayer;
                overlayCameraObject.AddComponent<UniversalAdditionalCameraData>().renderType = CameraRenderType.Overlay;
                m_BaseCameraData.cameraStack.Add(overlayCameraObject.GetComponent<Camera>());
            }
        }

        void RenderFrames()
        {
            for (int i = 0; i < k_FrameCount; i++)
            {
                m_BaseCamera.Render();
            }

            Assert.That(m_IsHistoryReadable, Has.Count.EqualTo(k_FrameCount));
        }

        // UUM-154427: UGK validation on Vulkan and Metal stops the player when the final blit samples the camera target that the raw color history copy reads as an input attachment.
        static void IgnoreOnUgkVulkanAndMetal()
        {
            var deviceType = SystemInfo.graphicsDeviceType;
            if (deviceType != GraphicsDeviceType.Vulkan && deviceType != GraphicsDeviceType.Metal)
                return;

            // iOS players don't see the player args, so also check the device version.
            bool isUgk = SystemInfo.graphicsDeviceVersion.EndsWith("(UGK)", System.StringComparison.Ordinal)
                || System.Array.Exists(System.Environment.GetCommandLineArgs(), arg => arg.Equals("-force-ugk", System.StringComparison.OrdinalIgnoreCase));
            if (isUgk)
                Assert.Ignore("https://jira.unity3d.com/browse/UUM-154427");
        }
    }
}
