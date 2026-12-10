#ifndef UNIVERSAL_BACK_FACE_NORMAL_INCLUDED
#define UNIVERSAL_BACK_FACE_NORMAL_INCLUDED

// Back-face normal support for the Shader Graph Lit and Unlit passes.
// The sub-targets set the _BACK_FACE_NORMALS_* keywords.

#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/DoubleSided.hlsl"

// Passes without the cullFace varying treat every pixel as front-facing.
bool IsFrontFaceFromVaryings(Varyings input)
{
    bool isFrontFace = true;
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
    isFrontFace = IS_FRONT_VFACE(input.cullFace, true, false);
#endif
    return isFrontFace;
}

// Turns the interpolated front-face data around for a back face that the material shades with its own normal.
void ApplyBackFaceNormal(inout Varyings input)
{
#if defined(VARYINGS_NEED_NORMAL_WS)
    input.normalWS = -input.normalWS;
#endif

#if defined(VARYINGS_NEED_TANGENT_WS)
    // Negating w cancels the negated normal in the rebuilt bitangent, so both in-plane axes take the tangent sign.
    input.tangentWS = float4(input.tangentWS.xyz * GetBackFaceTangentSign(), -input.tangentWS.w);
#endif

#if defined(VARYINGS_NEED_SHADOW_COORD) && USE_VERTEX_SHADOW_COORD_INTERPOLATOR
    #if defined(_SURFACE_TYPE_TRANSPARENT)
        bool isSurfaceTypeTransparent = true;
    #else
        bool isSurfaceTypeTransparent = false;
    #endif
    if (ShadowCoordInterpolatorAvailable())
        input.shadowCoord = TransformWorldToShadowCoord(input.positionWS, isSurfaceTypeTransparent, input.normalWS);
#endif

#if ((SHADERPASS == SHADERPASS_FORWARD) || (SHADERPASS == SHADERPASS_GBUFFER)) && USE_VERTEX_SH_INTERPOLATOR
    if (!LightmapAvailable())
    {
        half3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
    #if defined(USE_APV_PROBE_OCCLUSION)
        input.sh = SampleProbeSHVertex(input.positionWS, input.normalWS, viewDirWS, input.probeOcclusion);
    #else
        input.sh = SampleProbeSHVertex(input.positionWS, input.normalWS, viewDirWS);
    #endif
    }
#endif

#if defined(VARYINGS_NEED_FOG_AND_VERTEX_LIGHT) && defined(_ADDITIONAL_LIGHTS_VERTEX)
    input.fogFactorAndVertexLight.yzw = VertexLighting(input.positionWS, input.normalWS);
#endif
}

// Turns an object- or world-space normal toward the back face, matching the tangent-space Mirror and Flip results.
float3 OrientNormalToBackFace(float3 normalWS, float3 geometricNormalWS)
{
    float3 surfaceNormalWS = normalize(geometricNormalWS);
    float3 oriented = normalWS + 2.0 * surfaceNormalWS * max(0.0, -dot(surfaceNormalWS, normalWS));
    if (UseBackFaceNormalsFlip())
        oriented = reflect(-oriented, surfaceNormalWS);
    return oriented;
}

#endif // UNIVERSAL_BACK_FACE_NORMAL_INCLUDED
