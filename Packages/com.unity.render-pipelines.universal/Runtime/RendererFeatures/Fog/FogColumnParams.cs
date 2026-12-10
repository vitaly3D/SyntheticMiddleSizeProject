#if VOLUMETRIC_FOG

using Unity.Mathematics;

namespace UnityEngine.Rendering.Universal
{
    internal struct FogColumnParams
    {
        public int numColumnsX;
        public int numColumnsY;
        public int numKnots;
        public int numDensitySamples;       // density samples per column, spread over its knot steps
        public float4 viewportSize;         // (w, h, 1/w, 1/h)
        public float2 pixelsPerColumn;      // screen pixels per column
        public float4 encodingParams;       // logarithmic-depth encoding
        public float4 decodingParams;       // logarithmic-depth decoding
        public float farDepth;              // view-space depth where the columns end
        public float4x4 coordToViewDirWS;   // pixel coord -> world-space view direction

        internal FogColumnParams(UniversalCameraData cameraData, float screenFraction, int numKnots, int numDensitySamples, float farDepth)
        {
            int screenWidth = cameraData.cameraTargetDescriptor.width;
            int screenHeight = cameraData.cameraTargetDescriptor.height;
            numColumnsX = math.max(1, (int)math.round(screenWidth * screenFraction));
            numColumnsY = math.max(1, (int)math.round(screenHeight * screenFraction));
            pixelsPerColumn = math.float2((float)screenWidth / numColumnsX, (float)screenHeight / numColumnsY);
            this.farDepth = farDepth;
            this.numKnots = numKnots;
            this.numDensitySamples = math.max(numDensitySamples, numKnots);

            float4x4 projection = cameraData.GetProjectionMatrixNoJitter();
            float nearDepth = cameraData.camera.nearClipPlane;
            float tanHalfVertFoV = 1.0f / projection.c1.y;
            float tanHalfHorzFoV = 1.0f / projection.c0.x;
            viewportSize = math.float4(numColumnsX, numColumnsY, 1.0f / numColumnsX, 1.0f / numColumnsY);

            // Logarithmic depth encoding/decoding parameters, packing the knots toward the camera regardless of their count
            {
                const float c = 0.5f;

                encodingParams.y = 1.0f / math.log2(c * (farDepth - nearDepth) + 1);
                encodingParams.x = math.log2(c) * encodingParams.y;
                encodingParams.z = nearDepth - 1.0f / c;
                encodingParams.w = 0.0f;

                decodingParams.x = 1.0f / c;
                decodingParams.y = math.log2(c * (farDepth - nearDepth) + 1);
                decodingParams.z = nearDepth - 1.0f / c;
                decodingParams.w = 0.0f;
            }

            // Pixel-coord to world-space view-direction matrix
            {
                float m00 = -2.0f * viewportSize.z * tanHalfHorzFoV;
                float m11 = -2.0f * viewportSize.w * tanHalfVertFoV;
                float m20 = (1.0f - projection.c2.x) * tanHalfHorzFoV;
                float m21 = (1.0f - projection.c2.y) * tanHalfVertFoV;

                var viewSpaceRasterTransform = new float4x4(
                    math.float4(m00, 0.0f, 0.0f, 0.0f),
                    math.float4(0.0f, m11, 0.0f, 0.0f),
                    math.float4(m20, m21, -1.0f, 0.0f),
                    math.float4(0.0f, 0.0f, 0.0f, 1.0f));

                float4x4 viewMatrix = cameraData.GetViewMatrix();
                viewMatrix.c3 = math.float4(0, 0, 0, 1);
                viewMatrix = math.mul(float4x4.Scale(1, 1, -1), viewMatrix);
                coordToViewDirWS = math.transpose(math.mul(math.transpose(viewMatrix), viewSpaceRasterTransform));
            }
        }
    }
}

#endif
