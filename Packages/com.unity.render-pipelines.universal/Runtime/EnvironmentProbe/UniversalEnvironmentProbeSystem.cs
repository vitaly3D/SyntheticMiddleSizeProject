#if DYNAMIC_AMBIENT_PROBE
using System;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

namespace UnityEngine.Rendering.Universal
{
    internal class UniversalEnvironmentProbeSystem : IDisposable
    {
        private const int k_DefaultCaptureResolution = 32;
        private const int k_CaptureResolutionRequestLifetimeFrames = 2;
        private const int k_PackedSHBufferSize = 7 * 4 * sizeof(float);
        private static readonly int s_UrpAmbientProbeId = Shader.PropertyToID("urp_AmbientProbe");

        private readonly CubemapRender _capture;
        private readonly DynamicAmbientProbe _probe;
        private int _lastConvolvedHash = Int32.MaxValue;
        private float _lastConvolvedIntensityMultiplier;
        private SphericalHarmonicsL2 _lastCustomProbe;
        private bool _customProbeUploaded;
        private SphericalHarmonicsL2 _latestCPUProbe;
        private bool _hasCPUProbe;
        private SphericalHarmonicsL2 _finalProbeWithIntensity;
        private bool _hasRenderSettingsProbe;
        private Scene _renderSettingsProbeScene;
        private bool _completeReadbackNow;
        private int _requestedCaptureResolution;
        private int _captureResolutionRequestFrame = -k_CaptureResolutionRequestLifetimeFrames - 1;

        public bool CompletesReadbackNow => _completeReadbackNow;

        public Texture EnvironmentCubemap => _capture.GetCubemap();
        public int EnvironmentContentHash => _capture.Hash;
        public float EnvironmentIntensityMultiplier { get; private set; } = 1.0f;
        public GraphicsBuffer AmbientProbeBuffer => _probe.PackedSHBuffer;
        public int AmbientProbeVersion => _probe.PackedSHBufferVersion;

        public UniversalEnvironmentProbeSystem(DynamicAmbientProbeResources resources)
        {
            _capture = new CubemapRender(resources.skyBoxMesh, resources.sixFaceSkyBoxMesh, resources.solidColorShader, mipmappedCapture: true, FilterableHDRFormat());
            _probe = new DynamicAmbientProbe(
                resources.convolutionShader,
                resources.packedProbeCopyShader,
                DynamicAmbientProbe.GPUCopySupported(resources.packedProbeCopyShader),
                FilterableHDRFormat());
        }

        static GraphicsFormat FilterableHDRFormat()
        {
            const GraphicsFormatUsage usage = GraphicsFormatUsage.Render | GraphicsFormatUsage.Linear;
            return SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_SFloat, usage)
                ? GraphicsFormat.R32G32B32A32_SFloat
                : GraphicsFormat.R16G16B16A16_SFloat;
        }

        public void RequestCaptureResolution(int resolution)
        {
            if (Time.frameCount - _captureResolutionRequestFrame > k_CaptureResolutionRequestLifetimeFrames)
                _requestedCaptureResolution = 0;
            _requestedCaptureResolution = Math.Max(_requestedCaptureResolution, resolution);
            _captureResolutionRequestFrame = Time.frameCount;
        }

        int CaptureResolution()
        {
            bool requestLive = Time.frameCount - _captureResolutionRequestFrame <= k_CaptureResolutionRequestLifetimeFrames;
            return requestLive ? Math.Max(k_DefaultCaptureResolution, _requestedCaptureResolution) : k_DefaultCaptureResolution;
        }

        public void CompleteReadbackNow()
        {
            _probe.CompleteReadbackNow();
            _completeReadbackNow = false;
        }

        public bool UpdateRenderSettingsAmbientProbe()
        {
            if (_probe.TryConsumeCPUProbe(out SphericalHarmonicsL2 probe))
            {
                _latestCPUProbe = probe;
                _hasCPUProbe = true;
            }
            else if (!_hasCPUProbe || _renderSettingsProbeScene == SceneManager.GetActiveScene() || RenderSettings.ambientProbe == _finalProbeWithIntensity)
            {
                return false;
            }

            RenderSettings.ambientProbe = _latestCPUProbe;
            _finalProbeWithIntensity = RenderSettings.ambientProbe;
            _hasRenderSettingsProbe = true;
            _renderSettingsProbeScene = SceneManager.GetActiveScene();
            return true;
        }

