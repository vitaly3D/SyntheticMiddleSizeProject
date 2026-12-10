using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Per-camera exposure history: three 1x1 textures holding the exposure multiplier and its inverse.
    /// The current texture pre-exposes this frame. The previous texture holds the exposure of the previous frame,
    /// so passes that sample last frame's color can undo its pre-exposure. The next texture receives the exposure of
    /// the next frame, so the previous texture stays valid for the whole frame.
    /// </summary>
    internal sealed class ExposureHistory : CameraHistoryItem
    {
        static readonly string[] k_TextureNames = { "ExposureHistoryTex0", "ExposureHistoryTex1", "ExposureHistoryTex2" };
        const string k_DebugDataTextureName = "ExposureDebugData";

        readonly int[] m_TextureIds = new int[3];
        int m_DebugDataTextureId;
        int m_DebugDataFrame = -1;
        int m_CurrentIndex;
        // Frames started since allocation, capped at 2.
        int m_StartedFrames;
        bool m_IsCurrentMeasured;
        bool m_IsNextMeasured;
        bool m_IsNextApplied;
        int m_LastMeasuredFrame = -1;

        /// <summary>
        /// Called internally on instance creation.
        /// Sets up RTHandle ids.
        /// </summary>
        /// <param name="owner">BufferedRTHandleSystem of the owning camera.</param>
        /// <param name="typeId">Unique id given to ExposureHistory by the owning camera.</param>
        public override void OnCreate(BufferedRTHandleSystem owner, uint typeId)
        {
            base.OnCreate(owner, typeId);
            m_TextureIds[0] = MakeId(0);
            m_TextureIds[1] = MakeId(1);
            m_TextureIds[2] = MakeId(2);
            m_DebugDataTextureId = MakeId(3);
        }

        /// <summary>
        /// Release the exposure textures.
        /// </summary>
        public override void Reset()
        {
            for (int i = 0; i < m_TextureIds.Length; i++)
                ReleaseHistoryFrameRT(m_TextureIds[i]);
            ReleaseHistoryFrameRT(m_DebugDataTextureId);

            ResetFrames();
        }

        /// <summary>
        /// True when the previous texture holds the exposure of an earlier frame.
        /// </summary>
        internal bool hasPreviousFrame => m_StartedFrames > 1;

        /// <summary>
        /// True when the current texture holds the exposure that the previous frame measured for this one.
        /// </summary>
        internal bool isCurrentMeasured => m_IsCurrentMeasured;

        /// <summary>
        /// True when this frame applied the next exposure to its color, as a camera cut does. The current texture still
        /// holds the exposure the frame started with, which becomes the previous exposure of the next frame.
        /// </summary>
        internal bool isNextApplied => m_IsNextApplied;

        /// <summary>
        /// Index of the frame that last measured the next exposure, or -1 when no frame did.
        /// </summary>
        internal int lastMeasuredFrame => m_LastMeasuredFrame;

        /// <summary>
        /// Index of the frame that last wrote the debug data texture, or -1 when no frame did.
        /// </summary>
        internal int debugDataFrame => m_DebugDataFrame;

        /// <summary>
        /// Get the exposure texture of the current frame.
        /// </summary>
        /// <returns>RTHandle of the current exposure texture.</returns>
        internal RTHandle GetCurrentTexture()
        {
            return GetCurrentFrameRT(m_TextureIds[m_CurrentIndex]);
        }

        /// <summary>
        /// Get the exposure texture of the previous frame, or the current one until a previous frame exists.
        /// </summary>
        /// <returns>RTHandle of the previous exposure texture.</returns>
        internal RTHandle GetPreviousTexture()
        {
            return hasPreviousFrame ? GetCurrentFrameRT(m_TextureIds[GetPreviousIndex()]) : GetCurrentTexture();
        }

        /// <summary>
        /// Get the texture with the exposure that the color has now: the next texture once the frame applied it, else the current one.
        /// </summary>
        /// <returns>RTHandle of the applied exposure texture.</returns>
        internal RTHandle GetAppliedTexture()
        {
            return m_IsNextApplied ? GetNextTexture() : GetCurrentTexture();
        }

        /// <summary>
        /// Get the texture that receives the exposure of the next frame. It becomes the current texture when the next frame starts.
        /// </summary>
        /// <returns>RTHandle of the next exposure texture.</returns>
        internal RTHandle GetNextTexture()
        {
            return GetCurrentFrameRT(m_TextureIds[GetNextIndex()]);
        }

        /// <summary>
        /// Get the texture that the measurement writes its debug data to, allocated on first use.
        /// It holds (current EV100, measured EV100, target EV100, 1), where the target is the measured EV100 minus the
        /// compensation, before adaptation and limits.
        /// </summary>
        /// <returns>RTHandle of the debug data texture.</returns>
        internal RTHandle GetDebugDataTexture()
        {
            var texture = GetCurrentFrameRT(m_DebugDataTextureId);
            if (texture != null)
                return texture;

            var desc = new RenderTextureDescriptor(1, 1, GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormat.None)
            {
                // The compute shader writes the debug data, or the fragment shader renders it where that is not possible.
                enableRandomWrite = SystemInfo.supportsComputeShaders && SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormatUsage.LoadStore),
            };
            // AllocHistoryFrameRT returns the texture of id 0, not of the allocated id, until PR #142458 lands.
            AllocHistoryFrameRT(m_DebugDataTextureId, 1, ref desc, FilterMode.Point, k_DebugDataTextureName);
            return GetCurrentFrameRT(m_DebugDataTextureId);
        }

        /// <summary>
        /// Record that the debug data texture holds the measurement of a frame.
        /// </summary>
        /// <param name="frameIndex">Index of the frame that measured it, typically Time.frameCount.</param>
        internal void MarkDebugDataWritten(int frameIndex)
        {
            m_DebugDataFrame = frameIndex;
        }

        /// <summary>
        /// Record that the next texture now holds a measured exposure.
        /// </summary>
        /// <param name="frameIndex">Index of the frame that measured it, typically Time.frameCount.</param>
        internal void MarkNextAsMeasured(int frameIndex)
        {
            m_IsNextMeasured = true;
            m_LastMeasuredFrame = frameIndex;
        }

        /// <summary>
        /// Record that this frame applied the next exposure to its color, so the rest of the frame renders with it.
        /// </summary>
        internal void MarkNextAsApplied()
        {
            m_IsNextApplied = true;
        }

        /// <summary>
        /// Record that the next texture holds a copy of the current one, so it is measured only when the current one is.
        /// The frame of the last measurement does not change.
        /// </summary>
        internal void MarkNextAsCopyOfCurrent()
        {
            m_IsNextMeasured = m_IsCurrentMeasured;
        }

        /// <summary>
        /// Allocate the textures on first use and rotate them when a new frame starts: the next texture becomes the current
        /// one, and the current one becomes the previous one.
        /// Rotating in step with the other camera histories keeps the previous exposure paired with last frame's color.
        /// </summary>
        /// <param name="isNewFrame">False when the render repeats the current frame, such as the second pass of XR multi-pass.</param>
        internal void Update(bool isNewFrame)
        {
            if (GetCurrentFrameRT(m_TextureIds[0]) == null)
                Allocate();

            if (!isNewFrame)
                return;

            if (m_StartedFrames > 0)
                m_CurrentIndex = GetNextIndex();
            m_StartedFrames = Mathf.Min(m_StartedFrames + 1, 2);

            m_IsCurrentMeasured = m_IsNextMeasured;
            m_IsNextMeasured = false;
            m_IsNextApplied = false;
        }

        void Allocate()
        {
            var desc = new RenderTextureDescriptor(1, 1, GraphicsFormat.R32G32_SFloat, GraphicsFormat.None)
            {
                // Automatic exposure writes the next exposure from a compute shader, or renders it where that is not possible.
                enableRandomWrite = SystemInfo.supportsComputeShaders && SystemInfo.IsFormatSupported(GraphicsFormat.R32G32_SFloat, GraphicsFormatUsage.LoadStore),
            };

            for (int i = 0; i < m_TextureIds.Length; i++)
                AllocHistoryFrameRT(m_TextureIds[i], 1, ref desc, FilterMode.Point, k_TextureNames[i]);

            ResetFrames();
        }

        void ResetFrames()
        {
            m_CurrentIndex = 0;
            m_StartedFrames = 0;
            m_IsCurrentMeasured = false;
            m_IsNextMeasured = false;
            m_IsNextApplied = false;
            m_LastMeasuredFrame = -1;
            m_DebugDataFrame = -1;
        }

        int GetNextIndex()
        {
            return (m_CurrentIndex + 1) % m_TextureIds.Length;
        }

        int GetPreviousIndex()
        {
            return (m_CurrentIndex + m_TextureIds.Length - 1) % m_TextureIds.Length;
        }
    }
}
