// Fragment version of AutomaticExposure.compute, for platforms that cannot run it.
// It samples the same grid with the same weights, one point per pre-pass texel, and reduces 16x16 texels per pass with
// render targets instead of group shared memory.
Shader "Hidden/Universal Render Pipeline/Automatic Exposure"
{
    HLSLINCLUDE
        #pragma target 3.5

        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/AutomaticExposureCommon.hlsl"

        #define REDUCTION_TAPS 16u

        #if defined(_SOURCE_TEXTURE_ARRAY)
            TEXTURE2D_ARRAY(_SourceTexture);
        #else
            TEXTURE2D(_SourceTexture);
        #endif
        // Exposure the source was rendered with, as (multiplier, 1 / multiplier).
        TYPED_TEXTURE2D(float2, _ExposureTexture);
        // Float, so GLES does not read the reduction levels at medium precision.
        TEXTURE2D_FLOAT(_InputTexture);

        float4 _SourceParams;       // xy: UV scale of the source, zw: largest UV to sample with bilinear filtering
        float4 _ExposureParams;     // x: compensation, y: limit min, z: limit max, w: lens imperfection exposure scale
        float4 _AdaptationParams;   // x: speed dark to light, y: speed light to dark, z: delta time, w: 1 to adapt progressively
        float4 _MeteringParams;     // x: meter calibration constant, y: slice count of the source, z: metering mode, w: 1 for gamma-encoded camera color
        float4 _GridParams;         // xy: size of the sample grid, zw: 1 / size

        float2 LoadExposure()
        {
            return LOAD_TEXTURE2D(_ExposureTexture, int2(0, 0)).xy;
        }

        float3 SampleSource(uint2 gridPoint)
        {
            float2 uv = min((gridPoint + 0.5) * _GridParams.zw * _SourceParams.xy, _SourceParams.zw);
        #if defined(_SOURCE_TEXTURE_ARRAY)
            // Samples the slices, such as both eyes of XR single-pass instanced, in a checkerboard.
            uint slice = (gridPoint.x + gridPoint.y) % (uint)_MeteringParams.y;
            return SAMPLE_TEXTURE2D_ARRAY_LOD(_SourceTexture, sampler_LinearClamp, uv, slice, 0.0).xyz;
        #else
            return SAMPLE_TEXTURE2D_LOD(_SourceTexture, sampler_LinearClamp, uv, 0.0).xyz;
        #endif
        }

        float4 Vert(uint vertexID : SV_VertexID) : SV_POSITION
        {
            return GetFullScreenTriangleVertexPosition(vertexID);
        }

        // Outputs the log luminance of the grid point of the texel, and its weight.
        float2 FragPrePass(float4 positionCS : SV_POSITION) : SV_Target
        {
            uint2 gridPoint = (uint2)positionCS.xy;

            // Measure the scene without the pre-exposure the source was rendered with.
            bool isGammaEncoded = _MeteringParams.w > 0.0;
            float luminance = GetMeteredLuminance(SampleSource(gridPoint), LoadExposure().y, isGammaEncoded);

            // Leave out infinite and NaN samples, such as a division by zero in a shader, which would otherwise replace the whole measurement.
            if (IsInf(luminance) || IsNaN(luminance))
                return float2(0.0, 0.0);

            float weight = WeightSample(gridPoint, _GridParams.xy, (uint)_MeteringParams.z);
            return float2(ComputeMeteredEV100(luminance, _MeteringParams.x, _ExposureParams.w, isGammaEncoded), weight);
        }

        // Outputs the weighted average log luminance of the input texels of the texel, and their average weight. Every texel
        // divides its weight sum by the same number of taps, even when some of them fall outside the input, so the average
        // weight stays in the fp16 range at every level and still weights the texels correctly.
        float2 Reduce(uint2 texel, uint2 inputSize)
        {
            uint2 firstTexel = texel * REDUCTION_TAPS;
            uint2 endTexel = min(firstTexel + REDUCTION_TAPS, inputSize);
            float logLuminanceSum = 0.0;
            float weightSum = 0.0;

            UNITY_LOOP
            for (uint y = firstTexel.y; y < endTexel.y; y++)
            {
                UNITY_LOOP
                for (uint x = firstTexel.x; x < endTexel.x; x++)
                {
                    float2 value = LOAD_TEXTURE2D(_InputTexture, uint2(x, y)).xy;
                    logLuminanceSum += value.x * value.y;
                    weightSum += value.y;
                }
            }

            return float2(weightSum > 0.0 ? logLuminanceSum / weightSum : 0.0, weightSum / (REDUCTION_TAPS * REDUCTION_TAPS));
        }

        float2 FragReduction(float4 positionCS : SV_POSITION) : SV_Target
        {
            return Reduce((uint2)positionCS.xy, (uint2)_GridParams.xy);
        }

        float ReduceMeasuredEV100(float currentEV100)
        {
            // The reduction pass wrote one texel per 16x16 texels of the grid.
            uint2 inputSize = ((uint2)_GridParams.xy + REDUCTION_TAPS - 1u) / REDUCTION_TAPS;
            float2 reduced = Reduce(uint2(0u, 0u), inputSize);
            float avgLuminance = reduced.x;
            if (IsNaN(avgLuminance) || IsInf(avgLuminance))
                avgLuminance = 1.0;
            return GetMeasuredEV100(avgLuminance, reduced.y, currentEV100, _ExposureParams.x);
        }

        float2 FragEvaluate(float4 positionCS : SV_POSITION) : SV_Target
        {
            float currentEV100 = ConvertExposureToEV100(LoadExposure().x, _ExposureParams.w);
            float avgLuminance = ReduceMeasuredEV100(currentEV100);
            float ev100 = EvaluateAutomaticExposure(avgLuminance, currentEV100, _ExposureParams.x,
                _ExposureParams.y, _ExposureParams.z, _AdaptationParams.w > 0.0,
                _AdaptationParams.x, _AdaptationParams.y, _AdaptationParams.z);
            float exposure = ConvertEV100ToExposure(ev100, _ExposureParams.w);
            return float2(exposure, rcp(exposure));
        }

        // (current EV100, measured EV100, target EV100, 1) for the exposure debug views, like the debug kernel of the compute shader.
        float4 FragDebugData(float4 positionCS : SV_POSITION) : SV_Target
        {
            float currentEV100 = ConvertExposureToEV100(LoadExposure().x, _ExposureParams.w);
            float avgLuminance = ReduceMeasuredEV100(currentEV100);
            return float4(currentEV100, avgLuminance, avgLuminance - _ExposureParams.x, 1.0);
        }

        // Copies the exposure where CopyTexture is not supported, such as GLES 3.0 without copy_image.
        float2 FragCopy(float4 positionCS : SV_POSITION) : SV_Target
        {
            return LoadExposure();
        }

        // Scales the camera color from the exposure it was rendered with to the measured exposure in the input, with a
        // multiplicative blend.
        float4 FragApply(float4 positionCS : SV_POSITION) : SV_Target
        {
            float scale = LOAD_TEXTURE2D(_InputTexture, int2(0, 0)).x * LoadExposure().y;
            return float4(scale, scale, scale, 1.0);
        }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "Automatic Exposure Pre Pass"

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragPrePass
                #pragma multi_compile_local_fragment _ _SOURCE_TEXTURE_ARRAY
            ENDHLSL
        }

        Pass
        {
            Name "Automatic Exposure Reduction"

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragReduction
            ENDHLSL
        }

        Pass
        {
            Name "Automatic Exposure Evaluate"

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragEvaluate
            ENDHLSL
        }

        Pass
        {
            Name "Automatic Exposure Copy"

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragCopy
            ENDHLSL
        }

        Pass
        {
            Name "Automatic Exposure Debug Data"

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragDebugData
            ENDHLSL
        }

        Pass
        {
            Name "Automatic Exposure Apply"
            Blend DstColor Zero, Zero One

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragApply
            ENDHLSL
        }
    }
}
