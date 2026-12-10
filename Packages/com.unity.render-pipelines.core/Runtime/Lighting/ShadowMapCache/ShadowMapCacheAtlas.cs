using System;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering
{
    internal sealed class ShadowMapCacheAtlas : IDisposable
    {
        RTHandle m_Handle;
        uint m_Generation;

        public RTHandle handle => m_Handle;
        public uint generation => m_Generation;
        public bool isAllocated => m_Handle != null;
        public int size => m_Handle != null ? m_Handle.rt.width : 0;
        public GraphicsFormat depthStencilFormat => m_Handle != null ? m_Handle.rt.depthStencilFormat : GraphicsFormat.None;

        public bool EnsureAllocated(int atlasSize, GraphicsFormat depthStencilFormat, FilterMode filterMode, string name)
        {
            return EnsureTextureAllocated(ShadowMapCacheAtlasAllocator.GetAtlasSize(atlasSize), depthStencilFormat, filterMode, name, ShadowSamplingMode.CompareDepths);
        }

        public bool EnsureTextureAllocated(int textureSize, GraphicsFormat depthStencilFormat, FilterMode filterMode, string name, ShadowSamplingMode samplingMode)
        {
            bool contentLost = m_Handle == null
                || m_Handle.rt == null
                || !m_Handle.rt.IsCreated()
                || m_Handle.rt.width != textureSize
                || m_Handle.rt.depthStencilFormat != depthStencilFormat
                || m_Handle.rt.descriptor.shadowSamplingMode != samplingMode;

            if (!contentLost)
            {
                m_Handle.rt.filterMode = filterMode;
                return false;
            }

            Release();

            var descriptor = new RenderTextureDescriptor(textureSize, textureSize, GraphicsFormat.None, depthStencilFormat, 0)
            {
                shadowSamplingMode = samplingMode
            };
            var renderTexture = new RenderTexture(descriptor)
            {
                name = name,
                filterMode = filterMode,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            renderTexture.Create();
            m_Handle = RTHandles.Alloc(renderTexture);
            ++m_Generation;
            return true;
        }

        public TextureHandle Import(RenderGraph renderGraph)
        {
            var importParams = new ImportResourceParams
            {
                clearOnFirstUse = false,
                discardOnLastUse = false
            };
            return renderGraph.ImportTexture(m_Handle, importParams);
        }

        public void Release()
        {
            if (m_Handle == null)
                return;

            RenderTexture renderTexture = m_Handle.rt;
            m_Handle.Release();
            m_Handle = null;
            if (renderTexture != null)
                CoreUtils.Destroy(renderTexture);
        }

        public void Dispose()
        {
            Release();
        }
    }
}
