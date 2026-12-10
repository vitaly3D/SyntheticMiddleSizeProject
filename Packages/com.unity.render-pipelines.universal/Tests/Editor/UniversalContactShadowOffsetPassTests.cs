#if SCREEN_SPACE_CONTACT_SHADOWS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.Rendering.Universal.ShaderGraph;
using UnityEditor.ShaderGraph;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    [TestFixture]
    class UniversalContactShadowOffsetPassTests
    {
        const string k_LightMode = ScreenSpaceContactShadows.k_OffsetPassName;

        static UniversalTarget CreateLitTarget(bool contactShadowOffset, Action<UniversalTarget, UniversalLitSubTarget> configure = null)
        {
            var target = new UniversalTarget();
            Assert.IsTrue(target.TrySetActiveSubTarget(typeof(UniversalLitSubTarget)));
            var subTarget = (UniversalLitSubTarget)target.activeSubTarget;
            subTarget.contactShadowOffset = contactShadowOffset;
            configure?.Invoke(target, subTarget);
            return target;
        }

        static SubShaderDescriptor GetLitSubShader(bool contactShadowOffset, Action<UniversalTarget, UniversalLitSubTarget> configure = null)
        {
            var context = new TargetSetupContext();
            CreateLitTarget(contactShadowOffset, configure).Setup(ref context);
            return context.subShaders[0];
        }

        static PassDescriptor[] GetOffsetPasses(SubShaderDescriptor subShader)
        {
            return subShader.passes.Select(p => p.descriptor).Where(p => p.lightMode == k_LightMode).ToArray();
        }

        static string RenderState(PassDescriptor pass, RenderStateType type)
        {
            return pass.renderStates.SingleOrDefault(s => s.descriptor.type == type)?.descriptor.value;
        }

        [Test]
        public void SubShader_SettingOff_HasNoOffsetPass()
        {
            Assert.IsEmpty(GetOffsetPasses(GetLitSubShader(false)));
        }

        [Test]
        public void SubShader_Transparent_HasNoOffsetPass()
        {
            Assert.IsEmpty(GetOffsetPasses(GetLitSubShader(true, (target, subTarget) => target.surfaceType = SurfaceType.Transparent)));
        }

        [Test]
        public void SubShader_TransparentWithMaterialOverride_HasOffsetPass()
        {
            // Materials can switch the surface type to Opaque.
            Assert.AreEqual(1, GetOffsetPasses(GetLitSubShader(true, (target, subTarget) =>
            {
                target.surfaceType = SurfaceType.Transparent;
                target.allowMaterialOverride = true;
            })).Length);
        }

        [Test]
        public void OffsetPass_RenderState_TestsPrepassDepthWithoutWriting()
        {
            var pass = GetOffsetPasses(GetLitSubShader(true)).Single();
            Assert.AreEqual("ZTest Equal", RenderState(pass, RenderStateType.ZTest));
            Assert.AreEqual("ZWrite Off", RenderState(pass, RenderStateType.ZWrite));
            Assert.IsNull(RenderState(pass, RenderStateType.ColorMask));
            Assert.IsNull(RenderState(pass, RenderStateType.Stencil));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ActiveBlocks_Setting_IncludesOffsetBlockWhenOn(bool contactShadowOffset)
        {
            var target = CreateLitTarget(contactShadowOffset);
            var context = new TargetActiveBlockContext(new List<BlockFieldDescriptor>(), null);
            target.GetActiveBlocks(ref context);

            Assert.AreEqual(contactShadowOffset, context.activeBlocks.Contains(UniversalBlockFields.SurfaceDescription.ContactShadowOffset));
        }
    }
}
#endif
