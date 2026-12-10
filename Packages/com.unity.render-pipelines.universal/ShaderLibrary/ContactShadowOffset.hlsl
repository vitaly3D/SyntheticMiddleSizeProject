#ifndef UNIVERSAL_CONTACT_SHADOW_OFFSET_INCLUDED
#define UNIVERSAL_CONTACT_SHADOW_OFFSET_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

// The "ContactShadowOffset" pass writes one float: the offset, positive toward the camera.

float ContactShadowOffsetDeviceDepth(float deviceDepth, float offset, float4 zBufferParams, float4 projectionParams,
    float4 orthoParams)
{
    // Some Mali GPUs lose negative offsets when these branches are flattened.
    UNITY_BRANCH
    if (offset == 0.0)
        return deviceDepth;

    // Never move a surface more than halfway to the near or far plane, so it cannot pass through the near plane or
    // reach the far plane, near which the march treats depth as sky.
    UNITY_BRANCH
    if (orthoParams.w != 0.0)
    {
        float depthRange = max(projectionParams.z - projectionParams.y, 1e-6);
#if UNITY_REVERSED_Z
        float farHeadroom = deviceDepth * depthRange;
#else
        float farHeadroom = (1.0 - deviceDepth) * depthRange;
#endif
        offset = clamp(offset, -0.5 * farHeadroom, 0.5 * (depthRange - farHeadroom));

        float deviceOffset = offset / depthRange;
#if !UNITY_REVERSED_Z
        deviceOffset = -deviceOffset;
#endif
        return saturate(deviceDepth + deviceOffset);
    }

    float eyeDepth = 1.0 / (zBufferParams.z * deviceDepth + zBufferParams.w);

    float headroom = max(eyeDepth - projectionParams.y, 0.0);
    offset = min(offset, 0.5 * headroom);
    offset = max(offset, -0.5 * max(projectionParams.z - eyeDepth, 0.0));

    float offsetEyeDepth = max(eyeDepth - offset, projectionParams.y);
    return (1.0 / offsetEyeDepth - zBufferParams.w) / zBufferParams.z;
}

#endif
