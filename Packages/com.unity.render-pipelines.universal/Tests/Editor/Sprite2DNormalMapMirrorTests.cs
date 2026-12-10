using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if USING_TILEMAP
using UnityEngine.Tilemaps;
#endif

namespace UnityEditor.Rendering.Universal.Test
{
    // UUM-162961: a normal-mapped sprite mirrored with a negative scale was lit as if the light
    // were on the other side. A mirrored object must be lit like the unmirrored one, with the
    // SRP Batcher on and off.
    class Sprite2DNormalMapMirrorTests
    {
        const int k_Size = 128;
        const int k_SpritePixels = 64;

        UniversalRenderPipelineAsset m_Asset;
        bool m_PrevAssetBatcher;
        bool m_PrevGlobalBatcher;

        // Set when the project's pipeline does not use the 2D Renderer and the tests drive their own asset.
        Renderer2DData m_OwnedRendererData;
        UniversalRenderPipelineAsset m_OwnedAsset;
        RenderPipelineAsset m_PrevQualityPipeline;
        bool m_PipelineOverridden;

        // default2DMaterial follows the 2D Renderer's Default Material Type, which can be Unlit or Custom.
        // An unlit target passes even with the bug, so the sprite and tilemap cases use their own Sprite-Lit-Default.
        Material m_SpriteMaterial;
        Texture2D m_MainTex;
        Texture2D m_NormalTex;
        Sprite m_Sprite;
        GameObject m_CameraGO;
        GameObject m_LightGO;
        GameObject m_TargetGO;
        RenderTexture m_RT;
        Camera m_Camera;
        Mesh m_Mesh;
        Material m_MeshMaterial;
#if USING_TILEMAP
        Tile m_Tile;
#endif

        [SetUp]
        public void SetUp()
        {
            // TearDown runs even when SetUp ignores the test, so keep m_Asset null until the
            // batcher settings it restores have been saved.
            m_Asset = null;
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
                Assert.Ignore("Needs URP as the active pipeline.");

            // URP test projects use the Universal Renderer, so drive a dedicated asset with the 2D Renderer.
            if (!(asset.scriptableRendererData is Renderer2DData))
            {
                m_PrevQualityPipeline = QualitySettings.renderPipeline;
                m_OwnedRendererData = ScriptableObject.CreateInstance<Renderer2DData>();
                m_OwnedAsset = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
                m_OwnedAsset.m_RendererDataList[0] = m_OwnedRendererData;
                QualitySettings.renderPipeline = m_OwnedAsset;
                m_PipelineOverridden = true;
                asset = m_OwnedAsset;
            }

            m_PrevAssetBatcher = asset.useSRPBatcher;
            m_PrevGlobalBatcher = GraphicsSettings.useScriptableRenderPipelineBatching;
            m_Asset = asset;
            m_SpriteMaterial = new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Lit-Default"));

            m_MainTex = new Texture2D(k_SpritePixels, k_SpritePixels, TextureFormat.RGBA32, false);
            var white = new Color32[k_SpritePixels * k_SpritePixels];
            for (int i = 0; i < white.Length; i++) white[i] = new Color32(255, 255, 255, 255);
            m_MainTex.SetPixels32(white);
            m_MainTex.Apply();

            // Tangent-space normal tilted towards +Y: (0, 0.707, 0.707). The texel decodes the
            // same way through both UnpackNormalRGB and UnpackNormalmapRGorAG (r = 0.5, a = 1).
            m_NormalTex = new Texture2D(k_SpritePixels, k_SpritePixels, TextureFormat.RGBA32, false, true);
            var up = new Color32[k_SpritePixels * k_SpritePixels];
            for (int i = 0; i < up.Length; i++) up[i] = new Color32(128, 218, 218, 255);
            m_NormalTex.SetPixels32(up);
            m_NormalTex.Apply();

            m_Sprite = Sprite.Create(m_MainTex, new Rect(0, 0, k_SpritePixels, k_SpritePixels), new Vector2(0.5f, 0.5f),
                k_SpritePixels, 0, SpriteMeshType.FullRect, Vector4.zero, false,
                new[] { new SecondarySpriteTexture { name = "_NormalMap", texture = m_NormalTex } });

            // Point light above the target, with normal mapping on.
            m_LightGO = new GameObject("PointLight2D");
            m_LightGO.transform.position = new Vector3(0f, 1.5f, 0f);
            var light = m_LightGO.AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Point;
            light.pointLightInnerRadius = 0f;
            light.pointLightOuterRadius = 6f;
            light.intensity = 1f;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Light2D).GetField("m_NormalMapQuality", flags).SetValue(light, Light2D.NormalMapQuality.Accurate);
            typeof(Light2D).GetField("m_NormalMapDistance", flags).SetValue(light, 1f);
            // LateUpdate builds the light mesh; it does not run on its own in edit-mode tests.
            typeof(Light2D).GetMethod("LateUpdate", flags).Invoke(light, null);

