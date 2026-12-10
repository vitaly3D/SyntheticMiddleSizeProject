#ifndef UNIVERSAL_AUTOMATIC_EXPOSURE_METERING_INCLUDED
#define UNIVERSAL_AUTOMATIC_EXPOSURE_METERING_INCLUDED

// Values of ExposureVolume.MeteringMode.
#define METERING_MODE_AVERAGE           0u
#define METERING_MODE_CENTER_WEIGHTED   1u

// Returns the weight of a pixel in the average luminance, for a value of ExposureVolume.MeteringMode.
// Kept apart from the measurement, so the debug views and other ways of measuring the scene can share it.
float WeightSample(uint2 pixel, float2 sourceSize, uint meteringMode)
{
    UNITY_BRANCH
    switch (meteringMode)
    {
        case METERING_MODE_CENTER_WEIGHTED:
        {
            float screenDiagonal = 0.5 * (sourceSize.x + sourceSize.y);
            float2 center = sourceSize * 0.5;
            return 1.0 - saturate(length(center - pixel) / screenDiagonal);
        }
        default:
        {
            // METERING_MODE_AVERAGE
            return 1.0;
        }
    }
}

#endif
