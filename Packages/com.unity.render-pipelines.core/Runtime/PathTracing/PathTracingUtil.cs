using System;
using Unity.Collections.LowLevel.Unsafe;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Sampling;
using UnityEngine.Rendering.UnifiedRayTracing;
using static UnityEngine.PathTracing.Core.World;

namespace UnityEngine.PathTracing.Core
{
    internal class Util
    {
        internal static class ShaderProperties
        {
            public static readonly int ScramblingTileXSPP = Shader.PropertyToID("_ScramblingTileXSPP");
            public static readonly int RankingTileXSPP = Shader.PropertyToID("_RankingTileXSPP");
            public static readonly int ScramblingTexture = Shader.PropertyToID("_ScramblingTexture");
            public static readonly int OwenScrambledTexture = Shader.PropertyToID("_OwenScrambledTexture");
            public static readonly int NumLights = Shader.PropertyToID("g_NumLights");
            public static readonly int NumEmissiveMeshes = Shader.PropertyToID("g_NumEmissiveMeshes");
            public static readonly int LightList = Shader.PropertyToID("g_LightList");
            public static readonly int MainDirectionalLight = Shader.PropertyToID("g_MainDirectionalLight");
            public static readonly int HasMainDirectionalLight = Shader.PropertyToID("g_HasMainDirectionalLight");
            public static readonly int HasEnvironmentLight = Shader.PropertyToID("g_HasEnvironmentLight");
            public static readonly int LightFalloff = Shader.PropertyToID("g_LightFalloff");
            public static readonly int LightFalloffLUTRange = Shader.PropertyToID("g_LightFalloffLUTRange");
            public static readonly int LightFalloffLUTLength = Shader.PropertyToID("g_LightFalloffLUTLength");
            public static readonly int MaterialList = Shader.PropertyToID("g_MaterialList");
            public static readonly int AlbedoTextures = Shader.PropertyToID("g_AlbedoTextures");
            public static readonly int EmissionTextures = Shader.PropertyToID("g_EmissionTextures");
            public static readonly int TransmissionTextures = Shader.PropertyToID("g_TransmissionTextures");
            public static readonly int AtlasTexelSize = Shader.PropertyToID("g_AtlasTexelSize");
            public static readonly int EnvironmentCdfConditionalResolution = Shader.PropertyToID("_EnvironmentCdfConditionalResolution");
            public static readonly int EnvironmentCdfMarginalResolution = Shader.PropertyToID("_EnvironmentCdfMarginalResolution");
            public static readonly int EnvironmentCdfConditionalBuffer = Shader.PropertyToID("_EnvironmentCdfConditionalBuffer");
            public static readonly int EnvironmentCdfMarginalBuffer = Shader.PropertyToID("_EnvironmentCdfMarginalBuffer");
            public static readonly int SceneAccelStruct = Shader.PropertyToID("g_SceneAccelStruct");
            public static readonly int EnvTex = Shader.PropertyToID("g_EnvTex");
            public static readonly int LightEvaluations = Shader.PropertyToID("g_LightEvaluations");
            public static readonly int PathtracerAsGiPreviewMode = Shader.PropertyToID("g_PathtracerAsGiPreviewMode");
            public static readonly int RenderedInstances = Shader.PropertyToID("g_RenderedInstances");
            public static readonly int PreExpose = Shader.PropertyToID("g_PreExpose");
            public static readonly int BounceCount = Shader.PropertyToID("g_BounceCount");
            public static readonly int MaxIntensity = Shader.PropertyToID("g_MaxIntensity");
            public static readonly int ExposureScale = Shader.PropertyToID("g_ExposureScale");
            public static readonly int LightPickingMethod  = Shader.PropertyToID("g_LightPickingMethod");
            public static readonly int IndirectScale = Shader.PropertyToID("g_IndirectScale");
            public static readonly int FrameIndex = Shader.PropertyToID("g_FrameIndex");
            public static readonly int EnableSubPixelJittering = Shader.PropertyToID("g_EnableSubPixelJittering");
            public static readonly int AlbedoBoost = Shader.PropertyToID("g_AlbedoBoost");
            public static readonly int EnvIntensityMultiplier = Shader.PropertyToID("g_EnvIntensityMultiplier");
            public static readonly int ExposureTexture = Shader.PropertyToID("_ExposureTexture");
            public static readonly int CookieAtlas = Shader.PropertyToID("g_CookieAtlas");
            public static readonly int CubemapAtlas = Shader.PropertyToID("g_CubemapAtlas");
        }

