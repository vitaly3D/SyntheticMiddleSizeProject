using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor.Rendering.Universal.ShaderGraph;
using UnityEditor.ShaderGraph;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    // UUM-165442: selecting a Light2D Shader Graph in the Project window draws its Material sub-asset in the
    // Inspector preview. With "Use Rendering Layers" on (the Universal 3D template default), URP's forward
    // path turns on the global _LIGHT_LAYERS keyword for the Preview camera too, but never binds the uint
    // _CameraRenderingLayersTexture there. The Light2D graph's light-layer branch then reads Unity's default
    // RGBA8 texture through a uint parameter (Metal warns on every redraw) and discards on the garbage it gets.
    // The preview must render the same whether Use Rendering Layers is on or off.
    class Light2DGraphPreviewLightLayersTests
    {
        const string k_Folder = "Assets/Light2DGraphPreviewLightLayersTests";
        const string k_GraphPath = k_Folder + "/Light2DPreviewGraph.shadergraph";
        const int k_PreviewSize = 128;

        RenderPipelineAsset m_PreviousDefaultPipeline;
        RenderPipelineAsset m_PreviousQualityPipeline;
        UniversalRendererData m_RendererData;
        UniversalRenderPipelineAsset m_Asset;
        Material m_Material;

        bool m_SawPreviewCamera;
        bool m_PreviewLightLayersKeyword;
        string m_PreviewRenderingLayersTexture;

        // Writes a default Light2D Shader Graph at graphPath, as Create > Shader Graph > URP > Light2D Shader
        // Graph does (CreateLight2DShaderGraph), and returns its Material sub-asset.
        internal static Material CreateLight2DGraphMaterial(string folder, string graphPath)
        {
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));

            var target = new UniversalTarget();
            Assert.IsTrue(target.TrySetActiveSubTarget(typeof(UniversalLight2DSubTarget)));
            var graph = new GraphData();
            graph.AddContexts();
            graph.InitializeOutputs(new Target[] { target }, UniversalLight2DSubTarget.kActiveBlocks);
            graph.AddCategory(CategoryData.DefaultCategory());
            graph.path = "Shader Graphs";
            FileUtilities.WriteShaderGraphToDisk(graphPath, graph);
            AssetDatabase.ImportAsset(graphPath, ImportAssetOptions.ForceSynchronousImport);

            var material = AssetDatabase.LoadAllAssetsAtPath(graphPath).OfType<Material>().FirstOrDefault();
            Assert.IsNotNull(material, "The Light2D Shader Graph import made no Material sub-asset.");
            Assert.IsFalse(ShaderUtil.ShaderHasError(material.shader), "The Light2D Shader Graph does not compile.");
            return material;
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // Saved first, so OneTimeTearDown restores the real pipelines even if a step below fails.
            m_PreviousDefaultPipeline = GraphicsSettings.defaultRenderPipeline;
            m_PreviousQualityPipeline = QualitySettings.renderPipeline;

            // The Inspector preview of a .shadergraph is the MaterialEditor preview of this sub-asset.
            m_Material = CreateLight2DGraphMaterial(k_Folder, k_GraphPath);

            // A Forward+ URP asset, as the Universal 3D template ships it.
            m_RendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            m_RendererData.renderingMode = RenderingMode.ForwardPlus;
            m_Asset = UniversalRenderPipelineAsset.Create(m_RendererData);
            m_Asset.name = "Light2DGraphPreviewLightLayersTests_URPAsset";

            GraphicsSettings.defaultRenderPipeline = m_Asset;
            QualitySettings.renderPipeline = m_Asset;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            GraphicsSettings.defaultRenderPipeline = m_PreviousDefaultPipeline;
            QualitySettings.renderPipeline = m_PreviousQualityPipeline;
            if (m_Asset != null)
                Object.DestroyImmediate(m_Asset);
            if (m_RendererData != null)
                Object.DestroyImmediate(m_RendererData);
            AssetDatabase.DeleteAsset(k_Folder);
        }

        void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType != CameraType.Preview)
                return;

            m_SawPreviewCamera = true;
            m_PreviewLightLayersKeyword = Shader.IsKeywordEnabled("_LIGHT_LAYERS");
            var texture = Shader.GetGlobalTexture("_CameraRenderingLayersTexture");
            m_PreviewRenderingLayersTexture = texture != null ? $"{texture.name} ({texture.graphicsFormat})" : "not bound";
        }

        Color RenderInspectorPreviewCenter(bool useRenderingLayers)
        {
            m_Asset.useRenderingLayers = useRenderingLayers;
            m_SawPreviewCamera = false;

            var editor = (MaterialEditor)UnityEditor.Editor.CreateEditor(m_Material);
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            try
            {
                var preview = editor.RenderStaticPreview(k_GraphPath, null, k_PreviewSize, k_PreviewSize);
                Assert.IsNotNull(preview, "MaterialEditor.RenderStaticPreview returned no texture.");
                var center = preview.GetPixel(k_PreviewSize / 2, k_PreviewSize / 2);
                Object.DestroyImmediate(preview);
                Assert.IsTrue(m_SawPreviewCamera, "URP did not render a Preview camera for the Material preview.");
                return center;
            }
            finally
            {
                RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void InspectorPreview_IsTheSame_WithUseRenderingLayersOnOrOff()
        {
            var centerOff = RenderInspectorPreviewCenter(useRenderingLayers: false);
            var centerOn = RenderInspectorPreviewCenter(useRenderingLayers: true);

            const float tolerance = 2f / 255f;
            bool same = Mathf.Abs(centerOn.r - centerOff.r) <= tolerance
                && Mathf.Abs(centerOn.g - centerOff.g) <= tolerance
                && Mathf.Abs(centerOn.b - centerOff.b) <= tolerance
                && Mathf.Abs(centerOn.a - centerOff.a) <= tolerance;

            Assert.IsTrue(same,
                "The Light2D Shader Graph's light-layer branch ran in the Inspector preview. " +
                $"Center pixel with Use Rendering Layers off: {centerOff}, on: {centerOn}. " +
                $"Preview camera with it on: _LIGHT_LAYERS={m_PreviewLightLayersKeyword}, " +
                $"_CameraRenderingLayersTexture={m_PreviewRenderingLayersTexture}. " +
                "The branch reads the default RGBA8 texture through a uint parameter (Metal: \"Pixel format " +
                "[MTLPixelFormatRGBA8Unorm_sRGB] ... is incompatible with texture parameter [uint " +
                "_CameraRenderingLayersTexture]\") and discards the fragment.");
        }

        // The fix: the graph declares _LIGHT_LAYERS local, so the global that URP's 3D forward path turns
        // on for every camera cannot reach it. The name stays _LIGHT_LAYERS so URP's stripping still finds it.
        [Test]
        public void Light2DGraph_DeclaresLightLayersAsLocalKeyword()
        {
            var keyword = m_Material.shader.keywordSpace.FindKeyword(ShaderKeywordStrings.LightLayers);
            Assert.IsTrue(keyword.isValid, "The Light2D Shader Graph no longer declares _LIGHT_LAYERS.");
            Assert.IsFalse(keyword.isOverridable,
                "The Light2D Shader Graph declares _LIGHT_LAYERS global, so the global keyword turns on its " +
                "_CameraRenderingLayersTexture read in cameras that never bind that texture.");
            Assert.IsFalse(m_Material.IsKeywordEnabled(keyword), "The graph's Material sub-asset should have _LIGHT_LAYERS off.");
        }

        // DrawLight2DPass still turns light layers on for a custom Light2D material, per draw, on the clone
        // that GetLightMaterial makes.
        [Test]
        public void Light2DGraph_LightLayersKeyword_IsSetByTheLightPassSetter()
        {
            var clone = new Material(m_Material);
            var commandBuffer = new CommandBuffer();
            try
            {
                var keyword = clone.shader.keywordSpace.FindKeyword(ShaderKeywordStrings.LightLayers);
                var cmd = CommandBufferHelpers.GetRasterCommandBuffer(commandBuffer);

                RendererLighting.SetLightLayersKeyword(cmd, clone, true);
                Graphics.ExecuteCommandBuffer(commandBuffer);
                Assert.IsTrue(clone.IsKeywordEnabled(keyword), "_LIGHT_LAYERS should be on after the setter enables it.");

                commandBuffer.Clear();
                RendererLighting.SetLightLayersKeyword(cmd, clone, false);
                Graphics.ExecuteCommandBuffer(commandBuffer);
                Assert.IsFalse(clone.IsKeywordEnabled(keyword), "_LIGHT_LAYERS should be off after the setter disables it.");

                Assert.IsFalse(m_Material.IsKeywordEnabled(keyword), "The setter must not change the source Material sub-asset.");
            }
            finally
            {
                commandBuffer.Release();
                Object.DestroyImmediate(clone);
            }
        }
    }
}
