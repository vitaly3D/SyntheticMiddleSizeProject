#if SCREEN_SPACE_CONTACT_SHADOWS
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UnityEditor.Rendering.Universal.Tests
{
    class ContactShadowsDispatchPlannerTests
    {
        const int k_Size = 256;
        const int k_AxisPosX = 0;
        const int k_AxisNegX = 1;
        const int k_AxisPosY = 2;
        const int k_AxisNegY = 3;

        // Projects a direction (x, y, z) to NDC (x / z, y / z).
        static ContactShadowsDispatchPlanner.Input CreateInput(Vector3 lightDirection)
        {
            var viewProjection = Matrix4x4.zero;
            viewProjection.m00 = 1f;
            viewProjection.m11 = 1f;
            viewProjection.m22 = 1f;
            viewProjection.m32 = 1f;
            return new ContactShadowsDispatchPlanner.Input
            {
                viewProjection = viewProjection,
                lightDirectionTowardLight = lightDirection,
                width = k_Size,
                height = k_Size,
                waveSize = ContactShadowsDispatchPlanner.k_WaveSize,
            };
        }

        static Vector3 DirectionToPixel(float x, float y) => new Vector3(x / k_Size * 2f - 1f, y / k_Size * 2f - 1f, 1f);

        static int[] PlanAxes(ContactShadowsDispatchPlanner.Input input, out ContactShadowsDispatchPlanner.Output output)
        {
            var slices = new ContactShadowsDispatchPlanner.DispatchSlice[ContactShadowsDispatchPlanner.k_MaxDispatches];
            output = ContactShadowsDispatchPlanner.Plan(input, slices);
            return slices.Take(output.dispatchCount).Select(s => s.axis).OrderBy(a => a).ToArray();
        }

        [Test]
        public void Plan_DirectionWithoutLength_IsInvalid()
        {
            var slices = new ContactShadowsDispatchPlanner.DispatchSlice[ContactShadowsDispatchPlanner.k_MaxDispatches];
            var input = new ContactShadowsDispatchPlanner.Input
            {
                viewProjection = Matrix4x4.identity,
                lightDirectionTowardLight = Vector3.zero,
                width = 64,
                height = 64,
                waveSize = ContactShadowsDispatchPlanner.k_WaveSize,
            };

            Assert.IsFalse(ContactShadowsDispatchPlanner.Plan(input, slices).valid);
        }

        [Test]
        public void Plan_OrthographicCamera_KeepsTheLightWithinTheMaxDistance()
        {
            var slices = new ContactShadowsDispatchPlanner.DispatchSlice[ContactShadowsDispatchPlanner.k_MaxDispatches];
            var input = new ContactShadowsDispatchPlanner.Input
            {
                viewProjection = Matrix4x4.Ortho(-0.05f, 0.05f, -0.03f, 0.03f, 0.1f, 100f),
                lightDirectionTowardLight = new Vector3(0.6f, 0.8f, 0f),
                width = 1920,
                height = 1080,
                waveSize = ContactShadowsDispatchPlanner.k_WaveSize,
            };

            var output = ContactShadowsDispatchPlanner.Plan(input, slices);

            Assert.IsTrue(output.valid);
            float distance = new Vector2(output.lightCoordinate.x - input.width * 0.5f, output.lightCoordinate.y - input.height * 0.5f).magnitude;
            Assert.LessOrEqual(distance, ContactShadowsDispatchPlanner.k_MaxLightDistance * 1.001f);
        }

        [Test]
        public void Plan_LightInsideTheScreen_PlansAllFourWedges()
        {
            var axes = PlanAxes(CreateInput(DirectionToPixel(k_Size * 0.5f, k_Size * 0.5f)), out var output);

            Assert.IsTrue(output.valid);
            Assert.AreEqual(new[] { k_AxisPosX, k_AxisNegX, k_AxisPosY, k_AxisNegY }, axes);
            Assert.AreEqual(1f, output.lightCoordinate.w);
        }

        // On the left edge, no column lies left of the light, so the -X wedge is empty. Half a pixel inside, it has one.
        [TestCase(0f, new[] { k_AxisPosX, k_AxisPosY, k_AxisNegY })]
        [TestCase(0.5f, new[] { k_AxisPosX, k_AxisNegX, k_AxisPosY, k_AxisNegY })]
        public void Plan_LightOnTheLeftEdge_DropsTheEmptyWedge(float x, int[] expectedAxes)
        {
            var axes = PlanAxes(CreateInput(DirectionToPixel(x, k_Size * 0.5f)), out var output);

            Assert.IsTrue(output.valid);
            Assert.AreEqual(expectedAxes, axes);
        }

        [TestCase(-64f, k_Size * 0.5f, k_AxisNegX)]
        [TestCase(k_Size + 64f, k_Size * 0.5f, k_AxisPosX)]
        [TestCase(k_Size * 0.5f, -64f, k_AxisNegY)]
        [TestCase(k_Size * 0.5f, k_Size + 64f, k_AxisPosY)]
        public void Plan_LightBeyondAnEdge_DropsTheWedgeOffTheScreen(float x, float y, int droppedAxis)
        {
            var axes = PlanAxes(CreateInput(DirectionToPixel(x, y)), out var output);

            Assert.IsTrue(output.valid);
            Assert.AreEqual(3, axes.Length);
            CollectionAssert.DoesNotContain(axes, droppedAxis);
        }

        [Test]
        public void Plan_LightNearlyParallelToTheViewPlane_KeepsTheLightWithinTheMaxDistance()
        {
            var input = CreateInput(new Vector3(1f, 0f, 1e-9f));
            PlanAxes(input, out var output);

            Assert.IsTrue(output.valid);
            float distance = new Vector2(output.lightCoordinate.x - k_Size * 0.5f, output.lightCoordinate.y - k_Size * 0.5f).magnitude;
            Assert.Greater(distance, k_Size);
            Assert.LessOrEqual(distance, ContactShadowsDispatchPlanner.k_MaxLightDistance * 1.001f);
        }

        [Test]
        public void Plan_LightBehindTheCamera_FlipsTheLightSign()
        {
            var axes = PlanAxes(CreateInput(new Vector3(0f, 0f, -1f)), out var output);

            Assert.IsTrue(output.valid);
            Assert.AreEqual(-1f, output.lightCoordinate.w);
            Assert.AreEqual(new[] { k_AxisPosX, k_AxisNegX, k_AxisPosY, k_AxisNegY }, axes);
        }
    }
}
#endif
