#if URP_SHADOW_CACHING
using System.Collections.Generic;

namespace UnityEngine.Rendering.Universal
{
    internal sealed class ShadowMapCachePageCopy
    {
        internal const int k_MaxPagesPerDraw = 256;
        static readonly int s_SourceId = Shader.PropertyToID("_ShadowMapCachePageSource");
        static readonly int s_RectsId = Shader.PropertyToID("_ShadowMapCachePageRects");
        static readonly int s_DepthRemapsId = Shader.PropertyToID("_ShadowMapCachePageDepthRemaps");
        static readonly int s_ExtentsId = Shader.PropertyToID("_ShadowMapCachePageExtents");
        static readonly int s_ParamsId = Shader.PropertyToID("_ShadowMapCachePageParams");
        readonly Vector4[] m_Rects = new Vector4[k_MaxPagesPerDraw];
        readonly Vector4[] m_DepthRemaps = new Vector4[k_MaxPagesPerDraw];
        readonly Vector4[] m_Extents = new Vector4[k_MaxPagesPerDraw];
        MaterialPropertyBlock m_Properties;

        internal static readonly Vector4 k_IdentityDepthRemap = new Vector4(1.0f, 0.0f, 0.0f, 0.0f);

        internal int Draw(RasterCommandBuffer cmd, Material material, RenderTexture source, Vector2Int viewportSize, int pageResolution, List<Vector4> rects, List<Vector4> depthRemaps, List<Vector4> extents = null)
        {
            var pageExtent = new Vector4(pageResolution, pageResolution, pageResolution, pageResolution);
            m_Properties ??= new MaterialPropertyBlock();
            int draws = 0;
            for (int first = 0; first < rects.Count; first += k_MaxPagesPerDraw)
            {
                int count = Mathf.Min(k_MaxPagesPerDraw, rects.Count - first);
                for (int i = 0; i < count; ++i)
                {
                    m_Rects[i] = rects[first + i];
                    m_DepthRemaps[i] = depthRemaps[first + i];
                    m_Extents[i] = extents != null ? extents[first + i] : pageExtent;
                }
                m_Properties.Clear();
                m_Properties.SetTexture(s_SourceId, source, RenderTextureSubElement.Depth);
                m_Properties.SetVectorArray(s_RectsId, m_Rects);
                m_Properties.SetVectorArray(s_DepthRemapsId, m_DepthRemaps);
                m_Properties.SetVectorArray(s_ExtentsId, m_Extents);
                m_Properties.SetVector(s_ParamsId, new Vector4(pageResolution, 1.0f / viewportSize.x, 1.0f / viewportSize.y, 0.0f));
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 6, count, m_Properties);
                ++draws;
            }
            return draws;
        }
    }
}
#endif
