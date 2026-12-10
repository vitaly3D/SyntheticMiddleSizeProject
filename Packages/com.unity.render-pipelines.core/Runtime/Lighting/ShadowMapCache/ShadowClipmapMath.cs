using System;

namespace UnityEngine.Rendering
{
    internal static class ShadowClipmapMath
    {
        internal const int k_RegionCullingPlaneCount = 5;
        const float k_EdgeMarginTexels = 1.0f;
        const float k_OriginRoundingPages = 0.5f;
        const int k_MaxSparePagesPerSide = 2;

        public static Matrix4x4 GetLightView(Quaternion rotation)
        {
            Matrix4x4 view = Matrix4x4.Rotate(rotation).transpose;
            view.m20 = -view.m20;
            view.m21 = -view.m21;
            view.m22 = -view.m22;
            view.m23 = -view.m23;
            return view;
        }

        public static Vector3 ToLightSpace(in Matrix4x4 lightView, Vector3 worldPosition)
        {
            Vector3 viewPosition = lightView.MultiplyPoint3x4(worldPosition);
            return new Vector3(viewPosition.x, viewPosition.y, -viewPosition.z);
        }

        public static int GetRequiredPagesPerSide(float sphereDistance, float texelSize, int cascadeResolution, int pageResolution)
        {
            float reachTexels = sphereDistance / texelSize + cascadeResolution * 0.5f + k_EdgeMarginTexels;
            int halfPages = Mathf.CeilToInt(reachTexels / pageResolution + k_OriginRoundingPages);
            return 2 * halfPages;
        }

        public static ShadowClipmapLevelGeometry ComputeLevelGeometry(float texelSize, float sphereDistance, int cascadeResolution, int pageResolution)
        {
            return new ShadowClipmapLevelGeometry
            {
                texelSize = texelSize,
                pageResolution = pageResolution,
                pagesPerSide = GetRequiredPagesPerSide(sphereDistance, texelSize, cascadeResolution, pageResolution),
            };
        }

        public static bool IsGeometryUsable(in ShadowClipmapLevelGeometry geometry, float texelSize, float sphereDistance, int cascadeResolution, int pageResolution)
        {
            if (!geometry.isValid || geometry.pageResolution != pageResolution || geometry.texelSize != texelSize)
                return false;

            int requiredPages = GetRequiredPagesPerSide(sphereDistance, geometry.texelSize, cascadeResolution, pageResolution);
            return geometry.pagesPerSide >= requiredPages && geometry.pagesPerSide <= requiredPages + k_MaxSparePagesPerSide;
        }

        internal const float k_PageDepthReachScale = 4.0f;

        public static RectInt GetBoundsPages(in Matrix4x4 lightView, Bounds worldBounds, in ShadowClipmapLevelGeometry geometry, int marginTexels)
        {
            Vector3 min = worldBounds.min;
            Vector3 max = worldBounds.max;
            var lightMin = new Vector2(float.MaxValue, float.MaxValue);
            var lightMax = new Vector2(float.MinValue, float.MinValue);
            for (int corner = 0; corner < 8; ++corner)
            {
                var point = new Vector3((corner & 1) != 0 ? max.x : min.x, (corner & 2) != 0 ? max.y : min.y, (corner & 4) != 0 ? max.z : min.z);
                Vector3 lightSpace = ToLightSpace(lightView, point);
                lightMin = Vector2.Min(lightMin, new Vector2(lightSpace.x, lightSpace.y));
                lightMax = Vector2.Max(lightMax, new Vector2(lightSpace.x, lightSpace.y));
            }
            float texelSize = geometry.texelSize;
            int xMin = Mathf.FloorToInt(lightMin.x / texelSize) - marginTexels;
            int yMin = Mathf.FloorToInt(lightMin.y / texelSize) - marginTexels;
            int xMax = Mathf.CeilToInt(lightMax.x / texelSize) + marginTexels;
            int yMax = Mathf.CeilToInt(lightMax.y / texelSize) + marginTexels;
            return GetPageRange(new RectInt(xMin, yMin, Mathf.Max(1, xMax - xMin), Mathf.Max(1, yMax - yMin)), geometry.pageResolution);
        }

        public static ShadowClipmapDepthRange GetOwnerDepthRange(float ownerDepth, float reach)
        {
            float halfDepth = reach * k_PageDepthReachScale;
            return new ShadowClipmapDepthRange { near = ownerDepth - halfDepth, far = ownerDepth + halfDepth };
        }

        public static ShadowClipmapDepthRange GetPageDepthRange(in ShadowClipmapDepthRange casterDepthRange, bool castersKnown, in ShadowClipmapDepthRange ownerDepthRange, out bool exact)
        {
            if (!castersKnown)
            {
                exact = false;
                return ownerDepthRange;
            }
            exact = true;
            return casterDepthRange;
        }

