using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.Rendering.Universal.ShaderGraph;
using UnityEditor.ShaderGraph;

namespace UnityEditor.Rendering.Universal.Tests
{
    [TestFixture(typeof(UniversalLitSubTarget), "ForwardLit", "DepthNormals")]
    [TestFixture(typeof(UniversalUnlitSubTarget), "Unlit", "DepthNormalsOnly")]
    class UniversalTargetBackFaceNormalTests
    {
        // These passes run the graph only to clip alpha.
        static readonly string[] k_AlphaClipPasses = { "DepthOnly", "ShadowCaster", "MotionVectors" };

        static readonly string[] k_BackFaceNormalKeywords = { "_BACK_FACE_NORMALS_MIRROR", "_BACK_FACE_NORMALS_FLIP" };

        readonly Type m_SubTargetType;
        readonly string[] m_PassesThatShadeNormals;

        public UniversalTargetBackFaceNormalTests(Type subTargetType, string forwardPassName, string depthNormalsPassName)
        {
            m_SubTargetType = subTargetType;
            m_PassesThatShadeNormals = new[] { forwardPassName, "GBuffer", depthNormalsPassName };
        }

        UniversalTarget CreateTarget(RenderFace renderFace, bool allowMaterialOverride)
        {
            var target = new UniversalTarget();
            Assert.IsTrue(target.TrySetActiveSubTarget(m_SubTargetType), m_SubTargetType.Name + " is not registered on UniversalTarget");
            target.renderFace = renderFace;
            target.allowMaterialOverride = allowMaterialOverride;
            return target;
        }

        string GenerateShader(RenderFace renderFace, BaseShaderGUI.BackFaceNormalMode normalMode, bool allowMaterialOverride, bool alphaClip = false)
        {
            var target = CreateTarget(renderFace, allowMaterialOverride);
            target.alphaClip = alphaClip;
            ((IBackFaceNormalSubTarget)target.activeSubTarget).backFaceNormalMode = normalMode;
            return GenerateShader(target);
        }

        internal static string GenerateShader(UniversalTarget target)
        {
            var graph = new GraphData();
            graph.AddContexts();
            graph.InitializeOutputs(new Target[] { target }, new[] { BlockFields.SurfaceDescription.BaseColor });
            var generator = new Generator(graph, graph.outputNode, GenerationMode.ForReals, "BackFaceNormalCodeGen");
            return generator.generatedShader;
        }

        internal static int CountDefines(string code, string define)
        {
            return Regex.Matches(code, $@"#define {define}\b").Count;
        }

        static int CountKeywordDeclarations(string code, string keyword)
        {
            return Regex.Matches(code, $@"#pragma shader_feature_local_fragment _ {keyword}\b").Count;
        }

        internal static string GetPassCode(string code, string passName)
        {
            var match = Regex.Match(code, $@"Name ""{passName}"".*?ENDHLSL", RegexOptions.Singleline);
            Assert.IsTrue(match.Success, $"Pass {passName} is not generated");
            return match.Value;
        }

        [Test]
        public void NewGraph_DefaultsToNone()
        {
            var target = CreateTarget(RenderFace.Both, allowMaterialOverride: false);

            var subTarget = (IBackFaceNormalSubTarget)target.activeSubTarget;
            Assert.That(subTarget.backFaceNormalMode, Is.EqualTo(BaseShaderGUI.BackFaceNormalMode.None));
        }

