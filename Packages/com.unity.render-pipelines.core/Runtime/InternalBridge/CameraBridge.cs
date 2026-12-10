using System;

namespace UnityEngine.Rendering
{
    static class CameraBridge
    {
        internal static void GetLayerCullDistances(Camera camera, Span<float> destination) => camera.GetLayerCullDistances(destination);
    }
}
