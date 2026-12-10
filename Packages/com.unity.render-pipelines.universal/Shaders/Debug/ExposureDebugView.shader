Shader "Hidden/Universal Render Pipeline/Debug/ExposureDebugView"
{
    HLSLINCLUDE
        #pragma target 3.5
        #pragma editor_sync_compilation
        #pragma multi_compile_local_fragment _ HDR_ENCODING

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/HDROutput.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/Shaders/PostProcessing/AutomaticExposureCommon.hlsl"

        #define CHAR_WIDTH 10
        #define LINE_HEIGHT 18
        #define PANEL_PADDING 6
        #define MAX_ROWS 10
        #define MAX_COLUMNS 48
        #define FLOATS_PER_ROW (MAX_COLUMNS / 3)
        #define VECTORS_PER_ROW (FLOATS_PER_ROW / 4)
        #define NUMBER_WIDTH 6

        #define FONT_CHAR_WIDTH 16
        #define FONT_CHAR_HEIGHT 16
        #define FONT_COUNT_X 16
        #define FONT_COUNT_Y 8
        #define FONT_ASCII_START 32

        #define ROW_ALWAYS 0
        #define ROW_IF_ADAPTING 1
        #define ROW_IF_CLAMPED 2
        #define ROW_IF_CONVERGED 3

        TEXTURE2D(_DebugFont);
        TYPED_TEXTURE2D(float2, _ExposureDebugExposure);
        TEXTURE2D(_ExposureDebugData);

        // Three characters per float, 7 bits each. Characters below 32 are digits of the values, see GetValueCharacter.
        float4 _ExposureDebugText[MAX_ROWS * VECTORS_PER_ROW];
        // x: row condition, y: color index.
        float4 _ExposureDebugRows[MAX_ROWS];
        // x: row count, y: 1 when the target is flipped vertically, z: 1 when the exposure texture is bound,
        // w: 1 when the data texture holds this frame's measurement.
        float4 _ExposureDebugParams;
        // xy: viewport size in pixels, zw: top left corner of the panel in pixels from the top left of the viewport.
        float4 _ExposureDebugLayout;
        // x: limit min, y: limit max, z: EV100 difference under which the exposure counts as converged.
        float4 _ExposureDebugLimits;
        // xy: brightness min/max, z: paper white brightness, w: one over paper white brightness.
        float4 _HDROutputLuminanceParams;

        #define RowCount            ((uint)_ExposureDebugParams.x)
        #define IsYFlipped          (_ExposureDebugParams.y > 0.0)
        #define HasExposure         (_ExposureDebugParams.z > 0.0)
        #define HasMeasurement      (_ExposureDebugParams.w > 0.0)
        #define ViewportSize        _ExposureDebugLayout.xy
        #define PanelOrigin         _ExposureDebugLayout.zw
        #define LimitMin            _ExposureDebugLimits.x
        #define LimitMax            _ExposureDebugLimits.y
        #define ConvergedThreshold  _ExposureDebugLimits.z

        struct ExposureState
        {
            float values[3]; // current EV100, measured EV100, target EV100
            bool adapting;
            bool clamped;
        };

        ExposureState LoadExposureState()
        {
            ExposureState state;
            float exposure = HasExposure ? LOAD_TEXTURE2D(_ExposureDebugExposure, int2(0, 0)).x : 1.0;
            float4 data = HasMeasurement ? LOAD_TEXTURE2D(_ExposureDebugData, int2(0, 0)) : float4(0.0, 0.0, 0.0, 0.0);
            state.values[0] = ConvertExposureToEV100(exposure, 1.0);
            state.values[1] = data.y;
            state.values[2] = data.z;
            state.clamped = HasMeasurement && (data.z < LimitMin || data.z > LimitMax);
            state.adapting = HasMeasurement && abs(state.values[0] - clamp(data.z, LimitMin, LimitMax)) > ConvergedThreshold;
            return state;
        }

        bool IsRowVisible(uint row, ExposureState state)
        {
            uint condition = (uint)_ExposureDebugRows[row].x;
            if (condition == ROW_IF_ADAPTING)
                return state.adapting;
            if (condition == ROW_IF_CLAMPED)
                return state.clamped;
            if (condition == ROW_IF_CONVERGED)
                return HasMeasurement && !state.adapting && !state.clamped;
            return true;
        }

        uint GetTextCharacter(uint row, uint column)
        {
            uint floatIndex = column / 3;
            float4 packed = _ExposureDebugText[row * VECTORS_PER_ROW + floatIndex / 4];
            uint value = (uint)packed[floatIndex % 4];
            return (value >> (7 * (column % 3))) & 0x7F;
        }

        // Character of a value printed right-aligned in NUMBER_WIDTH columns with one decimal, such as "  -3.5".
        uint GetNumberCharacter(float value, uint column)
        {
            if (IsNaN(value) || IsInf(value))
                return column == NUMBER_WIDTH - 1 ? '?' : ' ';

            uint tenths = min((uint)round(abs(value) * 10.0), 9999u);
            if (column == NUMBER_WIDTH - 1)
                return '0' + tenths % 10;
            if (column == NUMBER_WIDTH - 2)
                return '.';

            uint integer = tenths / 10;
            uint digitCount = integer >= 100 ? 3 : (integer >= 10 ? 2 : 1);
            uint place = NUMBER_WIDTH - 3 - column;
            if (place < digitCount)
            {
                uint divisor = place == 0 ? 1 : (place == 1 ? 10 : 100);
                return '0' + (integer / divisor) % 10;
            }
            if (place == digitCount && value < 0.0 && tenths > 0)
                return '-';
            return ' ';
        }

        uint GetCharacter(uint row, uint column, ExposureState state)
        {
            uint character = GetTextCharacter(row, column);
            if (character > 0 && character < FONT_ASCII_START)
            {
                uint slot = (character - 1) / NUMBER_WIDTH;
                character = GetNumberCharacter(state.values[min(slot, 2u)], (character - 1) % NUMBER_WIDTH);
            }
            return character;
        }

        float3 GetRowColor(uint row)
        {
            uint colorIndex = (uint)_ExposureDebugRows[row].y;
            if (colorIndex == 1)
                return float3(1.0, 0.75, 0.1);
            if (colorIndex == 2)
                return float3(0.7, 0.7, 0.7);
            return float3(1.0, 1.0, 1.0);
        }

        float SampleFont(uint character, uint2 pixelInCell)
        {
            if (character < FONT_ASCII_START || character > 126 || pixelInCell.x >= FONT_CHAR_WIDTH)
                return 0.0;

            uint index = character - FONT_ASCII_START;
            uint2 fontCell = uint2(index % FONT_COUNT_X, index / FONT_COUNT_X);
            uint2 fontPixel = fontCell * uint2(FONT_CHAR_WIDTH, FONT_CHAR_HEIGHT) + pixelInCell;
            float2 uv = (fontPixel + 0.5) / float2(FONT_CHAR_WIDTH * FONT_COUNT_X, FONT_CHAR_HEIGHT * FONT_COUNT_Y);
            uv.y = 1.0 - uv.y;
            return SAMPLE_TEXTURE2D_LOD(_DebugFont, sampler_PointClamp, uv, 0).r;
        }

        float4 FragReadout(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

            // Pixel in the viewport, from its top left corner.
            float2 uv = input.texcoord;
            if (IsYFlipped)
                uv.y = 1.0 - uv.y;
            float2 pixel = uv * ViewportSize;

            ExposureState state = LoadExposureState();

            uint visibleRows = 0;
            for (uint i = 0; i < MAX_ROWS; i++)
            {
                if (i < RowCount && IsRowVisible(i, state))
                    visibleRows++;
            }

            float2 panelSize = float2(MAX_COLUMNS * CHAR_WIDTH, visibleRows * LINE_HEIGHT) + 2.0 * PANEL_PADDING;
            float2 local = pixel - PanelOrigin;
            if (any(local < 0.0) || any(local >= panelSize))
                discard;

            // Dark enough that the dim rows still read over an image clipped to white.
            float4 color = float4(0.0, 0.0, 0.0, 0.85);
            int2 textPixel = int2(floor(local)) - PANEL_PADDING;
            if (any(textPixel < 0))
                return color;

            uint textLine = textPixel.y / LINE_HEIGHT;
            uint column = textPixel.x / CHAR_WIDTH;
            uint2 pixelInCell = uint2(textPixel.x % CHAR_WIDTH, textPixel.y % LINE_HEIGHT);
            if (textLine >= visibleRows || column >= MAX_COLUMNS || pixelInCell.y >= FONT_CHAR_HEIGHT)
                return color;

            // Find the row drawn on this line, skipping the rows hidden by their condition.
            uint row = 0;
            uint visibleIndex = 0;
            for (uint j = 0; j < MAX_ROWS; j++)
            {
                if (j < RowCount && IsRowVisible(j, state))
                {
                    if (visibleIndex == textLine)
                    {
                        row = j;
                        break;
                    }
                    visibleIndex++;
                }
            }

            // Glyphs are wider than a column, so wide ones such as 'm' spill into the next column.
            float glyph = SampleFont(GetCharacter(row, column, state), pixelInCell);
            if (column > 0)
                glyph = max(glyph, SampleFont(GetCharacter(row, column - 1, state), pixelInCell + uint2(CHAR_WIDTH, 0)));
            color.rgb = lerp(color.rgb, GetRowColor(row), glyph);
            color.a = lerp(color.a, 1.0, glyph);

        #if defined(HDR_ENCODING)
            // The back buffer already holds the encoded HDR output, so the panel is encoded like UI at paper white.
            color.rgb = OETF(ProcessUIForHDR(color.rgb, _HDROutputLuminanceParams.z, _HDROutputLuminanceParams.y), _HDROutputLuminanceParams.y);
        #endif
            return color;
        }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "ExposureReadout"
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
                #pragma vertex Vert
                #pragma fragment FragReadout
            ENDHLSL
        }
    }

    Fallback Off
}
