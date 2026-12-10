Shader "Hidden/UnlitTransparentColored" {
    Properties {
        _Color ("Main Color", Color) = (1,1,1,1)
    }

    SubShader {
        Tags {"Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent"}

        ZWrite Off
        Cull Off

        Blend SrcAlpha OneMinusSrcAlpha

        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            // uniforms
            half4 _Color;

            // vertex shader input data
            struct appdata {
              float3 pos : POSITION;
              UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            // vertex-to-fragment interpolators
            struct v2f {
              fixed4 color : COLOR0;
              float4 pos : SV_POSITION;
              UNITY_VERTEX_OUTPUT_STEREO
            };

            // vertex shader
            v2f vert (appdata IN) {
              v2f o;
              UNITY_SETUP_INSTANCE_ID(IN);
              UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
              half4 color = _Color;
              half3 viewDir = 0.0;
              o.color = saturate(color);
              // compute texture coordinates
              // transform position
              o.pos = UnityObjectToClipPos(IN.pos);
              return o;
            }

            // fragment shader
            fixed4 frag (v2f IN) : SV_Target {
              fixed4 col;
              col = IN.color;
              return col;
            }
            ENDCG
        }
    }
}
