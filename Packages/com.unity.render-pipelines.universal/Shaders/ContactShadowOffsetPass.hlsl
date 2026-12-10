#ifndef UNIVERSAL_CONTACT_SHADOW_OFFSET_PASS_INCLUDED
#define UNIVERSAL_CONTACT_SHADOW_OFFSET_PASS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareContactShadowOffsetLimits.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/MetallicSpecGloss.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SpecGloss.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/DoubleSided.hlsl"

#if FEATURES_PARALLAXMAP && defined(_ALPHATEST_ON)
#define REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR
#endif

struct Attributes
{
    float4 position     : POSITION;
    float2 texcoord     : TEXCOORD0;
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    float3 normalOS     : NORMAL;
    float4 tangentOS    : TANGENT;
#endif
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float2 uv           : TEXCOORD0;
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    half3 viewDirTS     : TEXCOORD1;
#endif
    float4 positionCS   : SV_POSITION;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

// Transforms the position like DepthOnlyPass.hlsl, so ZTest Equal matches the depth prepass.
Varyings ContactShadowOffsetVertex(Attributes input)
{
    Varyings output = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

    output.uv = TRANSFORM_TEX(input.texcoord, _BaseMap);
    output.positionCS = TransformObjectToHClip(input.position.xyz);

#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR)
    VertexPositionInputs vertexInput = GetVertexPositionInputs(input.position.xyz);
    VertexNormalInputs normalInput = GetVertexNormalInputs(input.normalOS, input.tangentOS);

    half3 viewDirWS = GetWorldSpaceNormalizeViewDir(vertexInput.positionWS);
    half sign = input.tangentOS.w * float(GetOddNegativeScale());
    half4 tangentWS = half4(normalInput.tangentWS.xyz, sign);
    output.viewDirTS = GetViewDirectionTangentSpace(tangentWS, half3(normalInput.normalWS), viewDirWS);
#endif

    return output;
}

float ContactShadowOffsetFragment(
    Varyings input
#if defined(REQUIRES_TANGENT_SPACE_VIEW_DIR_INTERPOLATOR) && FEATURES_BACK_FACE_NORMALS
    , FRONT_FACE_TYPE frontFace : FRONT_FACE_SEMANTIC
#endif
    ) : SV_TARGET
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    // ZTest Equal alone would keep clipped pixels where the surface behind them has the same depth.
    #if defined(_ALPHATEST_ON)
        float2 alphaUV = input.uv;
        #if FEATURES_PARALLAXMAP
            half3 viewDirTS = input.viewDirTS;
            #if FEATURES_BACK_FACE_NORMALS
                // Back faces take the parallax offset of the depth prepass, so the alpha test clips the same pixels.
                if (ShouldUseBackFaceNormal(IS_FRONT_VFACE(frontFace, true, false)))
                    viewDirTS = GetBackFaceViewDirectionTangentSpace(viewDirTS);
            #endif
            ApplyPerPixelDisplacement(viewDirTS, alphaUV);
        #endif
        half albedoAlpha = SampleBaseMap(alphaUV).a;
        half alpha = albedoAlpha * _BaseColor.a;
        if (UseSmoothnessTextureAlbedoChannelA() || UseGlossinessFromBaseAlpha())
            alpha = _BaseColor.a;
        AlphaDiscard(alpha, _Cutoff);
    #endif

    LODFadeCrossFade(input.positionCS);

    float height = SAMPLE_TEXTURE2D(_ContactShadowOffsetMap, sampler_ContactShadowOffsetMap, input.uv).r;
    // The amount is the offset at height 0 or 1, whichever is farther from the center: (height * 2 - 1) * amount at 0.5.
    bool largeScale = _ContactShadowOffsetScaleMode > 0.5;
    float amount = largeScale ? _ContactShadowOffsetLargeAmount : _ContactShadowOffsetSmallAmount;
    // Flip back faces keep the offset sign, like Shader Graph, whose offset output can already read the turned normal.
    float offset = (height - _ContactShadowOffsetCenter) / max(_ContactShadowOffsetCenter, 1.0 - _ContactShadowOffsetCenter) * amount;
    return largeScale ? ClampContactShadowLargeScaleOffset(offset) : ClampContactShadowSmallScaleOffset(offset);
}
#endif