        bool RenderSettingsProbeWasReplaced()
        {
            if (!_hasRenderSettingsProbe || _renderSettingsProbeScene != SceneManager.GetActiveScene()
                || RenderSettings.ambientMode != AmbientMode.Skybox || RenderSettings.skybox == null)
                return false;

            SphericalHarmonicsL2 expected = _latestCPUProbe * Mathf.GammaToLinearSpace(RenderSettings.ambientIntensity);
            SphericalHarmonicsL2 actual = RenderSettings.ambientProbe;
            for (int channel = 0; channel < 3; ++channel)
                for (int coefficient = 0; coefficient < 9; ++coefficient)
                {
                    float e = expected[channel, coefficient];
                    if (Mathf.Abs(e - actual[channel, coefficient]) > 1e-5f + 1e-4f * Mathf.Abs(e))
                        return true;
                }
            return false;
        }

        public void RecordUpdate(CommandBuffer cmd)
        {
            _completeReadbackNow = false;
            if (RenderSettings.ambientMode == AmbientMode.Custom)
            {
                SphericalHarmonicsL2 customProbe = RenderSettings.ambientProbe;
                if (!_customProbeUploaded || _lastCustomProbe != customProbe)
                {
                    _lastCustomProbe = customProbe;
                    _customProbeUploaded = true;
                    _probe.SetPackedSHFromCPUProbe(customProbe);

                    _lastConvolvedHash = Int32.MaxValue;
                }

                _capture.SetMode(CubemapRender.Mode.Color);
                _capture.SetColor(Color.black);
                _capture.Update(cmd, null, CaptureResolution(), out _);
                EnvironmentIntensityMultiplier = 1.0f;
            }
            else
            {
                _customProbeUploaded = false;
                bool replaced = RenderSettingsProbeWasReplaced();
                if (replaced)
                    _capture.Invalidate();

                float intensityMultiplier = ApplyAmbientSceneToCapture();
                _capture.Update(cmd, RenderSettings.sun, CaptureResolution(), out _);

                if (_capture.IsCaptureComplete && (_capture.Hash != _lastConvolvedHash || intensityMultiplier != _lastConvolvedIntensityMultiplier))
                {
                    _lastConvolvedHash = _capture.Hash;
                    _lastConvolvedIntensityMultiplier = intensityMultiplier;
                    EnvironmentIntensityMultiplier = intensityMultiplier;
                    _probe.RecordUpdate(cmd, _capture.GetCubemap(), intensityMultiplier);
                    _hasCPUProbe = false;

                    _completeReadbackNow = !_hasRenderSettingsProbe || _renderSettingsProbeScene != SceneManager.GetActiveScene() || replaced;
                }
            }
        }

        public void BindAmbientProbe(CommandBuffer cmd)
        {
            cmd.SetGlobalConstantBuffer(_probe.PackedSHBuffer, s_UrpAmbientProbeId, 0, k_PackedSHBufferSize);
        }

        float ApplyAmbientSceneToCapture()
        {
            switch (RenderSettings.ambientMode)
            {
                case AmbientMode.Skybox when RenderSettings.skybox == null:
                case AmbientMode.Flat:
                    _capture.SetMode(CubemapRender.Mode.Color);
                    _capture.SetColor(RenderSettings.ambientSkyColor.linear);
                    return 1.0f;

                case AmbientMode.Skybox:
                    _capture.SetMode(CubemapRender.Mode.Material);
                    _capture.SetMaterial(RenderSettings.skybox);
                    return Mathf.GammaToLinearSpace(RenderSettings.ambientIntensity);

                case AmbientMode.Trilight:
                    _capture.SetMode(CubemapRender.Mode.Color);
                    _capture.SetTrilightColors(RenderSettings.ambientSkyColor.linear, RenderSettings.ambientEquatorColor.linear, RenderSettings.ambientGroundColor.linear);
                    return 1.0f;

                default:
                    Debug.Assert(false, $"Unexpected ambient mode {RenderSettings.ambientMode}.");
                    _capture.SetMode(CubemapRender.Mode.Color);
                    _capture.SetColor(Color.black);
                    return 1.0f;
            }
        }

        public void Dispose()
        {
            _capture.Dispose();
            _probe.Dispose();
        }
    }
}
#endif
