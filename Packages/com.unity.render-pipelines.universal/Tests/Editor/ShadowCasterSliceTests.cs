using System.Reflection;
using NUnit.Framework;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace UnityEditor.Rendering.Universal.Tests
{
    class ShadowCasterSliceTests
    {
        const string k_SliceLayoutShader = @"Shader ""Hidden/URPTests/ShadowCasterSliceLayout""
{
    SubShader
    {
        HLSLINCLUDE
        #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
        // Reads every field: the compiled shader only lists the fields it reads.
        float4 vert(float4 positionOS : POSITION) : SV_POSITION
        {
        #if defined(URP_SHADOW_CASTER_SLICE)
            float4x4 matrices = _ShadowCasterViewMatrix + _ShadowCasterInvViewMatrix + _ShadowCasterProjMatrix + _ShadowCasterViewProjMatrix;
            float4 vectors = _ShadowCasterBias + _ShadowCasterLightDirection + _ShadowCasterLightPosition + _ShadowCasterZClip
                + _ShadowCasterCameraPosition + _ShadowCasterOrthoParams + _ShadowCasterBillboardNormal
                + _ShadowCasterBillboardTangent + _ShadowCasterBillboardCameraParams;
            return mul(matrices, positionOS) + vectors;
        #else
            return positionOS;
        #endif
        }
        half4 frag() : SV_Target { return 0; }
        ENDHLSL

        Pass
        {
            Tags { ""LightMode"" = ""ShadowCaster"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
        Pass
        {
            Tags { ""LightMode"" = ""UniversalForward"" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL
        }
    }
}";

        static ShaderData.ConstantBufferInfo FindShadowCasterSlice(ShaderData.Pass pass)
        {
            ShaderData.VariantCompileInfo variant = pass.CompileVariant(ShaderType.Vertex, new string[0],
                ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
            Assert.That(variant.Success, Is.True, "The test shader must compile.");

            ShaderData.ConstantBufferInfo slice = default;
            foreach (ShaderData.ConstantBufferInfo constantBuffer in variant.ConstantBuffers)
            {
                if (constantBuffer.Name == "ShadowCasterSlice")
                    slice = constantBuffer;
            }
            return slice;
        }

        // ShadowCaster passes only: the engine defines UNITY_PASS_SHADOWCASTER from their LightMode tag.
        [Test]
        [UnityPlatform(RuntimePlatform.WindowsEditor)]
        public void ShadowCasterSlice_HasTheLayoutOfShadowCasterSliceVariables_InShadowCasterPassesOnly()
        {
            FieldInfo[] fields = typeof(ShadowCasterSliceVariables).GetFields(BindingFlags.Public | BindingFlags.Instance);

            Shader shader = ShaderUtil.CreateShaderAsset(k_SliceLayoutShader);
            try
            {
                ShaderData.Subshader subshader = ShaderUtil.GetShaderData(shader).GetSerializedSubshader(0);
                ShaderData.ConstantBufferInfo slice = FindShadowCasterSlice(subshader.GetPass(0));
                Assert.That(slice.Size, Is.EqualTo(UnsafeUtility.SizeOf<ShadowCasterSliceVariables>()));
                Assert.That(slice.Fields.Length, Is.EqualTo(fields.Length));

                foreach (FieldInfo field in fields)
                {
                    int constantOffset = -1;
                    foreach (ShaderData.ConstantInfo constant in slice.Fields)
                    {
                        if (constant.Name == field.Name)
                            constantOffset = constant.Index;
                    }
                    Assert.That(constantOffset, Is.EqualTo(UnsafeUtility.GetFieldOffset(field)), field.Name);
                }

                Assert.That(FindShadowCasterSlice(subshader.GetPass(1)).Name, Is.Null, "UniversalForward pass");
            }
            finally
            {
                Object.DestroyImmediate(shader);
            }
        }
    }
}
