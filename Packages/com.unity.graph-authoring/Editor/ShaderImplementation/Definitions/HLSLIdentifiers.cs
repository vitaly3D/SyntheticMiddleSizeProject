using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // A name HLSL accepts: Unity's shader preprocessor only starts identifiers on ASCII letters and underscores, and a keyword or built-in
    // type name can't be used.
    internal static class HLSLIdentifiers
    {
        internal const string kPattern = "[A-Za-z_][A-Za-z0-9_]*";

        static readonly Regex s_identifier = new($"^{kPattern}\\z");

        internal static bool IsIdentifier(string name) => name != null && s_identifier.IsMatch(name);

        internal static bool IsKeyword(string name) => s_keywords.Contains(name);

        static readonly string[] kNumericKeywords =
        {
            "float",
            "half",     // not technically in HLSL spec, but prob should be
            "real",     // Unity thing, but included here
            "int",
            "uint",
            "bool",
            "min10float",
            "min16float",
            "min12int",
            "min16int",
            "min16uint",
            "double"
        };

        static readonly string[] kNumericKeywordSuffixes =
        {
            "",
            "1", "2", "3", "4",
            "1x1", "1x2", "1x3", "1x4",
            "2x1", "2x2", "2x3", "2x4",
            "3x1", "3x2", "3x3", "3x4",
            "4x1", "4x2", "4x3", "4x4"
        };

        static readonly HashSet<string> s_keywords = Build();

        static HashSet<string> Build()
        {
            HashSet<string> keywords = new()
            {
                "AppendStructuredBuffer",
                "asm",
                "asm_fragment",
                "auto",
                "BlendState",
                "break",
                "Buffer",
                "ByteAddressBuffer",
                "case",
                "catch",
                "cbuffer",
                "centroid",
                "char",
                "class",
                "column_major",
                "compile",
                "compile_fragment",
                "CompileShader",
                "const",
                "const_cast",
                "continue",
                "ComputeShader",
                "ConsumeStructuredBuffer",
                "default",
                "delete",
                "DepthStencilState",
                "DepthStencilView",
                "discard",
                "do",
                "double",
                "DomainShader",
                "dynamic_cast",
                "dword",
                "else",
                "enum",
                "explicit",
                "export",
                "extern",
                "false",
                "for",
                "friend",
                "fxgroup",
                "GeometryShader",
                "goto",
                "groupshared",
                "half",
                "Hullshader",
                "if",
                "in",
                "inline",
                "inout",
                "InputPatch",
                "interface",
                "line",
                "lineadj",
                "linear",
                "LineStream",
                "long",
                "matrix",
                "mutable",
                "namespace",
                "new",
                "nointerpolation",
                "noperspective",
                "NULL",
                "operator",
                "out",
                "OutputPatch",
                "packoffset",
                "pass",
                "pixelfragment",
                "PixelShader",
                "point",
                "PointStream",
                "precise",
                "private",
                "protected",
                "public",
                "RasterizerState",
                "reinterpret_cast",
                "RenderTargetView",
                "return",
                "register",
                "row_major",
                "RWBuffer",
                "RWByteAddressBuffer",
                "RWStructuredBuffer",
                "RWTexture1D",
                "RWTexture1DArray",
                "RWTexture2D",
                "RWTexture2DArray",
                "RWTexture3D",
                "sample",
                "sampler",
                "SamplerState",
                "SamplerComparisonState",
                "shared",
                "short",
                "signed",
                "sizeof",
                "snorm",
                "stateblock",
                "stateblock_state",
                "static",
                "static_cast",
                "string",
                "struct",
                "switch",
                "StructuredBuffer",
                "tbuffer",
                "technique",
                "technique10",
                "technique11",
                "template",
                "texture",
                "Texture1D",
                "Texture1DArray",
                "Texture2D",
                "Texture2DArray",
                "Texture2DMS",
                "Texture2DMSArray",
                "Texture3D",
                "TextureCube",
                "TextureCubeArray",
                "this",
                "throw",
                "true",
                "try",
                "typedef",
                "typename",
                "triangle",
                "triangleadj",
                "TriangleStream",
                "uniform",
                "unorm",
                "union",
                "unsigned",
                "using",
                "vector",
                "vertexfragment",
                "VertexShader",
                "virtual",
                "void",
                "volatile",
                "while"
            };
            foreach (var numericKeyword in kNumericKeywords)
                foreach (var suffix in kNumericKeywordSuffixes)
                    keywords.Add(numericKeyword + suffix);
            return keywords;
        }
    }
}
