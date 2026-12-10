#ifndef SG_CONTACT_SHADOW_OFFSET_PASS_INCLUDED
#define SG_CONTACT_SHADOW_OFFSET_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareContactShadowOffsetLimits.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/BackFaceNormal.hlsl"

// Uses the same vertex path as the depth passes, so ZTest Equal matches the depth prepass.
PackedVaryings vert(Attributes input)
{
    Varyings output = (Varyings)0;
    output = BuildVaryings(input);
    PackedVaryings packedOutput = (PackedVaryings)0;
    packedOutput = PackVaryings(output);
    return packedOutput;
}

void frag(PackedVaryings packedInput, out float offset : SV_Target0)
{
    Varyings unpacked = UnpackVaryings(packedInput);
    UNITY_SETUP_INSTANCE_ID(unpacked);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(unpacked);

    if (ShouldUseBackFaceNormal(IsFrontFaceFromVaryings(unpacked)))
        ApplyBackFaceNormal(unpacked);

    SurfaceDescription surfaceDescription = BuildSurfaceDescription(unpacked);

    // ZTest Equal alone would keep clipped pixels where the surface behind them has the same depth.
    #if defined(_ALPHATEST_ON)
        clip(surfaceDescription.Alpha - surfaceDescription.AlphaClipThreshold);
    #endif

    LODFadeCrossFade(unpacked.positionCS);

    offset = _ContactShadowOffsetScaleMode > 0.5
        ? ClampContactShadowLargeScaleOffset(surfaceDescription.ContactShadowOffset)
        : ClampContactShadowSmallScaleOffset(surfaceDescription.ContactShadowOffset);
}

#endif