        [TestCase(RenderFace.Both, BaseShaderGUI.BackFaceNormalMode.Mirror, "_BACK_FACE_NORMALS_MIRROR")]
        [TestCase(RenderFace.Back, BaseShaderGUI.BackFaceNormalMode.Flip, "_BACK_FACE_NORMALS_FLIP")]
        public void BackFaceNormal_IsDefinedWithTheCullFaceVaryingOnlyInPassesThatShadeNormals(RenderFace renderFace, BaseShaderGUI.BackFaceNormalMode normalMode, string define)
        {
            string code = GenerateShader(renderFace, normalMode, allowMaterialOverride: false);

            Assert.That(CountDefines(code, define), Is.EqualTo(m_PassesThatShadeNormals.Length));
            foreach (var passName in m_PassesThatShadeNormals)
            {
                string passCode = GetPassCode(code, passName);
                Assert.That(CountDefines(passCode, define), Is.EqualTo(1), passName);
                Assert.That(CountDefines(passCode, "VARYINGS_NEED_CULLFACE"), Is.EqualTo(1), passName);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AlphaClipPasses_TurnBackFacesOnlyWhenAlphaClipIsOn(bool alphaClip)
        {
            string code = GenerateShader(RenderFace.Both, BaseShaderGUI.BackFaceNormalMode.Mirror, allowMaterialOverride: false, alphaClip);

            int expectedCount = alphaClip ? 1 : 0;
            foreach (var passName in k_AlphaClipPasses)
            {
                string passCode = GetPassCode(code, passName);
                Assert.That(CountDefines(passCode, "_BACK_FACE_NORMALS_MIRROR"), Is.EqualTo(expectedCount), passName);
                Assert.That(CountDefines(passCode, "VARYINGS_NEED_CULLFACE"), Is.EqualTo(expectedCount), passName);
            }
        }

        [Test]
        public void MaterialOverride_DeclaresBothKeywordsWithTheCullFaceVaryingInShadingAndAlphaClipPasses()
        {
            string code = GenerateShader(RenderFace.Front, BaseShaderGUI.BackFaceNormalMode.Mirror, allowMaterialOverride: true);

            foreach (var passes in new[] { m_PassesThatShadeNormals, k_AlphaClipPasses })
            {
                foreach (var passName in passes)
                {
                    string passCode = GetPassCode(code, passName);
                    foreach (var keyword in k_BackFaceNormalKeywords)
                    {
                        Assert.That(CountKeywordDeclarations(passCode, keyword), Is.EqualTo(1), passName);
                        Assert.That(CountDefines(passCode, keyword), Is.Zero, passName);
                    }
                    Assert.That(CountDefines(passCode, "VARYINGS_NEED_CULLFACE"), Is.EqualTo(1), passName);
                }
            }
        }

        [TestCase(RenderFace.Front, BaseShaderGUI.BackFaceNormalMode.Mirror)]
        [TestCase(RenderFace.Both, BaseShaderGUI.BackFaceNormalMode.None)]
        public void BackFaceNormal_IsNotDefinedWhenBackFacesKeepTheFrontFaceNormal(RenderFace renderFace, BaseShaderGUI.BackFaceNormalMode normalMode)
        {
            string code = GenerateShader(renderFace, normalMode, allowMaterialOverride: false, alphaClip: true);

            StringAssert.DoesNotContain("_BACK_FACE_NORMALS", code);
            StringAssert.DoesNotContain("#define VARYINGS_NEED_CULLFACE", code);
        }

        [Test]
        public void MaterialOverride_DeclaresBackFaceNormalModeAsAPropertyWithTheGraphValueOnly()
        {
            string code = GenerateShader(RenderFace.Both, BaseShaderGUI.BackFaceNormalMode.Flip, allowMaterialOverride: true);

            StringAssert.DoesNotMatch(@"\b(float|half) _BackFaceNormalMode;", code);
            StringAssert.IsMatch(@"(?m)\b_BackFaceNormalMode\s*\(""[^""]*""\s*,\s*Float\s*\)\s*=\s*2\s*$", code);
        }
    }

    class UniversalUnlitBackFaceNormalTests
    {
        // Without color, the Unlit pass runs the graph only to clip alpha.
        [TestCase(true)]
        [TestCase(false)]
        public void UnlitPassWithoutColor_TurnsBackFacesOnlyWhenAlphaClipIsOn(bool alphaClip)
        {
            var target = new UniversalTarget();
            Assert.IsTrue(target.TrySetActiveSubTarget(typeof(UniversalUnlitSubTarget)), "UniversalUnlitSubTarget is not registered on UniversalTarget");
            target.renderFace = RenderFace.Both;
            target.alphaClip = alphaClip;
            var subTarget = (UniversalUnlitSubTarget)target.activeSubTarget;
            subTarget.writesColor = false;
            subTarget.backFaceNormalMode = BaseShaderGUI.BackFaceNormalMode.Mirror;

            string passCode = UniversalTargetBackFaceNormalTests.GetPassCode(UniversalTargetBackFaceNormalTests.GenerateShader(target), "Unlit");

            int expectedCount = alphaClip ? 1 : 0;
            Assert.That(UniversalTargetBackFaceNormalTests.CountDefines(passCode, "_BACK_FACE_NORMALS_MIRROR"), Is.EqualTo(expectedCount));
            Assert.That(UniversalTargetBackFaceNormalTests.CountDefines(passCode, "VARYINGS_NEED_CULLFACE"), Is.EqualTo(expectedCount));
        }
    }

#if SCREEN_SPACE_CONTACT_SHADOWS
    class UniversalContactShadowOffsetBackFaceNormalTests
    {
        // The graph can compute the offset from the normal, so the pass turns back faces even without alpha clip.
        [TestCase(true)]
        [TestCase(false)]
        public void ContactShadowOffsetPass_TurnsBackFacesWithOrWithoutAlphaClip(bool alphaClip)
        {
            var target = new UniversalTarget();
            Assert.IsTrue(target.TrySetActiveSubTarget(typeof(UniversalLitSubTarget)), "UniversalLitSubTarget is not registered on UniversalTarget");
            target.renderFace = RenderFace.Both;
            target.alphaClip = alphaClip;
            var subTarget = (UniversalLitSubTarget)target.activeSubTarget;
            subTarget.contactShadowOffset = true;
            subTarget.backFaceNormalMode = BaseShaderGUI.BackFaceNormalMode.Mirror;

            string passCode = UniversalTargetBackFaceNormalTests.GetPassCode(UniversalTargetBackFaceNormalTests.GenerateShader(target), "ContactShadowOffset");

            Assert.That(UniversalTargetBackFaceNormalTests.CountDefines(passCode, "_BACK_FACE_NORMALS_MIRROR"), Is.EqualTo(1));
            Assert.That(UniversalTargetBackFaceNormalTests.CountDefines(passCode, "VARYINGS_NEED_CULLFACE"), Is.EqualTo(1));
        }
    }
#endif
}
