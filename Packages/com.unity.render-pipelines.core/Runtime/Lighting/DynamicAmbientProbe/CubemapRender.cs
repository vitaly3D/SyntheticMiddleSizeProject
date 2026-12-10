using System;
using Unity.Mathematics;
using UnityEngine.Experimental.Rendering;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace UnityEngine.Rendering
{
    internal class CubemapRender : IDisposable
    {
        internal enum Mode
        {
            Material,
            Color,
            Texture
        }

        private const int k_CubemapFaceCount = 6;

        private Material _skyboxMaterial;
        private Texture _texture;
        private Shader _hashedShader;
        private int[] _hashedPropertyIds;
        private ShaderPropertyType[] _hashedPropertyTypes;
        private LocalKeyword[] _hashedKeywords;
        private Color[] _faceColors = new Color[k_CubemapFaceCount]
        {
            Color.black,
            Color.black,
            Color.black,
            Color.black,
            Color.black,
            Color.black
        };
        private readonly Mesh _skyboxMesh;
        private readonly Mesh _sixFaceSkyboxMesh;
        private readonly Shader _solidColorShader;
        private readonly bool _mipmappedCapture;
        private readonly GraphicsFormat _format;
        private Material _colorMaterial;
        private MaterialPropertyBlock _colorProperties;
        private MaterialPropertyBlock _skyboxMaterialProperties;
        private RenderTexture _cubemap;
        private int _hash;
        private readonly int?[] _faceContentHashes = new int?[k_CubemapFaceCount];
        private int _nextFaceIdx;
        private int _facesRenderedSincePublish;
        private bool _hasPublished;
        private int _invalidationCount;
        private Mode _mode = Mode.Color;

        private static readonly int[] s_CubeFaceToSkyboxPass = { 2, 3, 4, 5, 0, 1 };
        private static readonly Matrix4x4[] s_CubemapFaceBases = new Matrix4x4[k_CubemapFaceCount]
        {
            new(new float4(0, 0, -1, 0), new float4(0, 1, 0, 0),  new float4(-1, 0, 0, 0), new float4(0, 0, 0, 1)),
            new(new float4(0, 0, 1, 0),  new float4(0, 1, 0, 0),  new float4(1, 0, 0, 0),  new float4(0, 0, 0, 1)),
            new(new float4(1, 0, 0, 0),  new float4(0, 0, -1, 0), new float4(0, -1, 0, 0), new float4(0, 0, 0, 1)),
            new(new float4(1, 0, 0, 0),  new float4(0, 0, 1, 0),  new float4(0, 1, 0, 0),  new float4(0, 0, 0, 1)),
            new(new float4(1, 0, 0, 0),  new float4(0, 1, 0, 0),  new float4(0, 0, -1, 0), new float4(0, 0, 0, 1)),
            new(new float4(-1, 0, 0, 0), new float4(0, 1, 0, 0),  new float4(0, 0, 1, 0),  new float4(0, 0, 0, 1)),
        };

        private const int k_NoMaterialHash = 42;
        private static readonly Vector4 s_NoSunDirection = new(0, 0, -1, 0);

        private static readonly int s_ColorID = Shader.PropertyToID("_Color");
        private static readonly int s_LightColor0ID = Shader.PropertyToID("_LightColor0");
        private static readonly int s_WorldSpaceLightPos0ID = Shader.PropertyToID("_WorldSpaceLightPos0");

        public int Hash => _hash;

        public bool IsCaptureComplete => _mode == Mode.Texture || (_hasPublished && _facesRenderedSincePublish == 0);

        public CubemapRender(Mesh skyboxMesh, Mesh sixFaceSkyboxMesh, Shader solidColorShader, bool mipmappedCapture,
            GraphicsFormat format = GraphicsFormat.R32G32B32A32_SFloat)
        {
            _format = format;
            _skyboxMesh = skyboxMesh;
            _sixFaceSkyboxMesh = sixFaceSkyboxMesh;
            _solidColorShader = solidColorShader;
            _mipmappedCapture = mipmappedCapture;
            _hash = 0;
        }

        public void Dispose()
        {
            ReleaseCubemapIfExists();
            if (_colorMaterial != null)
            {
                CoreUtils.Destroy(_colorMaterial);
                _colorMaterial = null;
            }
        }

        public void SetMaterial(Material mat)
        {
            _skyboxMaterial = mat;
        }

        public void SetTexture(Texture cubemap)
        {
            Debug.Assert(cubemap == null || cubemap.dimension == TextureDimension.Cube);
            _texture = cubemap;
        }

        public void SetColor(Color color)
        {
            for (int faceIndex = 0; faceIndex < k_CubemapFaceCount; faceIndex++)
            {
                _faceColors[faceIndex] = color;
            }
        }

        public void SetTrilightColors(Color sky, Color equator, Color ground)
        {
            _faceColors[(int)CubemapFace.PositiveX] = equator;
            _faceColors[(int)CubemapFace.NegativeX] = equator;
            _faceColors[(int)CubemapFace.PositiveY] = sky;
            _faceColors[(int)CubemapFace.NegativeY] = ground;
            _faceColors[(int)CubemapFace.PositiveZ] = equator;
            _faceColors[(int)CubemapFace.NegativeZ] = equator;
        }

        public void SetMode(Mode mode)
        {
            _mode = mode;
        }

        public bool HasContent() => _mode switch
        {
            Mode.Material => _skyboxMaterial != null,
            Mode.Texture => _texture != null,
            _ => true
        };

        public void Invalidate()
        {
            ++_invalidationCount;
        }

        public void Update(CommandBuffer cmd, Light sun, int resolution, out bool viewAndProjectionMatricesChanged)
        {
            Update(cmd, sun, resolution, k_CubemapFaceCount, out viewAndProjectionMatricesChanged);
        }

        public void Update(CommandBuffer cmd, Light sun, int resolution, int maxFacesPerCall, out bool viewAndProjectionMatricesChanged)
        {
            Debug.Assert(0 < maxFacesPerCall);

            viewAndProjectionMatricesChanged = false;

            if (_mode == Mode.Texture)
            {
                _hash = _texture != null
                    ? HashCode.Combine((int)_mode + 1, _texture.GetEntityId(), _texture.updateCount)
                    : HashCode.Combine((int)_mode + 1);
                return;
            }

            if (_mode == Mode.Material && _skyboxMaterial == null)
            {
                _hash = k_NoMaterialHash;
                ReleaseCubemapIfExists();
                _hasPublished = true;
                return;
            }

            if (_cubemap != null && !_cubemap.IsCreated())
            {
                ++_invalidationCount;
                ForgetFaceContents();
            }

            int contentHash = ComputeContentHash(sun, resolution);
#if UNITY_EDITOR
            // Drawing while the shader compiles async would bake the placeholder shader into the cubemap
            if (!AllFacesHold(contentHash) && RequestCaptureShaderCompilationIfNeeded())
                return;
#endif
            int facesToRender = maxFacesPerCall;
            while (facesToRender > 0 && !AllFacesHold(contentHash))
            {
                int faceIdx = _nextFaceIdx;
                while (_faceContentHashes[faceIdx] == contentHash)
                    faceIdx = (faceIdx + 1) % k_CubemapFaceCount;
                if (_mode == Mode.Color)
                {
                    RenderWithColor(cmd, faceIdx);
                }
                else
                {
                    RenderWithMaterial(cmd, sun, resolution, faceIdx);
                    viewAndProjectionMatricesChanged = true;
                }
                _faceContentHashes[faceIdx] = contentHash;
                _nextFaceIdx = (faceIdx + 1) % k_CubemapFaceCount;
                ++_facesRenderedSincePublish;
                --facesToRender;
            }

            bool sweepComplete = _facesRenderedSincePublish >= k_CubemapFaceCount && AllFacesHoldContent();
            if (_facesRenderedSincePublish > 0 && (sweepComplete || AllFacesHold(contentHash)))
            {
                if (_mipmappedCapture)
                    cmd.GenerateMips(_cubemap);
                _hash = CombineFaceContentHashes();
                _facesRenderedSincePublish = 0;
                _hasPublished = true;
            }
        }

        bool AllFacesHold(int contentHash)
        {
            for (int faceIdx = 0; faceIdx < k_CubemapFaceCount; ++faceIdx)
            {
                if (_faceContentHashes[faceIdx] != contentHash)
                    return false;
            }
            return true;
        }

        bool AllFacesHoldContent()
        {
            for (int faceIdx = 0; faceIdx < k_CubemapFaceCount; ++faceIdx)
            {
                if (!_faceContentHashes[faceIdx].HasValue)
                    return false;
            }
            return true;
        }

        int CombineFaceContentHashes()
        {
            int hash = 0;
            for (int faceIdx = 0; faceIdx < k_CubemapFaceCount; ++faceIdx)
                hash = HashCode.Combine(hash, _faceContentHashes[faceIdx].Value);
            return hash;
        }

        void ForgetFaceContents()
        {
            Array.Clear(_faceContentHashes, 0, k_CubemapFaceCount);
            _facesRenderedSincePublish = 0;
        }

        int ComputeContentHash(Light sun, int resolution)
        {
            int hash = HashCode.Combine((int)_mode + 1, _invalidationCount);
            if (_mode == Mode.Color)
            {
                for (int faceIndex = 0; faceIndex < k_CubemapFaceCount; faceIndex++)
                {
                    hash = HashCode.Combine(hash, _faceColors[faceIndex].r, _faceColors[faceIndex].g, _faceColors[faceIndex].b);
                }
            }
            else
            {
                hash = HashCode.Combine(hash, MaterialContentHash());
                Vector4 sunDirection = SunDirection(sun);
                hash = HashCode.Combine(hash, sunDirection.x, sunDirection.y, sunDirection.z, resolution);
            }
            return hash;
        }

        int MaterialContentHash()
        {
            var shader = _skyboxMaterial.shader;
            if (_hashedShader != shader)
                CacheHashedShaderInputs(shader);

            int hash = shader.GetEntityId().GetHashCode();
            for (int keywordIdx = 0; keywordIdx < _hashedKeywords.Length; ++keywordIdx)
                hash = HashCode.Combine(hash, _skyboxMaterial.IsKeywordEnabled(_hashedKeywords[keywordIdx]));

            for (int propertyIdx = 0; propertyIdx < _hashedPropertyIds.Length; ++propertyIdx)
            {
                int id = _hashedPropertyIds[propertyIdx];
                switch (_hashedPropertyTypes[propertyIdx])
                {
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        hash = HashCode.Combine(hash, _skyboxMaterial.GetFloat(id));
                        break;
                    case ShaderPropertyType.Int:
                        hash = HashCode.Combine(hash, _skyboxMaterial.GetInteger(id));
                        break;
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        hash = HashCode.Combine(hash, _skyboxMaterial.GetVector(id));
                        break;
                    case ShaderPropertyType.Texture:
                        Texture texture = _skyboxMaterial.GetTexture(id);
                        hash = texture != null
                            ? HashCode.Combine(hash, texture.GetEntityId(), texture.updateCount)
                            : HashCode.Combine(hash, 0);
                        hash = HashCode.Combine(hash, _skyboxMaterial.GetTextureScale(id), _skyboxMaterial.GetTextureOffset(id));
                        break;
                }
            }
            return hash;
        }

        void CacheHashedShaderInputs(Shader shader)
        {
            int propertyCount = shader.GetPropertyCount();
            _hashedPropertyIds = new int[propertyCount];
            _hashedPropertyTypes = new ShaderPropertyType[propertyCount];
            for (int propertyIdx = 0; propertyIdx < propertyCount; ++propertyIdx)
            {
                _hashedPropertyIds[propertyIdx] = shader.GetPropertyNameId(propertyIdx);
                _hashedPropertyTypes[propertyIdx] = shader.GetPropertyType(propertyIdx);
            }
            _hashedKeywords = shader.keywordSpace.keywords;
            _hashedShader = shader;
        }

        static Vector4 SunDirection(Light sun)
        {
            return sun != null ? -sun.transform.forward : s_NoSunDirection;
        }

        void ReleaseCubemapIfExists()
        {
            if (_cubemap != null)
            {
                _cubemap.Release();
                CoreUtils.Destroy(_cubemap);
                _cubemap = null;
            }
            ForgetFaceContents();
        }

        public Texture GetCubemap()
        {
            if (_mode == Mode.Texture)
                return _texture != null ? _texture : CoreUtils.blackCubeTexture;
            return _cubemap != null ? _cubemap : CoreUtils.blackCubeTexture;
        }

        private void RenderWithColor(CommandBuffer cmd, int faceIndex)
        {
            EnsureCubemapExistsWithParticularResolution(1);

            // Draw the color rather than ClearRenderTarget it: on some platforms a fast clear
            // collapses a non-{0,1} HDR clear color to ~white, while a fullscreen draw is exact.
            _colorMaterial ??= CoreUtils.CreateEngineMaterial(_solidColorShader);
#if UNITY_EDITOR
            Debug.Assert(ShaderUtil.IsPassCompiled(_colorMaterial, 0) || !ShaderUtil.allowAsyncCompilation, "The solid color shader is expected to be compiled before drawing the environment cubemap.");
#endif
            _colorProperties ??= new MaterialPropertyBlock();

            cmd.SetRenderTarget(new RenderTargetIdentifier(_cubemap, 0, (CubemapFace) faceIndex));
            cmd.SetViewport(new Rect(0, 0, 1, 1));
            _colorProperties.SetVector(s_ColorID, _faceColors[faceIndex]);
            CoreUtils.DrawFullScreen(cmd, _colorMaterial, _colorProperties);
        }

        private void RenderWithMaterial(CommandBuffer cmd, Light sun, int cubemapResolution, int faceIndex)
        {
            EnsureCubemapExistsWithParticularResolution(cubemapResolution);

            _skyboxMaterialProperties ??= new MaterialPropertyBlock();
            _skyboxMaterialProperties.SetVector(s_LightColor0ID, Color.black);
            _skyboxMaterialProperties.SetVector(s_WorldSpaceLightPos0ID, SunDirection(sun));

            var viewMatrix = s_CubemapFaceBases[faceIndex];
            var proj = Matrix4x4.Perspective(90.0f, 1.0f, 0.1f, 10.0f);
            if (IsOpenGLGfxDevice())
                proj.SetColumn(1, -proj.GetColumn(1)); // flip Y axis

            cmd.SetViewProjectionMatrices(viewMatrix, proj);
            cmd.SetRenderTarget(new RenderTargetIdentifier(_cubemap, 0, (CubemapFace) faceIndex));
            cmd.SetViewport(new Rect(0, 0, _cubemap.width, _cubemap.height));
            cmd.ClearRenderTarget(false, true, new Color(0, 0, 0, 1));

            if (_skyboxMaterial.passCount == 6)
            {
                for (int skyboxFaceIdx = 0; skyboxFaceIdx < k_CubemapFaceCount; ++skyboxFaceIdx)
                {
                    int passIndex = s_CubeFaceToSkyboxPass[skyboxFaceIdx];
                    cmd.DrawMesh(_sixFaceSkyboxMesh, Matrix4x4.identity, _skyboxMaterial, passIndex, passIndex, _skyboxMaterialProperties);
                }
            }
            else
            {
                cmd.DrawMesh(_skyboxMesh, Matrix4x4.identity, _skyboxMaterial, 0, 0, _skyboxMaterialProperties);
            }
        }

#if UNITY_EDITOR
        // The editor skips draws while the shader compiles async, so the capture keeps its old hash and retries next frame
        bool RequestCaptureShaderCompilationIfNeeded()
        {
            if (_mode == Mode.Color)
            {
                _colorMaterial ??= CoreUtils.CreateEngineMaterial(_solidColorShader);
                return RequestShaderCompilationIfNeeded(_colorMaterial, 1);
            }
            return RequestShaderCompilationIfNeeded(_skyboxMaterial, _skyboxMaterial.passCount == 6 ? 6 : 1);
        }

        static bool RequestShaderCompilationIfNeeded(Material material, int passCount)
        {
            if (!ShaderUtil.allowAsyncCompilation)
                return false;

            bool compiling = false;
            for (int passIndex = 0; passIndex < passCount; ++passIndex)
            {
                if (ShaderUtil.IsPassCompiled(material, passIndex))
                    continue;

                ShaderUtil.CompilePass(material, passIndex);
                compiling = true;
            }
            return compiling;
        }
#endif

        private void EnsureCubemapExistsWithParticularResolution(int resolution)
        {
            if (_cubemap == null || _cubemap.width != resolution)
            {
                ReleaseCubemapIfExists();
                CreateCubemap(resolution);
            }
        }

        private void CreateCubemap(int width)
        {
            var texture = new RenderTexture(new RenderTextureDescriptor(){
                dimension = TextureDimension.Cube,
                width = width,
                height = width,
                depthBufferBits = 0,
                volumeDepth = 1,
                msaaSamples = 1,
                vrUsage = VRTextureUsage.OneEye,
                graphicsFormat = _format,
                useMipMap = _mipmappedCapture,
                autoGenerateMips = false
            });
            texture.Create();
            texture.name = "EnvironmentCubemap";
            _cubemap = texture;
        }

        private static bool IsOpenGLGfxDevice()
        {
            return SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3 ||
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore;
        }
    }
}
