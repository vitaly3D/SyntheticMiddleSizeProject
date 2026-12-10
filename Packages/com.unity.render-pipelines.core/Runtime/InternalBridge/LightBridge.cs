using System;

namespace UnityEngine.Rendering
{
    static class LightBridge
    {
        internal static void GetLayerShadowCullDistances(Light light, Span<float> destination) => light.GetLayerShadowCullDistances(destination);
    }
}
