using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    [TestFixture]
    sealed class ShadowCasterReceiverNormalBiasTests
    {
        const int k_TargetSize = 64;

        bool m_PreviousAllowAsyncCompilation;
        RenderPipelineAsset m_PreviousQualityPipeline;
        bool m_PipelineOverridden;
        URPShadowBiasSettings m_ShadowBiasSettings;
        ShadowNormalBiasMode m_PreviousNormalBiasMode;
        UniversalRenderPipelineAsset m_PipelineAsset;
        UniversalRendererData m_RendererData;
        VolumeProfile m_VolumeProfile;
        Material m_Material;
        Mesh m_CubeMesh;
        Mesh m_NaNNormalCubeMesh;
        RenderTexture m_Target;
        GameObject[] m_Objects;
        Camera m_Camera;
        MeshFilter m_CasterFilter;
        MeshRenderer m_CasterRenderer;
        Light m_DirectionalLight;
        Light m_SpotLight;

        [SetUp]
        public void SetUp()
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                Assert.Ignore("Requires URP to be the active render pipeline.");
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("Requires a graphics device to render.");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            m_ShadowBiasSettings = GraphicsSettings.GetRenderPipelineSettings<URPShadowBiasSettings>();
            m_PreviousNormalBiasMode = m_ShadowBiasSettings.normalBiasMode;

            m_PreviousQualityPipeline = QualitySettings.renderPipeline;
            m_RendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
            m_PipelineAsset = ScriptableObject.CreateInstance<UniversalRenderPipelineAsset>();
            m_PipelineAsset.m_RendererDataList[0] = m_RendererData;
            m_PipelineAsset.supportsMainLightShadows = true;
            m_PipelineAsset.additionalLightsRenderingMode = LightRenderingMode.PerPixel;
            m_PipelineAsset.supportsAdditionalLightShadows = true;
            m_VolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var shadowsVolume = m_VolumeProfile.Add<ShadowsVolumeOverride>(overrides: true);
            shadowsVolume.maxShadowDistance.value = 50f;
            m_PipelineAsset.volumeProfile = m_VolumeProfile;
            QualitySettings.renderPipeline = m_PipelineAsset;
            m_PreviousAllowAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            m_PipelineOverridden = true;

            m_Material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m_CubeMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            m_NaNNormalCubeMesh = CreateNaNNormalMesh(m_CubeMesh);

            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.hideFlags = HideFlags.HideAndDontSave;
            plane.transform.localScale = new Vector3(2f, 1f, 2f);
            var planeRenderer = plane.GetComponent<MeshRenderer>();
            planeRenderer.sharedMaterial = m_Material;
            planeRenderer.shadowCastingMode = ShadowCastingMode.Off;

            var caster = new GameObject("Caster") { hideFlags = HideFlags.HideAndDontSave };
            caster.transform.SetPositionAndRotation(new Vector3(0f, 1.5f, 0f), Quaternion.Euler(20f, 35f, 10f));
            caster.transform.localScale = Vector3.one * 1.5f;
            m_CasterFilter = caster.AddComponent<MeshFilter>();
            m_CasterRenderer = caster.AddComponent<MeshRenderer>();
            m_CasterRenderer.sharedMaterial = m_Material;
            m_CasterRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;

            var directionalLightObject = new GameObject("DirectionalLight") { hideFlags = HideFlags.HideAndDontSave };
            directionalLightObject.transform.rotation = Quaternion.Euler(50f, 30f, 0f);
            m_DirectionalLight = directionalLightObject.AddComponent<Light>();
            m_DirectionalLight.type = LightType.Directional;
            m_DirectionalLight.shadows = LightShadows.Hard;

            var spotLightObject = new GameObject("SpotLight") { hideFlags = HideFlags.HideAndDontSave };
            spotLightObject.transform.position = new Vector3(0f, 6f, -1f);
            spotLightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -6f, 1.5f));
            m_SpotLight = spotLightObject.AddComponent<Light>();
            m_SpotLight.type = LightType.Spot;
            m_SpotLight.shadows = LightShadows.Hard;
            m_SpotLight.spotAngle = 70f;
            m_SpotLight.range = 20f;
            m_SpotLight.intensity = 30f;

            m_Target = new RenderTexture(k_TargetSize, k_TargetSize, 24, RenderTextureFormat.ARGB32);
            var cameraObject = new GameObject("ShadowCasterNormalCamera") { hideFlags = HideFlags.HideAndDontSave };
            cameraObject.transform.position = new Vector3(0f, 9f, -7f);
            cameraObject.transform.LookAt(new Vector3(0f, 0f, 0.5f));
            m_Camera = cameraObject.AddComponent<Camera>();
            m_Camera.enabled = false;
            m_Camera.allowHDR = false;
            m_Camera.allowMSAA = false;
            m_Camera.clearFlags = CameraClearFlags.SolidColor;
            m_Camera.backgroundColor = Color.black;
            m_Camera.targetTexture = m_Target;
            cameraObject.AddComponent<UniversalAdditionalCameraData>();

            m_Objects = new[] { plane, caster, directionalLightObject, spotLightObject, cameraObject };
        }

        // A shadow caster pass that reads these normals gets NaN positions, which changes the shadow map.
        static Mesh CreateNaNNormalMesh(Mesh source)
        {
            var positions = source.vertices;
            var normals = new Vector3[positions.Length];
            for (int i = 0; i < normals.Length; i++)
                normals[i] = new Vector3(float.NaN, float.NaN, float.NaN);
            var triangles = source.triangles;

            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertexBufferParams(positions.Length,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 1));
            mesh.SetVertexBufferData(positions, 0, 0, positions.Length, 0);
            mesh.SetVertexBufferData(normals, 0, 0, normals.Length, 1);
            mesh.SetIndexBufferParams(triangles.Length, IndexFormat.UInt32);
            mesh.SetIndexBufferData(triangles, 0, 0, triangles.Length);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, triangles.Length));
            return mesh;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_ShadowBiasSettings != null)
                m_ShadowBiasSettings.normalBiasMode = m_PreviousNormalBiasMode;

            if (m_PipelineOverridden)
            {
                QualitySettings.renderPipeline = m_PreviousQualityPipeline;
                ShaderUtil.allowAsyncCompilation = m_PreviousAllowAsyncCompilation;
                m_PipelineOverridden = false;
            }

            if (m_Objects != null)
            {
                foreach (var gameObject in m_Objects)
                {
                    if (gameObject != null)
                        Object.DestroyImmediate(gameObject);
                }
            }
            if (m_Target != null)
            {
                m_Target.Release();
                Object.DestroyImmediate(m_Target);
            }
            if (m_NaNNormalCubeMesh != null)
                Object.DestroyImmediate(m_NaNNormalCubeMesh);
            if (m_Material != null)
                Object.DestroyImmediate(m_Material);
            if (m_PipelineAsset != null)
                Object.DestroyImmediate(m_PipelineAsset);
            if (m_RendererData != null)
                Object.DestroyImmediate(m_RendererData);
            if (m_VolumeProfile != null)
            {
                foreach (var component in m_VolumeProfile.components)
                    Object.DestroyImmediate(component);
                Object.DestroyImmediate(m_VolumeProfile);
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        byte[] RenderWithCaster(Mesh casterMesh)
        {
            m_CasterRenderer.enabled = casterMesh != null;
            m_CasterFilter.sharedMesh = casterMesh;
            m_Camera.Render();

            var request = AsyncGPUReadback.Request(m_Target);
            request.WaitForCompletion();
            Assert.That(request.hasError, Is.False, "Reading back the render target failed.");
            return request.GetData<byte>().ToArray();
        }

        static int CountDifferentPixels(byte[] a, byte[] b)
        {
            int count = 0;
            for (int i = 0; i < a.Length; i += 4)
            {
                if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2] || a[i + 3] != b[i + 3])
                    count++;
            }
            return count;
        }

        void UseLight(LightType lightType)
        {
            m_DirectionalLight.enabled = lightType == LightType.Directional;
            m_SpotLight.enabled = lightType == LightType.Spot;
        }

        [Test]
        public void ShadowCasterPass_ShadowReceiverNormalBiasMode_IgnoresVertexNormals([Values(LightType.Directional, LightType.Spot)] LightType lightType)
        {
            UseLight(lightType);
            m_ShadowBiasSettings.normalBiasMode = ShadowNormalBiasMode.Receiver;

            byte[] noCaster = RenderWithCaster(null);
            byte[] cube = RenderWithCaster(m_CubeMesh);
            byte[] nanNormalCube = RenderWithCaster(m_NaNNormalCubeMesh);

            Assert.That(CountDifferentPixels(cube, noCaster), Is.GreaterThan(0), "The cube must cast a shadow onto the plane.");
            Assert.That(CountDifferentPixels(nanNormalCube, cube), Is.Zero,
                "In the Shadow Receiver mode the shadow caster pass must not read the vertex normal, so a cube with NaN normals must cast the same shadow as the cube.");
        }

        [Test]
        public void ShadowCasterPass_ShadowCasterNormalBiasMode_ReadsVertexNormals([Values(LightType.Directional, LightType.Spot)] LightType lightType)
        {
            UseLight(lightType);
            m_ShadowBiasSettings.normalBiasMode = ShadowNormalBiasMode.Caster;

            byte[] noCaster = RenderWithCaster(null);
            byte[] cube = RenderWithCaster(m_CubeMesh);
            byte[] nanNormalCube = RenderWithCaster(m_NaNNormalCubeMesh);

            Assert.That(CountDifferentPixels(cube, noCaster), Is.GreaterThan(0), "The cube must cast a shadow onto the plane.");
            Assert.That(CountDifferentPixels(nanNormalCube, cube), Is.GreaterThan(0),
                "In the Shadow Caster mode the shadow caster pass applies the normal bias, so NaN normals must change the shadow. Otherwise the Shadow Receiver mode test could not detect a normal read.");
        }
    }
}