        public static ShadowClipmapDepthRange GetWindowDepthRange(float centreDepth, float sphereRadius, float margin)
        {
            return new ShadowClipmapDepthRange { near = centreDepth - sphereRadius - margin, far = centreDepth + sphereRadius + margin };
        }

        public static ShadowClipmapDepthRange GetCasterDepthRange(in Matrix4x4 lightView, Bounds casterBounds, float margin)
        {
            Vector3 min = casterBounds.min;
            Vector3 max = casterBounds.max;
            float near = float.MaxValue;
            float far = float.MinValue;
            for (int corner = 0; corner < 8; ++corner)
            {
                var point = new Vector3((corner & 1) != 0 ? max.x : min.x, (corner & 2) != 0 ? max.y : min.y, (corner & 4) != 0 ? max.z : min.z);
                float depth = ToLightSpace(lightView, point).z;
                near = Mathf.Min(near, depth);
                far = Mathf.Max(far, depth);
            }
            return new ShadowClipmapDepthRange { near = near - margin, far = far + margin };
        }

        public static Vector2 GetDepthRemap(in ShadowClipmapDepthRange pageRange, in ShadowClipmapDepthRange windowRange)
        {
            if (!pageRange.isValid || !windowRange.isValid)
                return new Vector2(0.0f, 1.0f);
            float windowDepth = windowRange.far - windowRange.near;
            return new Vector2((pageRange.far - pageRange.near) / windowDepth, (pageRange.near - windowRange.near) / windowDepth);
        }

        public static int FloorDiv(int value, int divisor)
        {
            int quotient = value / divisor;
            return (value % divisor != 0 && (value < 0) != (divisor < 0)) ? quotient - 1 : quotient;
        }

        public static int Wrap(int value, int size)
        {
            int remainder = value % size;
            return remainder < 0 ? remainder + size : remainder;
        }

        public static Vector2Int GetLevelOrigin(Vector2 positionLightSpace, in ShadowClipmapLevelGeometry geometry)
        {
            float pageWorldSize = geometry.pageWorldSize;
            int halfPages = geometry.pagesPerSide / 2;
            return new Vector2Int(
                Mathf.FloorToInt(positionLightSpace.x / pageWorldSize + 0.5f) - halfPages,
                Mathf.FloorToInt(positionLightSpace.y / pageWorldSize + 0.5f) - halfPages);
        }

        public static RectInt GetLevelTexels(Vector2Int originPage, in ShadowClipmapLevelGeometry geometry)
        {
            int resolution = geometry.resolution;
            return new RectInt(originPage.x * geometry.pageResolution, originPage.y * geometry.pageResolution, resolution, resolution);
        }

        public static RectInt GetWindow(Vector2Int windowCentre, int cascadeResolution)
        {
            int halfResolution = cascadeResolution / 2;
            return new RectInt(windowCentre.x - halfResolution, windowCentre.y - halfResolution, cascadeResolution, cascadeResolution);
        }

        public static Vector2Int GetWindowCentre(in Matrix4x4 lightView, Vector3 sphereCentre, float texelSize)
        {
            double x = lightView.m00 * (double)sphereCentre.x + lightView.m01 * (double)sphereCentre.y + lightView.m02 * (double)sphereCentre.z;
            double y = lightView.m10 * (double)sphereCentre.x + lightView.m11 * (double)sphereCentre.y + lightView.m12 * (double)sphereCentre.z;
            return new Vector2Int((int)Math.Truncate(x / texelSize), (int)Math.Truncate(y / texelSize));
        }

