using System.Collections.Generic;

namespace UnityEngine.Rendering.UnifiedRayTracing
{
    // Binding runs every frame, so the property names are built once per acceleration structure name.
    internal sealed class AccelStructPropertyIds
    {
        static readonly Dictionary<string, AccelStructPropertyIds> s_ByName = new();

        public int accelStruct { get; }
        public int bvh { get; }
        public int bottomBvhs { get; }
        public int bottomBvhLeaves { get; }
        public int instanceInfos { get; }
        public int vertexBuffer { get; }

        AccelStructPropertyIds(string name)
        {
            accelStruct = Shader.PropertyToID(name + "accelStruct");
            bvh = Shader.PropertyToID(name + "bvh");
            bottomBvhs = Shader.PropertyToID(name + "bottomBvhs");
            bottomBvhLeaves = Shader.PropertyToID(name + "bottomBvhLeaves");
            instanceInfos = Shader.PropertyToID(name + "instanceInfos");
            vertexBuffer = Shader.PropertyToID(name + "vertexBuffer");
        }

        public static AccelStructPropertyIds Get(string name)
        {
            if (!s_ByName.TryGetValue(name, out var ids))
            {
                ids = new AccelStructPropertyIds(name);
                s_ByName.Add(name, ids);
            }

            return ids;
        }
    }
}
