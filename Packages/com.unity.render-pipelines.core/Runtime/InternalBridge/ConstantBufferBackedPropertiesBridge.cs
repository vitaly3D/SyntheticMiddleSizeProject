namespace UnityEngine.Rendering
{
    // These Shader methods are internal and only visible to this engine bridge assembly: URP calls them through this
    // class, via Unity.RenderPipelines.Core.Runtime.Shared.
    internal static class ConstantBufferBackedPropertiesBridge
    {
        public static void SetBackedByConstantBuffer(int nameID, string warning)
        {
            Shader.SetGlobalShaderPropertyBackedByConstantBuffer(nameID, warning);
        }

        public static void ClearWarnings()
        {
            Shader.ClearConstantBufferBackedPropertyWarnings();
        }

        public static void EnableWarnings(bool enable)
        {
            Shader.EnableConstantBufferBackedPropertyWarnings(enable);
        }
    }
}