        public static RectInt GetPageRange(RectInt virtualTexels, int pageResolution)
        {
            int xMin = FloorDiv(virtualTexels.xMin, pageResolution);
            int yMin = FloorDiv(virtualTexels.yMin, pageResolution);
            int xMax = FloorDiv(virtualTexels.xMax - 1, pageResolution) + 1;
            int yMax = FloorDiv(virtualTexels.yMax - 1, pageResolution) + 1;
            return new RectInt(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        public static int GetPoolSlotsPerSide(int pages)
        {
            int slotsPerSide = Mathf.CeilToInt(Mathf.Sqrt(pages));
            while (slotsPerSide * slotsPerSide < pages)
                ++slotsPerSide;
            return slotsPerSide;
        }

        public static int GetPageGap(RectInt pages, RectInt window)
        {
            int gapX = Mathf.Max(0, Mathf.Max(window.xMin - (pages.xMax - 1), pages.xMin - (window.xMax - 1)));
            int gapY = Mathf.Max(0, Mathf.Max(window.yMin - (pages.yMax - 1), pages.yMin - (window.yMax - 1)));
            return Mathf.Max(gapX, gapY);
        }

        public static RectInt Expand(RectInt pages, int amount)
        {
            return new RectInt(pages.x - amount, pages.y - amount, pages.width + 2 * amount, pages.height + 2 * amount);
        }

        static int GetShellArea(RectInt window, int distance, int thickness)
        {
            RectInt outer = Expand(window, distance + thickness - 1);
            RectInt inner = Expand(window, distance - 1);
            return outer.width * outer.height - inner.width * inner.height;
        }

        public static int GetShellThickness(RectInt window, int distance, int maxRegionPages, int freePages)
        {
            int thickness = 1;
            while (true)
            {
                int next = thickness + 1;
                RectInt outer = Expand(window, distance + next - 1);
                int stripPages = Mathf.Max(outer.width, outer.height) * next;
                if (stripPages > maxRegionPages || GetShellArea(window, distance, next) > freePages)
                    return thickness;
                thickness = next;
            }
        }

        public static void GetShellStrips(RectInt window, int distance, int thickness, Span<RectInt> strips)
        {
            RectInt outer = Expand(window, distance + thickness - 1);
            RectInt inner = Expand(window, distance - 1);
            strips[0] = new RectInt(outer.xMin, inner.yMax, outer.width, outer.yMax - inner.yMax);
            strips[1] = new RectInt(outer.xMin, outer.yMin, outer.width, inner.yMin - outer.yMin);
            strips[2] = new RectInt(outer.xMin, inner.yMin, inner.xMin - outer.xMin, inner.height);
            strips[3] = new RectInt(inner.xMax, inner.yMin, outer.xMax - inner.xMax, inner.height);
        }

        public static RectInt TruncateToPageCount(RectInt pages, int maxPages)
        {
            if (pages.width * pages.height <= maxPages)
                return pages;
            if (maxPages < pages.width)
                return new RectInt(pages.x, pages.y, maxPages, 1);
            return new RectInt(pages.x, pages.y, pages.width, maxPages / pages.width);
        }

        public static RectInt TruncateTowardWindow(RectInt pages, RectInt window, int maxPages)
        {
            if (pages.width * pages.height <= maxPages)
                return pages;
            bool beside = pages.yMin < window.yMax && pages.yMax > window.yMin;
            if (beside)
            {
                int columns = maxPages / pages.height;
                if (columns > 0)
                    return new RectInt(pages.xMin >= window.xMax ? pages.xMin : pages.xMax - columns, pages.yMin, columns, pages.height);
                int column = pages.xMin >= window.xMax ? pages.xMin : pages.xMax - 1;
                int y = Mathf.Clamp(window.yMin + window.height / 2 - maxPages / 2, pages.yMin, pages.yMax - maxPages);
                return new RectInt(column, y, 1, maxPages);
            }
            int rows = maxPages / pages.width;
            if (rows > 0)
                return new RectInt(pages.xMin, pages.yMin >= window.yMax ? pages.yMin : pages.yMax - rows, pages.width, rows);
            int row = pages.yMin >= window.yMax ? pages.yMin : pages.yMax - 1;
            int x = Mathf.Clamp(window.xMin + window.width / 2 - maxPages / 2, pages.xMin, pages.xMax - maxPages);
            return new RectInt(x, row, maxPages, 1);
        }

        public static Matrix4x4 GetRegionProjection(RectInt virtualTexels, float texelSize, in ShadowClipmapDepthRange depthRange)
        {
            return Matrix4x4.Ortho(
                virtualTexels.xMin * texelSize, virtualTexels.xMax * texelSize,
                virtualTexels.yMin * texelSize, virtualTexels.yMax * texelSize,
                depthRange.near, depthRange.far);
        }

        public static Matrix4x4 GetWorldToShadow(Matrix4x4 projection, in Matrix4x4 view, bool usesReversedZBuffer)
        {
            if (usesReversedZBuffer)
            {
                projection.m20 = -projection.m20;
                projection.m21 = -projection.m21;
                projection.m22 = -projection.m22;
                projection.m23 = -projection.m23;
            }

            Matrix4x4 textureScaleAndBias = Matrix4x4.identity;
            textureScaleAndBias.m00 = 0.5f;
            textureScaleAndBias.m11 = 0.5f;
            textureScaleAndBias.m22 = 0.5f;
            textureScaleAndBias.m03 = 0.5f;
            textureScaleAndBias.m13 = 0.5f;
            textureScaleAndBias.m23 = 0.5f;
            return textureScaleAndBias * (projection * view);
        }

        public static int GetRegionCullingPlanes(Quaternion rotation, RectInt virtualTexels, float texelSize, float far, float margin, Span<Plane> planes)
        {
            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            Vector3 forward = rotation * Vector3.forward;
            float left = virtualTexels.xMin * texelSize - margin;
            float rightEdge = virtualTexels.xMax * texelSize + margin;
            float bottom = virtualTexels.yMin * texelSize - margin;
            float top = virtualTexels.yMax * texelSize + margin;

            planes[0] = new Plane(right, -left);
            planes[1] = new Plane(-right, rightEdge);
            planes[2] = new Plane(up, -bottom);
            planes[3] = new Plane(-up, top);
            planes[4] = new Plane(-forward, far + margin);
            return k_RegionCullingPlaneCount;
        }
    }
}