            m_CameraGO = new GameObject("Camera");
            m_CameraGO.transform.position = new Vector3(0f, 0f, -10f);
            m_Camera = m_CameraGO.AddComponent<Camera>();
            m_Camera.orthographic = true;
            m_Camera.orthographicSize = 1f;
            m_Camera.clearFlags = CameraClearFlags.SolidColor;
            m_Camera.backgroundColor = Color.black;
            m_RT = new RenderTexture(k_Size, k_Size, 24, RenderTextureFormat.ARGB32);
            m_Camera.targetTexture = m_RT;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Asset != null)
            {
                m_Asset.useSRPBatcher = m_PrevAssetBatcher;
                GraphicsSettings.useScriptableRenderPipelineBatching = m_PrevGlobalBatcher;
            }
            if (m_PipelineOverridden)
            {
                QualitySettings.renderPipeline = m_PrevQualityPipeline;
                m_PipelineOverridden = false;
            }
            if (m_OwnedAsset != null)
                Object.DestroyImmediate(m_OwnedAsset);
            if (m_OwnedRendererData != null)
                Object.DestroyImmediate(m_OwnedRendererData);
            if (m_Camera != null) m_Camera.targetTexture = null;
            Object.DestroyImmediate(m_CameraGO);
            Object.DestroyImmediate(m_TargetGO);
            Object.DestroyImmediate(m_LightGO);
            Object.DestroyImmediate(m_RT);
            Object.DestroyImmediate(m_MeshMaterial);
            Object.DestroyImmediate(m_SpriteMaterial);
            Object.DestroyImmediate(m_Mesh);
#if USING_TILEMAP
            Object.DestroyImmediate(m_Tile);
#endif
            Object.DestroyImmediate(m_Sprite);
            Object.DestroyImmediate(m_MainTex);
            Object.DestroyImmediate(m_NormalTex);
        }

        void SetSRPBatcher(bool enabled)
        {
            // Set both, or the batcher-off case still renders with the batcher.
            m_Asset.useSRPBatcher = enabled;
            GraphicsSettings.useScriptableRenderPipelineBatching = enabled;
        }

        void CreateSpriteRenderer()
        {
            m_TargetGO = new GameObject("NormalMappedSprite");
            var sr = m_TargetGO.AddComponent<SpriteRenderer>();
            sr.sprite = m_Sprite;
            sr.sharedMaterial = m_SpriteMaterial;
        }

        // beforeEachRender queues per-camera draws, such as Graphics.RenderSprite. The camera clears them after each render.
        float RenderLuminance(System.Action beforeEachRender)
        {
            for (int i = 0; i < 3; i++)
            {
                beforeEachRender?.Invoke();
                m_Camera.Render();
            }

            var prev = RenderTexture.active;
            RenderTexture.active = m_RT;
            var tex = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, k_Size, k_Size), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            // The target covers at least the middle 64x64 pixels; sample well inside it.
            double sum = 0; int n = 0;
            for (int y = 40; y < 88; y++)
                for (int x = 40; x < 88; x++)
                {
                    var p = tex.GetPixel(x, y);
                    sum += p.r * 0.3 + p.g * 0.59 + p.b * 0.11;
                    n++;
                }
            Object.DestroyImmediate(tex);
            return (float)(sum / n);
        }

        void AssertMirroredIsLitLikeUnmirrored(string target, System.Action<bool> setMirrored, System.Action beforeEachRender = null)
        {
            setMirrored(false);
            float unmirrored = RenderLuminance(beforeEachRender);
            setMirrored(true);
            float mirrored = RenderLuminance(beforeEachRender);

            Assert.Greater(unmirrored, 0.2f, $"The light above should light the unmirrored {target}.");
            Assert.AreEqual(unmirrored, mirrored, 0.05f,
                $"A {target} mirrored with X scale -1 should be lit like the unmirrored one (unmirrored {unmirrored:F3}, mirrored {mirrored:F3}).");
        }

        void AssertMirroredTargetIsLitLikeUnmirrored(string target)
        {
            AssertMirroredIsLitLikeUnmirrored(target,
                mirrored => m_TargetGO.transform.localScale = mirrored ? new Vector3(-1f, 1f, 1f) : Vector3.one);
        }

        // The SRP Batcher draws the shared sprite mesh with the mirrored matrix, so the shader must undo the mirror.
        [Test]
        public void NormalMappedSprite_WithNegativeXScale_IsLitLikeUnmirroredSprite_WithSRPBatcher()
        {
            SetSRPBatcher(true);
            CreateSpriteRenderer();
            AssertMirroredTargetIsLitLikeUnmirrored("sprite");
        }

        // Without the SRP Batcher, a lone sprite draws with its own matrix, and the engine already flips
        // tangent handedness in its vertices. The shader must not flip it a second time.
        [Test]
        public void NormalMappedSprite_WithNegativeXScale_IsLitLikeUnmirroredSprite_WithoutSRPBatcher()
        {
            SetSRPBatcher(false);
            CreateSpriteRenderer();
            AssertMirroredTargetIsLitLikeUnmirrored("sprite");
        }

        // Graphics.RenderSprite draws an intermediate sprite node with its own matrix. With the SRP Batcher on, the
        // engine must pass the mirror to the shader. Without it, the engine flips tangent handedness in the vertices.
        [TestCase(true)]
        [TestCase(false)]
        public void NormalMappedRenderSprite_WithNegativeXScale_IsLitLikeUnmirroredSprite(bool srpBatcher)
        {
            SetSRPBatcher(srpBatcher);

            var renderParams = new RenderParams(m_SpriteMaterial) { camera = m_Camera };
            var spriteParams = new SpriteParams(m_Sprite);
            Matrix4x4 objectToWorld = Matrix4x4.identity;
            AssertMirroredIsLitLikeUnmirrored("Graphics.RenderSprite sprite",
                mirrored => objectToWorld = Matrix4x4.Scale(mirrored ? new Vector3(-1f, 1f, 1f) : Vector3.one),
                () => Graphics.RenderSprite(renderParams, spriteParams, 0, objectToWorld));
        }

        void CreateMesh2DRenderer()
        {
            // A unit quad facing the camera, with the sprite tangent convention: tangent +X, w = -1, so the bitangent is +Y.
            m_Mesh = new Mesh();
            m_Mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            m_Mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            var normal = new Vector3(0f, 0f, -1f);
            m_Mesh.normals = new[] { normal, normal, normal, normal };
            var tangent = new Vector4(1f, 0f, 0f, -1f);
            m_Mesh.tangents = new[] { tangent, tangent, tangent, tangent };
            m_Mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };

            m_MeshMaterial = new Material(Shader.Find("Universal Render Pipeline/2D/Mesh2D-Lit-Default"));
            m_MeshMaterial.SetTexture("_MainTex", m_MainTex);
            m_MeshMaterial.SetTexture("_NormalMap", m_NormalTex);

            m_TargetGO = new GameObject("NormalMappedMesh2D");
            m_TargetGO.AddComponent<MeshFilter>().sharedMesh = m_Mesh;
            m_TargetGO.AddComponent<MeshRenderer>().sharedMaterial = m_MeshMaterial;
        }

        // A MeshRenderer keeps its odd-negative-scale flag, so the engine sets unity_WorldTransformParams.w = -1
        // for a mirrored mesh. Mesh2D-Lit-Default shares the sprite normals pass, which must use it. The shader is
        // not SRP Batcher compatible (_White is outside UnityPerMaterial), so both cases draw without the batcher.
        [TestCase(true)]
        [TestCase(false)]
        public void NormalMappedMesh2D_WithNegativeXScale_IsLitLikeUnmirroredMesh(bool srpBatcher)
        {
            SetSRPBatcher(srpBatcher);
            CreateMesh2DRenderer();
            AssertMirroredTargetIsLitLikeUnmirrored("Mesh2D-Lit-Default mesh");
        }

