#ifndef UNIVERSAL_DOUBLE_SIDED_INCLUDED
#define UNIVERSAL_DOUBLE_SIDED_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"
// Utility functionality for Universal RP materials that has the _BACK_FACE_NORMALS_MIRROR _BACK_FACE_NORMALS_FLIP shader feature.

// FEATURES_BACK_FACE_NORMALS_MIRROR allows the preprocessor to know if the _BACK_FACE_NORMALS_MIRROR might be used.
#if (_BACK_FACE_NORMALS_MIRROR_KEYWORD_DECLARED & KEYWORD_TYPE_FLAG_RUNTIME_BRANCHING)
    #undef FEATURES_BACK_FACE_NORMALS_MIRROR
    #define FEATURES_BACK_FACE_NORMALS_MIRROR 1
#elif !defined(_BACK_FACE_NORMALS_MIRROR_KEYWORD_DECLARED) || (_BACK_FACE_NORMALS_MIRROR_KEYWORD_DECLARED & KEYWORD_TYPE_FLAG_SPECIALIZED_VARIANTS)
    #if DEFINED_NONZERO(_BACK_FACE_NORMALS_MIRROR)
        #undef FEATURES_BACK_FACE_NORMALS_MIRROR
        #define FEATURES_BACK_FACE_NORMALS_MIRROR 1
    #endif
#endif

// FEATURES_BACK_FACE_NORMALS_FLIP allows the preprocessor to know if the _BACK_FACE_NORMALS_FLIP might be used.
#if (_BACK_FACE_NORMALS_FLIP_KEYWORD_DECLARED & KEYWORD_TYPE_FLAG_RUNTIME_BRANCHING)
    #undef FEATURES_BACK_FACE_NORMALS_FLIP
    #define FEATURES_BACK_FACE_NORMALS_FLIP 1
#elif !defined(_BACK_FACE_NORMALS_FLIP_KEYWORD_DECLARED) || (_BACK_FACE_NORMALS_FLIP_KEYWORD_DECLARED & KEYWORD_TYPE_FLAG_SPECIALIZED_VARIANTS)
    #if DEFINED_NONZERO(_BACK_FACE_NORMALS_FLIP)
        #undef FEATURES_BACK_FACE_NORMALS_FLIP
        #define FEATURES_BACK_FACE_NORMALS_FLIP 1
    #endif
#endif

// FEATURES_BACK_FACE_NORMALS allows the preprocessor to know if either back face normal keyword might be used.
#define FEATURES_BACK_FACE_NORMALS (FEATURES_BACK_FACE_NORMALS_MIRROR || FEATURES_BACK_FACE_NORMALS_FLIP)

// Returns true if the _BACK_FACE_NORMALS_MIRROR shader feature is enabled, otherwise false.
bool UseBackFaceNormalsMirror()
{
#if defined(_BACK_FACE_NORMALS_MIRROR_KEYWORD_DECLARED)
    return _BACK_FACE_NORMALS_MIRROR;
#elif DEFINED_NONZERO(_BACK_FACE_NORMALS_MIRROR)
    return true;
#else
    return false;
#endif
}

// Returns true if the _BACK_FACE_NORMALS_FLIP shader feature is enabled, otherwise false.
bool UseBackFaceNormalsFlip()
{
#if defined(_BACK_FACE_NORMALS_FLIP_KEYWORD_DECLARED)
    return _BACK_FACE_NORMALS_FLIP;
#elif DEFINED_NONZERO(_BACK_FACE_NORMALS_FLIP)
    return true;
#else
    return false;
#endif
}

// Returns true if either back face normal shader feature is enabled, otherwise false.
bool UseBackFaceNormals()
{
    return UseBackFaceNormalsMirror() || UseBackFaceNormalsFlip();
}

// Returns true when the pixel is on a back face that the material shades with its own normal.
bool ShouldUseBackFaceNormal(bool isFrontFace)
{
    return UseBackFaceNormals() && !isFrontFace;
}

// Returns the sign of the in-plane tangent axes on a back face: 1 for Mirror and -1 for Flip.
// Mirror keeps normal map bumps raised and Flip turns them into dents.
half GetBackFaceTangentSign()
{
    return UseBackFaceNormalsFlip() ? half(-1.0) : half(1.0);
}

// Returns the tangent-space view direction in the tangent frame of a back face, for parallax mapping.
half3 GetBackFaceViewDirectionTangentSpace(half3 viewDirTS)
{
    return half3(viewDirTS.xy * GetBackFaceTangentSign(), -viewDirTS.z);
}

#endif // UNIVERSAL_DOUBLE_SIDED_INCLUDED