        public static void BindLightBuffers(CommandBuffer cmd, RayQueryKernel kernel, World world)
        {
            Debug.Assert(world.LightListBuffer != null);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.LightPickingMethod, (int)world.lightPickingMethod);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.NumLights, world.LightCount);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.NumEmissiveMeshes, world.MeshLightCount);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.LightList, world.LightListBuffer);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.MainDirectionalLight, world.MainDirectionalLightBuffer);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.HasMainDirectionalLight, world.HasMainDirectionalLight ? 1 : 0);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.HasEnvironmentLight, world.HasEnvironmentLight ? 1 : 0);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.LightFalloff, world.LightFalloffBuffer);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.LightFalloffLUTRange, world.LightFalloffLUTRangeBuffer);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.LightFalloffLUTLength, (int)world.LightFalloffLUTLength);
            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.CookieAtlas, world.GetLightCookieTextures());
            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.CubemapAtlas, world.GetLightCubemapTextures());
            world.BindLightAccelerationStructure(cmd, kernel);
        }

        internal static void BindMaterials(CommandBuffer cmd, RayQueryKernel kernel, World world)
        {
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.MaterialList, world.GetMaterialListBuffer());
        }

        internal static void BindTextures(CommandBuffer cmd, RayQueryKernel kernel, World world)
        {
            var albedoAtlas = world.GetMaterialAlbedoTextures();
            var emissionAtlas = world.GetMaterialEmissionTextures();
            var transmissionAtlas = world.GetMaterialTransmissionTextures();

            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.AlbedoTextures, albedoAtlas);
            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.EmissionTextures, emissionAtlas);
            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.TransmissionTextures, transmissionAtlas);

            if (albedoAtlas != null)
                Debug.Assert(albedoAtlas.width == albedoAtlas.height, "Atlas expected to be square");
            if (emissionAtlas != null)
                Debug.Assert(emissionAtlas.width == albedoAtlas.width && emissionAtlas.height == albedoAtlas.height, "Atlases expected to have same size");
            if (transmissionAtlas != null)
                Debug.Assert(transmissionAtlas.width == albedoAtlas.width && transmissionAtlas.height == albedoAtlas.height, "Atlases expected to have same size");

            int atlasSize = albedoAtlas?.width ?? 1;
            float atlasTexelSize = 1.0f / atlasSize;
            cmd.SetComputeFloatParam(kernel.Shader, ShaderProperties.AtlasTexelSize, atlasTexelSize);
        }

        internal static void BindMaterialsAndTextures(CommandBuffer cmd, RayQueryKernel kernel, World world)
        {
            BindMaterials(cmd, kernel, world);
            BindTextures(cmd, kernel, world);
        }

        // Helper function to set the skybox CDF resources
        internal static void SetEnvSamplingShaderParams(CommandBuffer cmd, RayQueryKernel kernel, EnvironmentCDF envCDF)
        {
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.EnvironmentCdfConditionalResolution, envCDF.ConditionalResolution);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.EnvironmentCdfMarginalResolution, envCDF.MarginalResolution);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.EnvironmentCdfConditionalBuffer, envCDF.ConditionalBuffer);
            cmd.SetComputeBufferParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.EnvironmentCdfMarginalBuffer, envCDF.MarginalBuffer);
        }

        internal static void BindAccelerationStructure(CommandBuffer cmd, RayQueryKernel kernel, AccelStructAdapter accel)
        {
            accel.Bind(cmd, "g_SceneAccelStruct", kernel.Shader, kernel.KernelIndex);
        }

        internal static void BindWorld(CommandBuffer cmd, RayQueryKernel kernel, World world)
        {
            BindAccelerationStructure(cmd, kernel, world.GetAccelerationStructure());
            BindLightBuffers(cmd, kernel, world);
            BindMaterialsAndTextures(cmd, kernel, world);

            var envTex = world.GetEnvironmentTexture(cmd, out EnvironmentCDF envCDF);
            cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, Shader.PropertyToID("g_EnvTex"), envTex);
            SetEnvSamplingShaderParams(cmd, kernel, envCDF);

            world.GetAccelerationStructure().BindTerrainResources(cmd, kernel.Shader, kernel.KernelIndex);
        }

        static internal void BindPathTracingInputs(
            CommandBuffer cmd,
            RayQueryKernel kernel,
            uint risCandidateCount,
            bool preExpose,
            int bounces,
            float environmentIntensityMultiplier,
            RenderedGameObjectsFilter renderedGameObjectsFilter,
            SamplingResources samplingResources,
            RTHandle emptyTexture)
        {
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.LightEvaluations, (int)risCandidateCount);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.PathtracerAsGiPreviewMode, 0);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.RenderedInstances, (int)renderedGameObjectsFilter);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.PreExpose, preExpose ? 1 : 0);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.BounceCount, bounces);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.MaxIntensity, int.MaxValue);
            cmd.SetComputeFloatParam(kernel.Shader, ShaderProperties.ExposureScale, 1.0f);
            cmd.SetComputeFloatParam(kernel.Shader, ShaderProperties.IndirectScale, 1.0f);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.FrameIndex, 0);
            cmd.SetComputeIntParam(kernel.Shader, ShaderProperties.EnableSubPixelJittering, 0);
            cmd.SetComputeFloatParam(kernel.Shader, ShaderProperties.AlbedoBoost, 1.0f);
            cmd.SetComputeFloatParam(kernel.Shader, ShaderProperties.EnvIntensityMultiplier, environmentIntensityMultiplier);
            SamplingResources.Bind(cmd, samplingResources);
            // To avoid shader permutations, we always need to set an exposure texture, even if we don't read it
            if (!preExpose)
            {
                cmd.SetComputeTextureParam(kernel.Shader, kernel.KernelIndex, ShaderProperties.ExposureTexture, emptyTexture);
            }
        }

        internal static void SetLightSamplingKeyword(CommandBuffer cmd, RayQueryKernel kernel, LightSamplingMode lightSamplingMode)
        {
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "LIGHT_SAMPLING_UNIFORM"), lightSamplingMode == LightSamplingMode.Uniform);
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "LIGHT_SAMPLING_RIS"), lightSamplingMode == LightSamplingMode.RIS);
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "LIGHT_SAMPLING_ROUND_ROBIN"), lightSamplingMode == LightSamplingMode.RoundRobin);
        }

        internal static void SetEmissiveSamplingKeyword(CommandBuffer cmd, RayQueryKernel kernel, EmissiveSamplingMode lightSamplingMode)
        {
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "EMISSIVE_SAMPLING_LIGHT"), lightSamplingMode == EmissiveSamplingMode.LightSampling);
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "EMISSIVE_SAMPLING_BRDF"), lightSamplingMode == EmissiveSamplingMode.BRDFSampling);
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "EMISSIVE_SAMPLING_MIS"), lightSamplingMode == EmissiveSamplingMode.MIS);
        }

        internal static void SetTerrainRayMarchingKeyword(CommandBuffer cmd, RayQueryKernel kernel, bool enableTerrain)
        {
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "TERRAIN_RAY_MARCHING_ENABLED"), enableTerrain);
        }

        internal static void SetTransmissionKeyword(CommandBuffer cmd, RayQueryKernel kernel, bool enableTransmission)
        {
            cmd.SetKeyword(kernel.Shader, new LocalKeyword(kernel.Shader, "TRANSMISSION_ENABLED"), enableTransmission);
        }

        internal static RayTracingResources LoadOrCreateRayTracingResources()
        {
            RayTracingResources resources = new RayTracingResources();
#if UNITY_EDITOR
            resources.Load();
#endif
            return resources;
        }


        internal static bool IsStatic(GameObject obj)
        {
#if UNITY_EDITOR
            // If we are in the editor, access the StaticEditorFlags
            int flags = (int)GameObjectUtility.GetStaticEditorFlags(obj);
            return (flags & (int)StaticEditorFlags.ContributeGI) != 0;
#else
            return obj.isStatic;
#endif
        }

        internal static bool IsCookieValid(uint cookieTextureIndex)
        {
            return cookieTextureIndex != UInt32.MaxValue;
        }

        internal static bool IsPunctualLightType(LightType lightType)
        {
            return lightType == LightType.Directional || lightType == LightType.Spot || lightType == LightType.Point || lightType == LightType.Box || lightType == LightType.Pyramid;
        }

        // Our old baker, LightBaker, multiplied intensities of punctual lights by PI. This isn't quite correct, but it was never changed as it would be breaking.
        // The 'multiplyPunctualLightIntensityByPI' can be used to mimic that old behavior.
        internal static LightDescriptor[] ConvertUnityLightsToLightDescriptors(Light[] lights, bool multiplyPunctualLightIntensityByPI)
        {
            LightDescriptor[] lightDescriptors = new LightDescriptor[lights.Length];
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                ref LightDescriptor ld = ref lightDescriptors[i];
                ld.Type = light.type;
                ld.LinearLightColor = GetLinearLightColor(light);
                if (multiplyPunctualLightIntensityByPI && IsPunctualLightType(light.type))
                    ld.LinearLightColor *= Mathf.PI;
                ld.Shadows = light.shadows;
                ld.Transform = light.transform.localToWorldMatrix;
                ld.ColorTemperature = light.colorTemperature;
#if UNITY_EDITOR
                ld.LightmapBakeType = light.lightmapBakeType;
#else
                ld.LightmapBakeType = LightmapBakeType.Baked;
#endif
                ld.AreaSize = light.areaSize;
                ld.SpotAngle = light.spotAngle;
                ld.InnerSpotAngle = light.innerSpotAngle;
                ld.CullingMask = (uint)light.cullingMask;
                ld.BounceIntensity = light.bounceIntensity;
                ld.Range = light.range;
                ld.ShadowMaskChannel = -1;
                ld.UseColorTemperature = light.useColorTemperature;
                ld.FalloffType = Experimental.GlobalIllumination.FalloffType.InverseSquared; // When we extract lights for the path tracer, we assume inverse squared falloff.
                ld.ShadowRadius = Util.IsPunctualLightType(light.type) ? light.shapeRadius : 0.0f;
                ld.CookieTexture = light.cookie;
                ld.CookieSize = Math.Max(light.cookieSize2D.x, light.cookieSize2D.y);
            }
            return lightDescriptors;
        }

        // Copy of internal API from Color.cs
        private static Color RGBMultiplied(Color color, float multiplier)
        {
            return new Color(color.r * multiplier, color.g * multiplier, color.b * multiplier, color.a);
        }

        internal static Vector3 GetLinearLightColor(Light light)
        {
            return GetLinearLightColor(light, 1.0f);
        }

        internal static Vector3 GetLinearLightColor(Light light, float intensityMultiplier)
        {
            float effectiveIntensity = light.intensity * intensityMultiplier;
            Color lightColor = (GraphicsSettings.lightsUseLinearIntensity) ? RGBMultiplied(light.color.linear, effectiveIntensity) : RGBMultiplied(light.color, effectiveIntensity).linear;
            lightColor *= light.useColorTemperature ? Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature) : Color.white;
            return new Vector3(lightColor.r, lightColor.g, lightColor.b) * lightColor.a;
        }

        internal static Material[] GetMaterials(MeshRenderer renderer)
        {
            int submeshCount = 1;
            var meshFilter = renderer.GetComponent<MeshFilter>();
            if (meshFilter)
                submeshCount = renderer.GetComponent<MeshFilter>().sharedMesh.subMeshCount;

            Material[] mats = new Material[submeshCount];
            for (int i = 0; i < mats.Length; ++i)
            {
                if (i < renderer.sharedMaterials.Length && renderer.sharedMaterials[i] != null)
                    mats[i] = renderer.sharedMaterials[i];
                else
                    mats[i] = null;
            }

            return mats;
        }

        internal static ulong EntityIDToUlong(EntityId id)
        {
            Debug.Assert(UnsafeUtility.SizeOf<EntityId>() == sizeof(ulong), "EntityId should be 8 bytes");
            return EntityId.ToULong(id);
        }
    }
}
