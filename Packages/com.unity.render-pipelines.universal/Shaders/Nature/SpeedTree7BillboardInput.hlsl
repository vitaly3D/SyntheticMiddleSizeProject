#ifndef UNIVERSAL_SPEEDTREE7BILLBOARD_INPUT_INCLUDED
#define UNIVERSAL_SPEEDTREE7BILLBOARD_INPUT_INCLUDED

#define SPEEDTREE_PI 3.14159265359

#define SPEEDTREE_ALPHATEST
half _Cutoff;

#include "SpeedTree7CommonInput.hlsl"

#if defined(URP_SHADOW_CASTER_SLICE)
#define unity_BillboardNormal _ShadowCasterBillboardNormal.xyz
#define unity_BillboardTangent _ShadowCasterBillboardTangent.xyz
#define unity_BillboardCameraParams _ShadowCasterBillboardCameraParams
#else
CBUFFER_START(UnityBillboardPerCamera)
float3 unity_BillboardNormal;
float3 unity_BillboardTangent;
float4 unity_BillboardCameraParams;
CBUFFER_END
#endif
#define unity_BillboardCameraPosition (unity_BillboardCameraParams.xyz)
#define unity_BillboardCameraXZAngle (unity_BillboardCameraParams.w)

CBUFFER_START(UnityBillboardPerBatch)
float4 unity_BillboardInfo; // x: num of billboard slices; y: 1.0f / (delta angle between slices)
float4 unity_BillboardSize; // x: width; y: height; z: bottom
float4 unity_BillboardImageTexCoords[16];
CBUFFER_END

#define _Surface 0.0 // Speed Trees are always opaque

#endif
