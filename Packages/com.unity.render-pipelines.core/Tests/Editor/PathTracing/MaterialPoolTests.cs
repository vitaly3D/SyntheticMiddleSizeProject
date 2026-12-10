using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;
using UnityEngine.PathTracing.Core;
using UnityEngine.TestTools;

namespace UnityEngine.PathTracing.Tests
{
    internal class MaterialPoolTests
    {
        private MaterialPool _pool;
        private readonly List<Object> _objects = new();

        [SetUp]
        public void Setup()
        {
            var worldResources = new WorldResourceSet();
            worldResources.LoadFromAssetDatabase();
            _pool = new MaterialPool(worldResources.SetAlphaChannelShader, worldResources.BlitCubemap, worldResources.BlitGrayScaleCookie, maxSliceCount: 1);
        }

        [TearDown]
        public void TearDown()
        {
            _pool?.Dispose();
            foreach (var obj in _objects)
                Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private RenderTexture CreateRenderTexture(int size)
        {
            var texture = new RenderTexture(size, size, 0, GraphicsFormat.R8G8B8A8_UNorm);
            texture.Create();
            _objects.Add(texture);
            return texture;
        }

        private MaterialPool.MaterialDescriptor CreateDescriptor(int albedoSize)
        {
            return new MaterialPool.MaterialDescriptor
            {
                Albedo = CreateRenderTexture(albedoSize),
                AlbedoScale = Vector2.one,
                EmissionType = Core.MaterialPropertyType.None,
                TransmissionChannels = TransmissionChannels.None,
                Alpha = 1.0f,
            };
        }

        [Test]
        public void AddMaterial_AtlasFull_IsRejected()
        {
            Assert.IsTrue(_pool.AddMaterial(1, CreateDescriptor(256), UVChannel.UV0));
            Assert.IsFalse(_pool.AddMaterial(2, CreateDescriptor(256), UVChannel.UV0));
            Assert.AreEqual(1, _pool.MaterialCount);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void UpdateMaterial_ShrinkAtLimit_FreesSpaceForMoreMaterials()
        {
            Assert.IsTrue(_pool.AddMaterial(1, CreateDescriptor(256), UVChannel.UV0));
            Assert.IsTrue(_pool.UpdateMaterial(1, CreateDescriptor(64), UVChannel.UV0));

            _pool.GetAtlasUsage(out var albedo, out _, out _);
            Assert.AreEqual(1, albedo.UsedSliceCount);

            Assert.IsTrue(_pool.AddMaterial(2, CreateDescriptor(64), UVChannel.UV0));
            Assert.AreEqual(2, _pool.MaterialCount);
        }

        [Test]
        public void UpdateMaterial_GrowAtLimit_UpdatesInPlace()
        {
            Assert.IsTrue(_pool.AddMaterial(1, CreateDescriptor(64), UVChannel.UV0));
            Assert.IsTrue(_pool.AddMaterial(2, CreateDescriptor(128), UVChannel.UV0));
            Assert.IsTrue(_pool.AddMaterial(3, CreateDescriptor(64), UVChannel.UV0));

            var grown = CreateDescriptor(256);
            grown.EmissionType = Core.MaterialPropertyType.Color;
            grown.EmissionColor = Vector3.one;
            Assert.IsTrue(_pool.UpdateMaterial(1, grown, UVChannel.UV0), "Without room for a bigger node, the texture should be scaled into the existing one.");
            Assert.IsTrue(_pool.IsEmissive(1, out _), "The rest of the material update should be applied.");

            _pool.GetAtlasUsage(out var albedo, out _, out _);
            Assert.AreEqual(1, albedo.UsedSliceCount);
            Assert.AreEqual(3, _pool.MaterialCount);
        }

        private static readonly Vector2[] k_WrapModeTestUVs =
        {
            new(1.25f, 0.5f),
            new(1.75f, 0.5f),
            new(-0.25f, 0.5f),
            new(-1.25f, 0.5f),
        };

        private static bool[] ExpectedFirstHalfForWrapModeTestUVs(TextureWrapMode wrapMode)
        {
            return wrapMode switch
            {
                TextureWrapMode.Repeat => new[] { true, false, false, false },
                TextureWrapMode.Clamp => new[] { false, false, true, true },
                TextureWrapMode.Mirror => new[] { false, true, true, false },
                TextureWrapMode.MirrorOnce => new[] { false, false, true, false },
                _ => throw new System.ArgumentOutOfRangeException(nameof(wrapMode)),
            };
        }

        private Texture2D CreateHalvesTexture(int size, Color32 firstHalfColor, Color32 secondHalfColor, TextureWrapMode wrapMode)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                wrapMode = wrapMode,
                filterMode = FilterMode.Point,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = x < size / 2 ? firstHalfColor : secondHalfColor;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            _objects.Add(texture);
            return texture;
        }

        [Test]
        public void SampleMaterial_UVOutsideUnitRange_EachTextureFollowsItsOwnWrapMode([Values] TextureWrapMode albedoWrapMode)
        {
            var wrapModes = (TextureWrapMode[])System.Enum.GetValues(typeof(TextureWrapMode));
            int albedoWrapModeIndex = System.Array.IndexOf(wrapModes, albedoWrapMode);
            var emissionWrapMode = wrapModes[(albedoWrapModeIndex + 1) % wrapModes.Length];
            var transmissionWrapMode = wrapModes[(albedoWrapModeIndex + 2) % wrapModes.Length];

            const int textureSize = 64;
            var red = new Color32(255, 0, 0, 255);
            var green = new Color32(0, 255, 0, 255);
            var descriptor = new MaterialPool.MaterialDescriptor
            {
                Albedo = CreateHalvesTexture(textureSize, red, green, albedoWrapMode),
                AlbedoScale = Vector2.one,
                Emission = CreateHalvesTexture(textureSize, red, green, emissionWrapMode),
                EmissionScale = Vector2.one,
                EmissionType = Core.MaterialPropertyType.Texture,
                Transmission = CreateHalvesTexture(textureSize, red, green, transmissionWrapMode),
                TransmissionScale = Vector2.one,
                TransmissionChannels = TransmissionChannels.RGB,
                Alpha = 1.0f,
                PointSampleAlbedo = true,
                PointSampleEmission = true,
                PointSampleTransmission = true,
            };
            const ulong materialHandle = 1;
            Assert.IsTrue(_pool.AddMaterial(materialHandle, descriptor, UVChannel.UV0));
            _pool.GetMaterialInfo(materialHandle, out uint materialIndex, out _);

            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Packages/com.unity.render-pipelines.core/Tests/Editor/PathTracing/Shaders/MaterialPoolSampleTest.compute");
            Assert.IsNotNull(shader);
            int kernel = shader.FindKernel("SampleMaterial");

            int uvCount = k_WrapModeTestUVs.Length;
            using var uvBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, uvCount, sizeof(float) * 2);
            using var albedoBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, uvCount, sizeof(float) * 4);
            using var emissionBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, uvCount, sizeof(float) * 4);
            using var transmissionBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, uvCount, sizeof(float) * 4);
            uvBuffer.SetData(k_WrapModeTestUVs);

            using var cmd = new Rendering.CommandBuffer();
            _pool.Build(cmd);
            cmd.SetComputeBufferParam(shader, kernel, "g_MaterialList", _pool.MaterialBuffer);
            cmd.SetComputeTextureParam(shader, kernel, "g_AlbedoTextures", _pool.AlbedoTextures);
            cmd.SetComputeTextureParam(shader, kernel, "g_EmissionTextures", _pool.EmissionTextures);
            cmd.SetComputeTextureParam(shader, kernel, "g_TransmissionTextures", _pool.TransmissionTextures);
            cmd.SetComputeFloatParam(shader, "g_AtlasTexelSize", 1.0f / _pool.AlbedoTextures.width);
            cmd.SetComputeIntParam(shader, "g_MaterialIndex", (int)materialIndex);
            cmd.SetComputeIntParam(shader, "g_UVCount", uvCount);
            cmd.SetComputeBufferParam(shader, kernel, "g_UVs", uvBuffer);
            cmd.SetComputeBufferParam(shader, kernel, "g_Albedo", albedoBuffer);
            cmd.SetComputeBufferParam(shader, kernel, "g_Emission", emissionBuffer);
            cmd.SetComputeBufferParam(shader, kernel, "g_Transmission", transmissionBuffer);
            cmd.DispatchCompute(shader, kernel, 1, 1, 1);
            Graphics.ExecuteCommandBuffer(cmd);

            var albedo = new Vector4[uvCount];
            var emission = new Vector4[uvCount];
            var transmission = new Vector4[uvCount];
            albedoBuffer.GetData(albedo);
            emissionBuffer.GetData(emission);
            transmissionBuffer.GetData(transmission);

            bool[] albedoExpectedFirstHalf = ExpectedFirstHalfForWrapModeTestUVs(albedoWrapMode);
            bool[] emissionExpectedFirstHalf = ExpectedFirstHalfForWrapModeTestUVs(emissionWrapMode);
            bool[] transmissionExpectedFirstHalf = ExpectedFirstHalfForWrapModeTestUVs(transmissionWrapMode);
            for (int i = 0; i < uvCount; i++)
            {
                float u = k_WrapModeTestUVs[i].x;
                Assert.AreEqual(albedoExpectedFirstHalf[i], albedo[i].x > albedo[i].y,
                    $"Albedo with wrap mode {albedoWrapMode} sampled at u={u} returned {albedo[i]}.");
                Assert.AreEqual(emissionExpectedFirstHalf[i], emission[i].x > emission[i].y,
                    $"Emission with wrap mode {emissionWrapMode} sampled at u={u} returned {emission[i]}.");
                Assert.AreEqual(transmissionExpectedFirstHalf[i], transmission[i].x > transmission[i].y,
                    $"Transmission with wrap mode {transmissionWrapMode} sampled at u={u} returned {transmission[i]}.");
            }
        }
    }
}
