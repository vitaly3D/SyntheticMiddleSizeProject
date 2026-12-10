using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering
{
    internal class DynamicAmbientProbe : IDisposable
    {
        private static class ShaderIDs
        {
            public static readonly int _InputCubemap = Shader.PropertyToID("_InputCubemap");
            public static readonly int _InputLod = Shader.PropertyToID("_InputLod");
            public static readonly int _BasisAtlas = Shader.PropertyToID("_BasisAtlas");
            public static readonly int _ProjectedAtlas = Shader.PropertyToID("_ProjectedAtlas");
            public static readonly int _IntensityMultiplier = Shader.PropertyToID("_IntensityMultiplier");
            public static readonly int _ConventionDivisor = Shader.PropertyToID("_ConventionDivisor");
            public static readonly int _PackedTexture = Shader.PropertyToID("_PackedTexture");
            public static readonly int _PackedProbe = Shader.PropertyToID("_PackedProbe");
        }

        internal const int k_BasisFaceSize = 32;
        private const int k_AtlasTileGrid = 8;
        private const int k_AtlasSize = k_BasisFaceSize * k_AtlasTileGrid;
        private const int k_CubemapFaceCount = 6;
        private const int k_SHCoefficientCount = 9;
        private const int k_ProjectPass = 0;
        private const int k_PackPass = 1;
        private const int k_PackedFloat4Count = 7;
        private const int k_ConvolutionOutputFloat4Count = 2 * k_PackedFloat4Count;

        private sealed class PendingReadback
        {
            public readonly Action<AsyncGPUReadbackRequest> Callback;
            public int Generation;

            public PendingReadback(DynamicAmbientProbe owner)
            {
                Callback = request => owner.OnReadback(request, this);
            }
        }

        private readonly Material _convolutionMaterial;
        private readonly Texture2D _basisAtlas;
        private readonly RenderTexture _projectedAtlas;
        private readonly RenderTexture _packedTarget;
        private MaterialPropertyBlock _convolutionProperties;

        private readonly ComputeShader _copyShader;
        private readonly int _copyKernel;
        private readonly GraphicsBuffer _copyOutput;

        private readonly GraphicsBuffer _packedSHBuffer;
        private Vector4[] _packedUpload;
        private SphericalHarmonicsL2 _cpuProbe;
        private bool _cpuProbePending;
        private int _ownershipGeneration;
        private readonly Stack<PendingReadback> _readbackPool = new();
        private bool _disposed;

        public GraphicsBuffer PackedSHBuffer => _packedSHBuffer;
        public int PackedSHBufferVersion { get; private set; }
        private bool CopiesOnGPU => _copyShader != null;

        public DynamicAmbientProbe(Shader convolutionShader, ComputeShader copyShader, bool gpuCopy, GraphicsFormat targetFormat)
        {
            _convolutionMaterial = CoreUtils.CreateEngineMaterial(convolutionShader);
            _basisAtlas = CreateBasisAtlas();

            _projectedAtlas = new RenderTexture(new RenderTextureDescriptor(k_AtlasSize, k_AtlasSize, targetFormat, GraphicsFormat.None)
            {
                useMipMap = true,
                autoGenerateMips = false,
            })
            {
                name = "DynamicAmbientProbeProjectedAtlas",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _projectedAtlas.Create();

            _packedTarget = new RenderTexture(k_PackedFloat4Count, 2, 0, targetFormat)
            {
                name = "DynamicAmbientProbePacked",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _packedTarget.Create();

            if (gpuCopy)
            {
                _copyShader = copyShader;
                _copyKernel = copyShader.FindKernel("CopyPackedProbe");
                _copyOutput = new GraphicsBuffer(GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.CopySource, k_ConvolutionOutputFloat4Count, 4 * sizeof(float));
            }

            _packedSHBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Constant | GraphicsBuffer.Target.CopyDestination, k_ConvolutionOutputFloat4Count, 4 * sizeof(float));
            _packedSHBuffer.SetData(new Vector4[k_ConvolutionOutputFloat4Count]);
        }

        public static bool GPUCopySupported(ComputeShader copyShader)
        {
            return SystemInfo.supportsComputeShaders && copyShader.IsSupported(copyShader.FindKernel("CopyPackedProbe"));
        }

        public void RecordUpdate(CommandBuffer cmd, Texture cubemap, float intensityMultiplier)
        {
            float inputLod = Mathf.Max(0.0f, Mathf.Log((float)cubemap.width / k_BasisFaceSize, 2.0f));
            Debug.Assert(inputLod == 0.0f || cubemap.mipmapCount > Mathf.CeilToInt(inputLod), "Cubemaps larger than the SH basis must carry the mip that matches its size.");

            _convolutionProperties ??= new MaterialPropertyBlock();
            _convolutionProperties.Clear();
            _convolutionProperties.SetTexture(ShaderIDs._InputCubemap, cubemap);
            _convolutionProperties.SetFloat(ShaderIDs._InputLod, inputLod);
            _convolutionProperties.SetTexture(ShaderIDs._BasisAtlas, _basisAtlas);
            cmd.SetRenderTarget(_projectedAtlas, 0);
            CoreUtils.DrawFullScreen(cmd, _convolutionMaterial, _convolutionProperties, k_ProjectPass);
            cmd.GenerateMips(_projectedAtlas);

            _convolutionProperties.Clear();
            _convolutionProperties.SetTexture(ShaderIDs._ProjectedAtlas, _projectedAtlas);
            _convolutionProperties.SetFloat(ShaderIDs._IntensityMultiplier, intensityMultiplier);
            _convolutionProperties.SetFloat(ShaderIDs._ConventionDivisor, SupportedRenderingFeatures.active.divideBakedOutputByPI ? Mathf.PI : 1.0f);
            cmd.SetRenderTarget(_packedTarget);
            CoreUtils.DrawFullScreen(cmd, _convolutionMaterial, _convolutionProperties, k_PackPass);

            if (CopiesOnGPU)
            {
                cmd.SetComputeTextureParam(_copyShader, _copyKernel, ShaderIDs._PackedTexture, _packedTarget);
                cmd.SetComputeBufferParam(_copyShader, _copyKernel, ShaderIDs._PackedProbe, _copyOutput);
                cmd.DispatchCompute(_copyShader, _copyKernel, 1, 1, 1);
                cmd.CopyBuffer(_copyOutput, _packedSHBuffer);
                ++PackedSHBufferVersion;
            }
            cmd.RequestAsyncReadback(_packedTarget, 0, TextureFormat.RGBAFloat, RentReadback().Callback);
        }

        public void CompleteReadbackNow()
        {
            AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(_packedTarget, 0, TextureFormat.RGBAFloat);
            request.WaitForCompletion();
            ApplyReadback(request);
        }

        public void SetPackedSHFromCPUProbe(in SphericalHarmonicsL2 probe)
        {
            _packedUpload ??= new Vector4[k_PackedFloat4Count];
            Pack(probe, _packedUpload);
            _packedSHBuffer.SetData(_packedUpload, 0, 0, k_PackedFloat4Count);
            ++PackedSHBufferVersion;
            ++_ownershipGeneration;
            _cpuProbePending = false;
        }

        public bool TryConsumeCPUProbe(out SphericalHarmonicsL2 probe)
        {
            probe = _cpuProbe;
            if (!_cpuProbePending)
                return false;
            _cpuProbePending = false;
            return true;
        }

        public static void Pack(in SphericalHarmonicsL2 probe, Vector4[] packed)
        {
            var coefficients = new SHCoefficients(probe);
            packed[0] = coefficients.SHAr;
            packed[1] = coefficients.SHAg;
            packed[2] = coefficients.SHAb;
            packed[3] = coefficients.SHBr;
            packed[4] = coefficients.SHBg;
            packed[5] = coefficients.SHBb;
            packed[6] = coefficients.SHC;
        }

        // C# mirror of CUBEMAP_FACE_BASIS_MAPPING / CubemapTexelToDirection in Sampling.hlsl.
        static readonly Vector3[,] s_FaceBasis =
        {
            { new(0, 0, -1), new(0, -1, 0), new(1, 0, 0) },
            { new(0, 0, 1), new(0, -1, 0), new(-1, 0, 0) },
            { new(1, 0, 0), new(0, 0, 1), new(0, 1, 0) },
            { new(1, 0, 0), new(0, 0, -1), new(0, -1, 0) },
            { new(1, 0, 0), new(0, -1, 0), new(0, 0, 1) },
            { new(-1, 0, 0), new(0, -1, 0), new(0, 0, -1) },
        };

        internal static Vector3 CubemapTexelToDirection(float x, float y, int face)
        {
            return (s_FaceBasis[face, 0] * x + s_FaceBasis[face, 1] * y + s_FaceBasis[face, 2]).normalized;
        }

        static double AreaElement(double x, double y)
        {
            return Math.Atan2(x * y, Math.Sqrt(x * x + y * y + 1.0));
        }

        // Exact solid angle of the face texel spanning [x0, x1] x [y0, y1] in [-1, 1] face coordinates.
        internal static double TexelSolidAngle(double x0, double y0, double x1, double y1)
        {
            return AreaElement(x0, y0) - AreaElement(x0, y1) - AreaElement(x1, y0) + AreaElement(x1, y1);
        }

        // Same signed constants as kSHBasisCoef in SphericalHarmonics.hlsl.
        static float SHBasis(int coefficient, Vector3 d)
        {
            const float basis0 = 0.28209479177387814347f;
            const float basis1 = 0.48860251190291992159f;
            const float basis2 = 1.09254843059207907054f;
            const float basis3 = 0.31539156525252000603f;
            const float basis4 = 0.54627421529603953527f;
            return coefficient switch
            {
                0 => basis0,
                1 => -basis1 * d.y,
                2 => basis1 * d.z,
                3 => -basis1 * d.x,
                4 => basis2 * d.x * d.y,
                5 => -basis2 * d.y * d.z,
                6 => basis3 * (3.0f * d.z * d.z - 1.0f),
                7 => -basis2 * d.x * d.z,
                _ => basis4 * (d.x * d.x - d.y * d.y),
            };
        }

        // Each tile holds Y_k(d) * dω * K² for one (coefficient, face). The K² factor keeps the values near 1 for
        // half-precision targets and cancels the 1/K² of the mip reduction, so a reduced tile texel is the
        // coefficient's integral over its face.
        static Texture2D CreateBasisAtlas()
        {
            GraphicsFormat format = SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat, GraphicsFormatUsage.Sample)
                ? GraphicsFormat.R32_SFloat
                : GraphicsFormat.R16_SFloat;
            var atlas = new Texture2D(k_AtlasSize, k_AtlasSize, format, TextureCreationFlags.DontInitializePixels)
            {
                name = "DynamicAmbientProbeBasisAtlas",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };

            var weights = new float[k_AtlasSize * k_AtlasSize];
            const double texelExtent = 2.0 / k_BasisFaceSize;
            for (int face = 0; face < k_CubemapFaceCount; ++face)
            {
                for (int j = 0; j < k_BasisFaceSize; ++j)
                {
                    for (int i = 0; i < k_BasisFaceSize; ++i)
                    {
                        double x0 = i * texelExtent - 1.0;
                        double y0 = j * texelExtent - 1.0;
                        float solidAngle = (float)(TexelSolidAngle(x0, y0, x0 + texelExtent, y0 + texelExtent) * k_BasisFaceSize * k_BasisFaceSize);
                        Vector3 direction = CubemapTexelToDirection((float)(x0 + 0.5 * texelExtent), (float)(y0 + 0.5 * texelExtent), face);
                        for (int coefficient = 0; coefficient < k_SHCoefficientCount; ++coefficient)
                        {
                            int tileIdx = coefficient * k_CubemapFaceCount + face;
                            int x = (tileIdx % k_AtlasTileGrid) * k_BasisFaceSize + i;
                            int y = (tileIdx / k_AtlasTileGrid) * k_BasisFaceSize + j;
                            weights[y * k_AtlasSize + x] = SHBasis(coefficient, direction) * solidAngle;
                        }
                    }
                }
            }

            if (format == GraphicsFormat.R32_SFloat)
            {
                atlas.SetPixelData(weights, 0);
            }
            else
            {
                var halfWeights = new ushort[weights.Length];
                for (int texel = 0; texel < weights.Length; ++texel)
                    halfWeights[texel] = Mathf.FloatToHalf(weights[texel]);
                atlas.SetPixelData(halfWeights, 0);
            }
            atlas.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return atlas;
        }

        PendingReadback RentReadback()
        {
            PendingReadback pending = _readbackPool.Count > 0 ? _readbackPool.Pop() : new PendingReadback(this);
            pending.Generation = _ownershipGeneration;
            return pending;
        }

        void OnReadback(AsyncGPUReadbackRequest request, PendingReadback pending)
        {
            _readbackPool.Push(pending);
            if (_disposed || pending.Generation != _ownershipGeneration)
                return;
            ApplyReadback(request);
        }

        void ApplyReadback(AsyncGPUReadbackRequest request)
        {
            if (request.hasError)
                return;

            NativeArray<Vector4> output = request.GetData<Vector4>();

            for (int channel = 0; channel < 3; ++channel)
            {
                Vector4 a = output[k_PackedFloat4Count + channel];
                Vector4 b = output[k_PackedFloat4Count + 3 + channel];
                float l2z = b.z / 3.0f;
                _cpuProbe[channel, 0] = a.w + l2z;
                _cpuProbe[channel, 1] = a.y;
                _cpuProbe[channel, 2] = a.z;
                _cpuProbe[channel, 3] = a.x;
                _cpuProbe[channel, 4] = b.x;
                _cpuProbe[channel, 5] = b.y;
                _cpuProbe[channel, 6] = l2z;
                _cpuProbe[channel, 7] = b.w;
                _cpuProbe[channel, 8] = output[k_PackedFloat4Count + 6][channel];
            }
            _cpuProbePending = true;

            if (!CopiesOnGPU)
            {
                _packedSHBuffer.SetData(output, 0, 0, k_PackedFloat4Count);
                ++PackedSHBufferVersion;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _copyOutput?.Dispose();
            _packedSHBuffer.Dispose();
            _projectedAtlas.Release();
            CoreUtils.Destroy(_projectedAtlas);
            _packedTarget.Release();
            CoreUtils.Destroy(_packedTarget);
            CoreUtils.Destroy(_basisAtlas);
            CoreUtils.Destroy(_convolutionMaterial);
        }
    }
}
