#if SCREEN_SPACE_CONTACT_SHADOWS
namespace UnityEngine.Rendering.Universal
{
    // Splits the screen into up to four wedges around the light, one per march direction. Based on Bend Studio's screen
    // space shadows: https://www.bendstudio.com/blog/inside-bend-screen-space-shadows/
    internal static class ContactShadowsDispatchPlanner
    {
        // Threads per group and pixels per ray segment; matches CONTACT_SHADOWS_WAVE_SIZE in the march shader.
        internal const int k_WaveSize = 64;
        internal const int k_MaxDispatches = 4;
        internal const float k_MaxLightDistance = 1e6f;

        const int k_AxisPosX = 0;
        const int k_AxisNegX = 1;
        const int k_AxisPosY = 2;
        const int k_AxisNegY = 3;

        internal struct Input
        {
            public Matrix4x4 viewProjection;
            public Vector3 lightDirectionTowardLight;
            public int width;
            public int height;
            public int waveSize;
            public bool flipProjectionY;
        }

        internal struct DispatchSlice
        {
            public int axis;
            public int majorStart;
            public Vector3Int groupCount;
        }

        internal struct Output
        {
            public bool valid;
            public Vector4 lightCoordinate;
            public int dispatchCount;
        }

        internal static Output Plan(in Input input, DispatchSlice[] slices)
        {
            Debug.Assert(slices != null && slices.Length >= k_MaxDispatches, "Pass an array of k_MaxDispatches slices.");
            var output = default(Output);
            if (input.width <= 0 || input.height <= 0 || input.waveSize <= 0)
                return output;

            Vector3 direction = input.lightDirectionTowardLight;
            if (direction.sqrMagnitude < 1e-12f)
                return output;

            Matrix4x4 m = input.viewProjection;
            float clipX = m.m00 * direction.x + m.m01 * direction.y + m.m02 * direction.z;
            float clipY = m.m10 * direction.x + m.m11 * direction.y + m.m12 * direction.z;
            float clipZ = m.m20 * direction.x + m.m21 * direction.y + m.m22 * direction.z;
            float clipW = m.m30 * direction.x + m.m31 * direction.y + m.m32 * direction.z;

            // A light parallel to the view plane, or any light for an orthographic camera, projects to infinity, so
            // keep w away from zero, and keep the light within k_MaxLightDistance pixels of the screen center, since
            // float precision leaves pixels unwritten for lights much farther away.
            float offsetX = clipX * 0.5f * input.width;
            float offsetY = clipY * 0.5f * input.height;
            float minW = Mathf.Max(2e-6f * input.waveSize, Mathf.Sqrt(offsetX * offsetX + offsetY * offsetY) / k_MaxLightDistance);
            if (clipW < minW && clipW > -minW)
                clipW = clipW >= 0f ? minW : -minW;
            float lightSign = clipW > 0f ? 1f : -1f;

            float ndcX = clipX / clipW;
            float ndcY = clipY / clipW;
            float ndcZ = clipZ / clipW;
            if (float.IsNaN(ndcX) || float.IsInfinity(ndcX) || float.IsNaN(ndcY) || float.IsInfinity(ndcY)
                || float.IsNaN(ndcZ) || float.IsInfinity(ndcZ))
            {
                return output;
            }

            float lightX = (ndcX * 0.5f + 0.5f) * input.width;
            float lightY = (input.flipProjectionY ? 0.5f - ndcY * 0.5f : ndcY * 0.5f + 0.5f) * input.height;

            output.lightCoordinate = new Vector4(lightX, lightY, ndcZ, lightSign);
            output.dispatchCount = PlanWedges(lightX, lightY, input.width, input.height, input.waveSize, slices);
            output.valid = output.dispatchCount > 0;
            return output;
        }

        static int PlanWedges(float lightX, float lightY, int width, int height, int waveSize, DispatchSlice[] slices)
        {
            int count = 0;
            for (int axis = 0; axis < k_MaxDispatches; ++axis)
            {
                if (TryPlanWedge(axis, lightX, lightY, width, height, waveSize, out var slice))
                    slices[count++] = slice;
            }
            return count;
        }

        static void GetAxisFrame(int axis, float lightX, float lightY, int width, int height,
            out float lightMajor, out float lightMinor, out int majorSize, out int minorSize, out bool positiveMajor)
        {
            bool xMajor = axis == k_AxisPosX || axis == k_AxisNegX;
            lightMajor = xMajor ? lightX : lightY;
            lightMinor = xMajor ? lightY : lightX;
            majorSize = xMajor ? width : height;
            minorSize = xMajor ? height : width;
            positiveMajor = axis == k_AxisPosX || axis == k_AxisPosY;
        }

        static bool TryGetMajorRange(float lightMajor, bool positiveMajor, int majorSize, out int start, out int end)
        {
            if (positiveMajor)
            {
                int lightPixel = (int)System.Math.Floor(lightMajor);
                start = System.Math.Max(1, -lightPixel);
                end = majorSize - 1 - lightPixel;
            }
            else
            {
                int lightPixel = (int)System.Math.Ceiling(lightMajor);
                start = System.Math.Max(1, lightPixel - (majorSize - 1));
                end = lightPixel;
            }
            return end >= start;
        }

        // Same ray range as the kernel computes for a segment, so CPU and GPU agree on group counts.
        static void GetRayRange(float lightMinor, int minorSize, int segmentStart, int segmentEnd, out int firstRay, out int lastRay)
        {
            float start = segmentStart;
            float end = segmentEnd;

            float toMinorStart = 0f - lightMinor;
            float toMinorEnd = minorSize - 1 - lightMinor;
            float minSlope = Mathf.Clamp(toMinorStart < 0f ? toMinorStart / start : toMinorStart / end, -1f, 1f);
            float maxSlope = Mathf.Clamp(toMinorEnd > 0f ? toMinorEnd / start : toMinorEnd / end, -1f, 1f);

            // One extra ray on each side covers the pixels that float rounding of the range leaves out when the light
            // is far off screen.
            firstRay = (int)System.Math.Floor(minSlope * end + lightMinor - 0.5f) - 1;
            lastRay = (int)System.Math.Ceiling(maxSlope * end + lightMinor - 0.5f) + 1;
        }

        static bool TryPlanWedge(int axis, float lightX, float lightY, int width, int height, int waveSize, out DispatchSlice slice)
        {
            slice = default;
            GetAxisFrame(axis, lightX, lightY, width, height,
                out float lightMajor, out float lightMinor, out int majorSize, out int minorSize, out bool positiveMajor);

            if (!TryGetMajorRange(lightMajor, positiveMajor, majorSize, out int majorStart, out int majorEnd))
                return false;

            int segmentCount = (majorEnd - majorStart) / waveSize + 1;

            int maxRayCount = 0;
            for (int i = 0; i < segmentCount; ++i)
            {
                int segmentStart = majorStart + i * waveSize;
                int segmentEnd = segmentStart + waveSize - 1;
                GetRayRange(lightMinor, minorSize, segmentStart, segmentEnd, out int firstRay, out int lastRay);
                int rayCount = lastRay - firstRay + 1;
                if (rayCount > maxRayCount)
                    maxRayCount = rayCount;
            }

            int rayGroupCount = (maxRayCount + waveSize - 1) / waveSize;
            if (rayGroupCount <= 0)
                return false;

            slice.axis = axis;
            slice.majorStart = majorStart;
            slice.groupCount = new Vector3Int(waveSize, rayGroupCount, segmentCount);
            return true;
        }
    }
}
#endif
