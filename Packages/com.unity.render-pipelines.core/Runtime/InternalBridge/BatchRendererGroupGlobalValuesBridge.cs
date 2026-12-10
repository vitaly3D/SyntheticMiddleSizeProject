namespace UnityEngine.Rendering
{
    // BatchRendererGroup.SetGlobalValuesProvidedByRenderPipeline is internal and only visible to this engine bridge
    // assembly: URP calls it through this class, via Unity.RenderPipelines.Core.Runtime.Shared.
    internal static class BatchRendererGroupGlobalValuesBridge
    {
        public static void SetProvidedByRenderPipeline(bool provided)
        {
            BatchRendererGroup.SetGlobalValuesProvidedByRenderPipeline(provided);
        }
    }
}
