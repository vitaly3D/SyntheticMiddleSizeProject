#if ENABLE_UI_MODULE
namespace UnityEngine.Rendering
{
    static class CanvasBridge
    {
        internal static bool isBackdropCaptureRequested => Canvas.isBackdropCaptureRequested;

        internal static void SetBackdropTarget(RenderTexture target) => Canvas.SetBackdropTarget(target);
    }
}
#endif
