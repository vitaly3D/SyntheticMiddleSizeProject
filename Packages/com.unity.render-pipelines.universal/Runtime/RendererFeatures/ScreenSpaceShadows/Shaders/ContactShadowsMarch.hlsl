#ifndef UNIVERSAL_CONTACT_SHADOWS_MARCH_INCLUDED
#define UNIVERSAL_CONTACT_SHADOWS_MARCH_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

#define CONTACT_SHADOWS_WAVE_SIZE 64

#if UNITY_REVERSED_Z
    #define CONTACT_SHADOWS_Z_SIGN (-1.0)
    #define CONTACT_SHADOWS_IS_SKY(depth) ((depth) <= 1e-7)
    #define CONTACT_SHADOWS_DEPTH_FROM_CLIP(z) (z)
    #define CONTACT_SHADOWS_CLIP_FROM_DEPTH(depth) (depth)
#else
    #define CONTACT_SHADOWS_Z_SIGN 1.0
    #define CONTACT_SHADOWS_IS_SKY(depth) ((depth) >= 1.0 - 1e-7)
    // OpenGL clip space depth runs from -1 to 1, while the depth texture stores 0 to 1.
    #define CONTACT_SHADOWS_DEPTH_FROM_CLIP(z) ((z) * 0.5 + 0.5)
    #define CONTACT_SHADOWS_CLIP_FROM_DEPTH(depth) ((depth) * 2.0 - 1.0)
#endif

float LoadContactShadowsDepth(Texture2D<float> depthTexture, bool xMajor, int majorPixel, int minorPixel, int majorSize, int minorSize)
{
    if (majorPixel < 0 || majorPixel >= majorSize || minorPixel < 0 || minorPixel >= minorSize)
        return UNITY_RAW_FAR_CLIP_VALUE;
    int2 pixel = xMajor ? int2(majorPixel, minorPixel) : int2(minorPixel, majorPixel);
    return depthTexture[pixel];
}

// The ray's position at a distance, relative to the lower edge of the ray's pixel at the segment end. Measured from the segment end, so
// it keeps full precision when the light is far off screen, and kept apart from the ray index, since rounding the sum to a screen
// coordinate can skip a pixel between neighboring rays.
float GetContactShadowsRayOffset(float rayCenter, float lightMinor, int distance, int segmentEnd)
{
    float towardLight = (float)(segmentEnd - distance) / (float)segmentEnd;
    return 0.5 - (rayCenter - lightMinor) * towardLight;
}

float SampleContactShadowsDepth(Texture2D<float> depthTexture, int distance, int ray, float rayCenter, int segmentEnd, float lightMajor,
    float lightMinor, bool positiveMajor, bool xMajor, int majorSize, int minorSize, float selfShadowingTolerance, float lightDepth,
    out float depthSlope)
{
    float rayOffset = GetContactShadowsRayOffset(rayCenter, lightMinor, distance, segmentEnd);
    float rayOffsetPixel = floor(rayOffset);
    int minorPixel = ray + (int)rayOffsetPixel;
    int majorPixel = positiveMajor ? (int)floor(lightMajor) + distance : (int)ceil(lightMajor) - distance;

    float minorOffset = rayOffset - rayOffsetPixel - 0.5;
    int neighborStep = minorOffset > 0.0 ? 1 : -1;

    float depth = LoadContactShadowsDepth(depthTexture, xMajor, majorPixel, minorPixel, majorSize, minorSize);
    float neighborDepth = LoadContactShadowsDepth(depthTexture, xMajor, majorPixel, minorPixel + neighborStep, majorSize, minorSize);

    // A small step to the neighbor is the same surface. A large step is still the same surface when the three pixels lie in a line,
    // since device depth changes linearly across a plane, which keeps steep and distant planes from being treated as edges.
    float depthRange = abs(UNITY_RAW_FAR_CLIP_VALUE - depth);
    float edgeThreshold = depthRange * selfShadowingTolerance;
    float neighborStepDepth = neighborDepth - depth;
    float surfaceStepDepth = neighborStepDepth;
    [branch]
    if (abs(neighborStepDepth) > edgeThreshold)
    {
        float oppositeDepth = LoadContactShadowsDepth(depthTexture, xMajor, majorPixel, minorPixel - neighborStep, majorSize, minorSize);
        float oppositeStepDepth = depth - oppositeDepth;

        // A sky pixel, or a sky or off screen pixel on the opposite side, is no surface to continue or line up with, so this pixel keeps its depth.
        // Otherwise, across an edge, continue this pixel's surface with the step from the opposite side when that step is less than half
        // the step to the neighbor, since the nearest pixel alone puts steps on steep surfaces next to silhouettes.
        if (CONTACT_SHADOWS_IS_SKY(depth) || CONTACT_SHADOWS_IS_SKY(oppositeDepth))
            surfaceStepDepth = 0.0;
        else if (abs(neighborStepDepth - oppositeStepDepth) > edgeThreshold)
            surfaceStepDepth = abs(oppositeStepDepth) < 0.5 * abs(neighborStepDepth) ? oppositeStepDepth : 0.0;
    }
    float filteredDepth = depth + surfaceStepDepth * abs(minorOffset);

    depthSlope = distance > 0 ? (filteredDepth - lightDepth) / (float)distance : 1e10;
    return filteredDepth;
}

#endif
