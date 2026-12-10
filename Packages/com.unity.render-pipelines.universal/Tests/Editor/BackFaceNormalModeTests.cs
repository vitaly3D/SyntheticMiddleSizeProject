using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using static UnityEditor.BaseShaderGUI;

namespace UnityEditor.Rendering.Universal.Tests
{
    [TestFixture("Universal Render Pipeline/Lit")]
    [TestFixture("Universal Render Pipeline/Complex Lit")]
    [TestFixture("Universal Render Pipeline/Simple Lit")]
    [TestFixture("Universal Render Pipeline/Unlit")]
    class BackFaceNormalModeTests
    {
        readonly string m_ShaderName;
        Material m_Material;

        public BackFaceNormalModeTests(string shaderName)
        {
            m_ShaderName = shaderName;
        }

        [SetUp]
        public void SetUp()
        {
            var shader = Shader.Find(m_ShaderName);
            Assert.IsNotNull(shader, m_ShaderName + " is not found");
            m_Material = new Material(shader);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(m_Material);
        }

        [Test]
        public void NewMaterial_DefaultsToNoneWithBackFaceNormalsOff()
        {
            Assert.That(m_Material.GetFloat(Property.BackFaceNormalMode), Is.EqualTo((float)BackFaceNormalMode.None));
            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_MIRROR), Is.False);
            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_FLIP), Is.False);
        }

        [TestCase(RenderFace.Front, BackFaceNormalMode.Mirror, false, false)]
        [TestCase(RenderFace.Front, BackFaceNormalMode.Flip, false, false)]
        [TestCase(RenderFace.Both, BackFaceNormalMode.Mirror, true, false)]
        [TestCase(RenderFace.Both, BackFaceNormalMode.Flip, false, true)]
        [TestCase(RenderFace.Both, BackFaceNormalMode.None, false, false)]
        [TestCase(RenderFace.Back, BackFaceNormalMode.Flip, false, true)]
        public void SetMaterialKeywords_EnablesTheKeywordOfTheModeOnlyWhenBackFacesUseTheirOwnNormal(
            RenderFace renderFace,
            BackFaceNormalMode mode,
            bool expectMirror,
            bool expectFlip)
        {
            m_Material.SetFloat(Property.CullMode, (float)renderFace);
            m_Material.SetFloat(Property.BackFaceNormalMode, (float)mode);

            SetMaterialKeywords(m_Material);

            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_MIRROR), Is.EqualTo(expectMirror));
            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_FLIP), Is.EqualTo(expectFlip));
        }

        [Test]
        public void SetMaterialKeywords_TurnsOffTheKeywordOfThePreviousMode()
        {
            m_Material.SetFloat(Property.CullMode, (float)RenderFace.Both);
            m_Material.SetFloat(Property.BackFaceNormalMode, (float)BackFaceNormalMode.Mirror);
            SetMaterialKeywords(m_Material);

            m_Material.SetFloat(Property.BackFaceNormalMode, (float)BackFaceNormalMode.Flip);
            SetMaterialKeywords(m_Material);

            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_MIRROR), Is.False);
            Assert.That(m_Material.IsKeywordEnabled(ShaderKeywordStrings._BACK_FACE_NORMALS_FLIP), Is.True);
        }
    }
}
