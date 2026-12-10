using UnityEngine;
using UnityEngine.PathTracing.Core;
using UnityEngine.PathTracing.Integration;
using UnityEngine.PathTracing.Lightmapping;
using UnityEngine.Rendering;
using UnityEngine.Rendering.UnifiedRayTracing;

namespace UnityEditor.PathTracing.LightBakerBridge
{
    internal static class PathTracingResourceLoading
    {
        const string k_PackageFolder = "Packages/com.unity.render-pipelines.core/Runtime/PathTracing/";

        internal static void Load(this LightmapResourceLibrary library, RayTracingContext context)
        {
            RayTracingBackend backend = context.BackendType;

            library.GBufferShader = LoadKernel("Shaders/LightmapGBufferIntegration.compute", "Accumulate", backend);

            library.NormalizationShader = LoadComputeShader("Shaders/ResolveAccumulation.compute");
            library.DirectStochasticLightShader = LoadKernel("Shaders/LightmapDirectStochasticLightIntegration.compute", "Accumulate", backend);
            library.DirectBRDFAccumulationShader = LoadKernel("Shaders/LightmapDirectBRDFIntegration.compute", "Accumulate", backend);
            library.DirectDirectionalAndEnvironmentShader = LoadKernel("Shaders/LightmapDirectDirectionalAndEnvironmentIntegration.compute", "Accumulate", backend);
            library.AOAccumulationShader = LoadKernel("Shaders/LightmapAOIntegration.compute", "Accumulate", backend);
            library.ValidityAccumulationShader = LoadKernel("Shaders/LightmapValidityIntegration.compute", "Accumulate", backend);
            library.IndirectAccumulationShader = LoadKernel("Shaders/LightmapIndirectIntegration.compute", "Accumulate", backend);
            library.ShadowMaskAccumulationShader = LoadKernel("Shaders/LightmapShadowMaskIntegration.compute", "Accumulate", backend);
            library.GBufferDebugShader = LoadKernel("Shaders/LightmapGBufferDebug.compute", "Accumulate", backend);

            library.NormalAccumulationShader = LoadKernel("Shaders/LightmapNormalIntegration.compute", "Accumulate", backend);

            library.UVFallbackBufferGenerationMaterial = new Material(AssetDatabase.LoadAssetAtPath<Shader>(k_PackageFolder + "Shaders/Lightmapping/UVFallbackBufferGeneration.shader"));

            library.OccupancyShader = LoadComputeShader("Shaders/LightmapOccupancy.compute");

            library.ExpansionHelpers = LoadComputeShader("Shaders/ExpansionHelpers.compute");

            library.ComputeHelpers = new LightmapIntegrationHelpers.ComputeHelpers();
            library.ComputeHelpers.Load();

            ChartRasterizer.LoadShaders(out library.SoftwareChartRasterizationShader, out library.HardwareChartRasterizationShader);

            library.BoxFilterShader = library.ComputeHelpers.ComputeHelperShader;
            library.SelectGraphicsBufferShader = library.ComputeHelpers.ComputeHelperShader;
            library.CopyTextureAdditiveShader = library.ComputeHelpers.ComputeHelperShader;
        }

        internal static void Load(this ProbeIntegratorResources resources, RayTracingContext context)
        {
            RayTracingBackend backend = context.BackendType;

            resources.IndirectShader = LoadKernel("Shaders/ProbeIntegrationIndirect.compute", "IntegrateIndirectRadiance", backend);
            resources.DirectStochasticLightShader = LoadKernel("Shaders/ProbeIntegrationDirectStochasticLight.compute", "IntegrateDirectRadiance", backend);
            resources.DirectDirectionalAndEnviromentShader = LoadKernel("Shaders/ProbeIntegrationDirectDirectionalAndEnvironment.compute", "IntegrateDirectRadiance", backend);
            resources.ValidityShader = LoadKernel("Shaders/ProbeIntegrationValidity.compute", "IntegrateValidity", backend);
            resources.OcclusionShader = LoadKernel("Shaders/ProbeIntegrationOcclusion.compute", "IntegrateOcclusion", backend);
            resources.GatherKernel = new(SegmentedReduction.LoadShader());
        }

        static ComputeShader LoadComputeShader(string path) => AssetDatabase.LoadAssetAtPath<ComputeShader>(k_PackageFolder + path);

        static RayQueryKernel LoadKernel(string path, string kernelName, RayTracingBackend backend) => new RayQueryKernel(LoadComputeShader(path), kernelName, backend);
    }
}