#if USING_TILEMAP
        Tilemap CreateTilemap(TilemapRenderer.Mode mode)
        {
            m_TargetGO = new GameObject("Grid");
            m_TargetGO.AddComponent<Grid>();
            var tilemapGO = new GameObject("Tilemap");
            tilemapGO.transform.SetParent(m_TargetGO.transform, false);
            var tilemap = tilemapGO.AddComponent<Tilemap>();
            var tilemapRenderer = tilemapGO.AddComponent<TilemapRenderer>();
            tilemapRenderer.mode = mode;
            tilemapRenderer.sharedMaterial = m_SpriteMaterial;

            m_Tile = ScriptableObject.CreateInstance<Tile>();
            m_Tile.sprite = m_Sprite;
            // Four 1x1 tiles cover X and Y from -1 to 1, which fills the camera view.
            for (int x = -1; x <= 0; x++)
                for (int y = -1; y <= 0; y++)
                    tilemap.SetTile(new Vector3Int(x, y, 0), m_Tile);
            return tilemap;
        }

        // The Grid is mirrored, and the Tilemap inherits it. Chunk mode bakes the tilemap matrix into
        // world-space vertices and draws with an identity matrix. Individual mode draws each tile as a sprite.
        [TestCase(TilemapRenderer.Mode.Chunk, true)]
        [TestCase(TilemapRenderer.Mode.Chunk, false)]
        [TestCase(TilemapRenderer.Mode.Individual, true)]
        [TestCase(TilemapRenderer.Mode.Individual, false)]
        public void NormalMappedTilemap_WithNegativeXScale_IsLitLikeUnmirroredTilemap(TilemapRenderer.Mode mode, bool srpBatcher)
        {
            SetSRPBatcher(srpBatcher);
            CreateTilemap(mode);
            AssertMirroredTargetIsLitLikeUnmirrored($"tilemap in {mode} mode");
        }

        // Each tile is mirrored by its own tile transform. Individual mode draws each tile with the tilemap matrix
        // times the tile matrix. With the Grid mirrored as well, the two mirrors cancel, and the tilemap flip in
        // either mode must not break that.
        [TestCase(TilemapRenderer.Mode.Chunk, true, false)]
        [TestCase(TilemapRenderer.Mode.Chunk, false, false)]
        [TestCase(TilemapRenderer.Mode.Chunk, true, true)]
        [TestCase(TilemapRenderer.Mode.Chunk, false, true)]
        [TestCase(TilemapRenderer.Mode.Individual, true, false)]
        [TestCase(TilemapRenderer.Mode.Individual, false, false)]
        [TestCase(TilemapRenderer.Mode.Individual, true, true)]
        [TestCase(TilemapRenderer.Mode.Individual, false, true)]
        public void NormalMappedTilemap_WithMirroredTileTransform_IsLitLikeUnmirroredTile(TilemapRenderer.Mode mode, bool srpBatcher, bool mirrorGrid)
        {
            SetSRPBatcher(srpBatcher);
            var tilemap = CreateTilemap(mode);
            if (mirrorGrid)
                m_TargetGO.transform.localScale = new Vector3(-1f, 1f, 1f);

            AssertMirroredIsLitLikeUnmirrored($"tile in {mode} mode{(mirrorGrid ? " on a mirrored Grid" : "")}",
                mirrored =>
                {
                    var tileTransform = Matrix4x4.Scale(mirrored ? new Vector3(-1f, 1f, 1f) : Vector3.one);
                    for (int x = -1; x <= 0; x++)
                        for (int y = -1; y <= 0; y++)
                            tilemap.SetTransformMatrix(new Vector3Int(x, y, 0), tileTransform);
                });
        }
#endif
    }
}
