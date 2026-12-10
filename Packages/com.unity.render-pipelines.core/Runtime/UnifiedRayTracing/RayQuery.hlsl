#ifndef _UNIFIEDRAYTRACING_RAYQUERY_HLSL_
#define _UNIFIEDRAYTRACING_RAYQUERY_HLSL_

#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/Bindings.hlsl"

#if defined(UNIFIED_RT_BACKEND_HARDWARE)
#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/Hardware/RayQueryHardware.hlsl"
#elif defined(UNIFIED_RT_BACKEND_COMPUTE)
#include "Packages/com.unity.render-pipelines.core/Runtime/UnifiedRayTracing/Compute/RayQuerySoftware.hlsl"
#endif

#endif  // _UNIFIEDRAYTRACING_RAYQUERY_HLSL_
