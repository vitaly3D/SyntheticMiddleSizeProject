#ifndef UNIVERSAL_AUTOMATIC_EXPOSURE_COMMON_INCLUDED
#define UNIVERSAL_AUTOMATIC_EXPOSURE_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/PhysicalCamera.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/AutomaticExposureMetering.hlsl"

// Inverse of ConvertEV100ToExposure.
float ConvertExposureToEV100(float exposure, float exposureScale)
{
    return -log2(exposureScale * exposure);
}

// Returns the luminance of a sample of the camera color without the exposure it was rendered with, in the linear space
// that post-processing works in. In Gamma color space the camera color holds gamma-encoded values, which post-processing
// linearizes.
float GetMeteredLuminance(float3 color, float inverseExposure, bool isGammaEncoded)
{
    color *= inverseExposure;
    return Luminance(isGammaEncoded ? PositivePow(color, float3(2.2, 2.2, 2.2)) : color);
}

// Returns the EV100 that a luminance from GetMeteredLuminance measures. In Gamma color space the exposure scales the
// gamma-encoded camera color, so it scales the linear luminance by its power 2.2. The EV100 is then the one whose exposure
// has the effect of the measured EV100 on the linear luminance, which is also the Fixed exposure that gives the same image.
float ComputeMeteredEV100(float luminance, float calibrationConstant, float exposureScale, bool isGammaEncoded)
{
    float ev100 = ComputeEV100FromAvgLuminance(max(luminance, 1e-4), calibrationConstant);
    if (isGammaEncoded)
    {
        // Solves ConvertEV100ToExposure(result, exposureScale)^2.2 == ConvertEV100ToExposure(ev100, exposureScale).
        float lensEV = log2(exposureScale);
        ev100 = (ev100 + lensEV) / 2.2 - lensEV;
    }
    return ev100;
}

// A frame can leave out every sample, such as when all of them are infinite or NaN. It then measures the EV100 that keeps
// the current exposure, instead of the EV100 of an empty average.
float GetMeasuredEV100(float averageEV100, float weight, float currentEV100, float compensation)
{
    return weight > 0.0 ? averageEV100 : currentEV100 + compensation;
}

// Returns the EV100 that exposes the next frame, from the average EV100 measured in the current one.
// Kept apart from the measurement, so other ways of measuring the scene can share it.
float EvaluateAutomaticExposure(float measuredEV100, float currentEV100, float compensation, float limitMin, float limitMax,
    bool adaptProgressively, float speedDarkToLight, float speedLightToDark, float deltaTime)
{
    float ev100 = measuredEV100 - compensation;
    if (adaptProgressively)
        ev100 = ComputeLuminanceAdaptation(currentEV100, ev100, speedDarkToLight, speedLightToDark, deltaTime);

    return clamp(ev100, limitMin, limitMax);
}

#endif
