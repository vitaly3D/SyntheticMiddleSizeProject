using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    // UUM-165442: the Light2D Shader Graph declares _LIGHT_LAYERS local, so the global keyword no longer
    // turns its light-layer test on. DrawLight2DPass sets the keyword per draw on the custom material
    // instead. A light whose Rendering Layer Mask leaves out a sprite must still not light it.
    class Light2DGraphLightLayersRenderTests
    {
        const string k_Folder = "Assets/Light2DGraphLightLayersRenderTests";
        const string k_GraphPath = k_Folder + "/Light2DLightLayersGraph.shadergraph";
        const string k_SpriteLitMaterialPath = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Lit-Default.mat";
        const int k_Size = 32;
        const uint k_LightLayer = 1u << 0;
        const uint k_OtherLayer = 1u << 1;

        RenderPipelineAsset m_PreviousDefaultPipeline;
        RenderPipelineAsset m_PreviousQualityPipeline;
        Renderer2DData m_RendererData;
        UniversalRenderPipelineAsset m_Asset;
        Texture2D m_Texture;
        Sprite m_Sprite;
        RenderTexture m_Target;
        GameObject m_CameraObject;
        GameObject m_SpriteObject;
        GameObject m_LightObject;
        Camera m_Camera;
        SpriteRenderer m_SpriteRenderer;
        Light2D m_Light;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // Saved first, so OneTimeTearDown restores the real pipelines even if a step below fails.
            m_PreviousDefaultPipeline = GraphicsSettings.defaultRenderPipeline;
            m_PreviousQualityPipeline = QualitySettings.renderPipeline;

            var lightMaterial = Light2DGraphPreviewLightLayersTests.CreateLight2DGraphMaterial(k_Folder, k_GraphPath);
            var spriteMaterial = AssetDatabase.LoadAssetAtPath<Material>(k_SpriteLitMaterialPath);
            Assert.IsNotNull(spriteMaterial, $"Missing {k_SpriteLitMaterialPath}.");

            m_RendererData = ScriptableObject.CreateInstance<Renderer2DData>();
            m_Asset = UniversalRenderPipelineAsset.Create(m_RendererData);
            m_Asset.name = "Light2DGraphLightLayersRenderTests_URPAsset";
            GraphicsSettings.defaultRenderPipeline = m_Asset;
            QualitySettings.renderPipeline = m_Asset;

            m_Target = new RenderTexture(k_Size, k_Size, 24);
            m_Target.Create();

            m_CameraObject = new GameObject("Light2DGraphLightLayersRenderTests_Camera");
            m_CameraObject.transform.position = new Vector3(0, 0, -10);
            m_Camera = m_CameraObject.AddComponent<Camera>();
            m_Camera.orthographic = true;
            m_Camera.orthographicSize = 1;
            m_Camera.clearFlags = CameraClearFlags.SolidColor;
            m_Camera.backgroundColor = Color.black;
            m_Camera.targetTexture = m_Target;

            // A white sprite 4 units wide, filling the view.
            m_Texture = new Texture2D(4, 4);
            var pixels = new Color[16];
            for (int i = 0; i < pixels.Length; ++i)
                pixels[i] = Color.white;
            m_Texture.SetPixels(pixels);
            m_Texture.Apply();
            m_Sprite = Sprite.Create(m_Texture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 1);
            m_SpriteObject = new GameObject("Light2DGraphLightLayersRenderTests_Sprite");
            m_SpriteRenderer = m_SpriteObject.AddComponent<SpriteRenderer>();
            m_SpriteRenderer.sprite = m_Sprite;
            m_SpriteRenderer.sharedMaterial = spriteMaterial;

            // A white Point light drawn with the Light2D Shader Graph, full intensity across the view.
            // No Global light, so a sprite the light leaves out stays black.
            m_LightObject = new GameObject("Light2DGraphLightLayersRenderTests_Light");
            m_Light = m_LightObject.AddComponent<Light2D>();
            m_Light.lightType = Light2D.LightType.Point;
            m_Light.pointLightInnerRadius = 4;
            m_Light.pointLightOuterRadius = 8;
            m_Light.color = Color.white;
            m_Light.intensity = 1;
            m_Light.targetSortingLayers = new[] { SortingLayer.NameToID("Default") };
            m_Light.renderingLayerMask = k_LightLayer;
            m_Light.material = lightMaterial;
            // LateUpdate builds the mesh in a running Editor; a test renders before that runs.
            m_Light.UpdateMesh(true);
            m_Light.UpdateBoundingSphere();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            if (m_Camera != null)
                m_Camera.targetTexture = null;
            Object.DestroyImmediate(m_LightObject);
            Object.DestroyImmediate(m_SpriteObject);
            Object.DestroyImmediate(m_CameraObject);
            Object.DestroyImmediate(m_Sprite);
            Object.DestroyImmediate(m_Texture);
            if (m_Target != null)
            {
                m_Target.Release();
                Object.DestroyImmediate(m_Target);
            }

            GraphicsSettings.defaultRenderPipeline = m_PreviousDefaultPipeline;
            QualitySettings.renderPipeline = m_PreviousQualityPipeline;
            if (m_RendererData != null)
                m_RendererData.ClearLightMaterialCache();
            Object.DestroyImmediate(m_Asset);
            Object.DestroyImmediate(m_RendererData);
            AssetDatabase.DeleteAsset(k_Folder);
        }

        Color RenderCenter(bool useRenderingLayers, uint spriteLayers)
        {
            m_Asset.useRenderingLayers = useRenderingLayers;
            m_SpriteRenderer.renderingLayerMask = spriteLayers;
            m_Camera.Render();

            var previous = RenderTexture.active;
            var readback = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = m_Target;
                readback.ReadPixels(new Rect(k_Size / 2, k_Size / 2, 1, 1), 0, 0);
                readback.Apply();
                return readback.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(readback);
            }
        }

        static float Brightness(Color color) => Mathf.Max(color.r, color.g, color.b);

        [Test]
        public void Light2DGraphLight_RenderingLayersOn_DoesNotLightSpriteOnOtherLayer()
        {
            var center = RenderCenter(useRenderingLayers: true, spriteLayers: k_OtherLayer);
            Assert.Less(Brightness(center), 0.1f,
                $"The light lit a sprite its Rendering Layer Mask leaves out (center {center}). The 2D light pass " +
                "did not turn on _LIGHT_LAYERS on the Light2D Shader Graph material.");
        }

        [Test]
        public void Light2DGraphLight_RenderingLayersOn_LightsSpriteOnSameLayer()
        {
            var center = RenderCenter(useRenderingLayers: true, spriteLayers: k_LightLayer);
            Assert.Greater(Brightness(center), 0.5f, $"The light did not light a sprite on its layer (center {center}).");
        }

        [Test]
        public void Light2DGraphLight_RenderingLayersOff_LightsSpriteOnOtherLayer()
        {
            var center = RenderCenter(useRenderingLayers: false, spriteLayers: k_OtherLayer);
            Assert.Greater(Brightness(center), 0.5f,
                $"With Use Rendering Layers off, the light should ignore layers (center {center}).");
        }
    }
}
