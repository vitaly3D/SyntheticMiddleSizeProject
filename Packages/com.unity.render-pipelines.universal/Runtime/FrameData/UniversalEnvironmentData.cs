#if DYNAMIC_AMBIENT_PROBE
namespace UnityEngine.Rendering.Universal
{
    internal class UniversalEnvironmentData : ContextItem
    {
        internal UniversalEnvironmentProbeSystem system;

        internal Texture cubemap => system.EnvironmentCubemap;
        internal int contentHash => system.EnvironmentContentHash;
        internal float intensityMultiplier => system.EnvironmentIntensityMultiplier;

        internal GraphicsBuffer ambientProbeBuffer => system.AmbientProbeBuffer;
        internal int ambientProbeVersion => system.AmbientProbeVersion;

        internal void RequestCaptureResolution(int resolution) => system.RequestCaptureResolution(resolution);

        public override void Reset()
        {
            system = null;
        }
    }
}
#endif
