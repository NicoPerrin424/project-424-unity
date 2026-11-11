Shader "PERRINN/Rear LED Glow"
{
    Properties
    {
        _Color ("LED Color", Color) = (1, 0, 0, 1)
        _GlowColor ("Glow Color", Color) = (1, 0.08, 0.02, 0.35)
        _GlowRadius ("Glow Radius (m)", Range(0.01, 0.25)) = 0.10
    }
    SubShader
    {
        Tags { "Queue" = "Transparent-10" "RenderType" = "Transparent" "DisableBatching" = "True" }

        Pass
        {
            Name "LED"
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct Varyings
            {
                float4 position : SV_POSITION;
                UNITY_FOG_COORDS(0)
            };

            Varyings vert(float4 vertex : POSITION)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(vertex);
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            fixed4 frag(Varyings input) : SV_Target
            {
                fixed4 color = _Color;
                UNITY_APPLY_FOG(input.fogCoord, color);
                return color;
            }
            ENDCG
        }

        Pass
        {
            Name "GLOW"
            ZWrite Off
            Blend SrcAlpha One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            fixed4 _GlowColor;
            float _GlowRadius;

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 distanceFromEdge : TEXCOORD0;
                float2 halfSize : TEXCOORD1;
                float rearFace : TEXCOORD2;
                UNITY_FOG_COORDS(3)
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                // The LED cubes face rearward along local -Z. Expand that face by
                // the same distance in metres on both the strips and the centre LED.
                float2 scale = float2(length(unity_ObjectToWorld._m00_m10_m20),
                                      length(unity_ObjectToWorld._m01_m11_m21));
                output.halfSize = scale * 0.5;
                float2 expanded = input.vertex.xy * (scale + 2 * _GlowRadius);
                output.distanceFromEdge = expanded;
                input.vertex.xy = expanded / scale;
                input.vertex.z -= 0.0001;
                output.position = UnityObjectToClipPos(input.vertex);
                output.rearFace = -input.normal.z;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            fixed4 frag(Varyings input) : SV_Target
            {
                clip(input.rearFace - 0.5);
                float2 outside = max(abs(input.distanceFromEdge) - input.halfSize, 0);
                float falloff = 1 - smoothstep(0, _GlowRadius, length(outside));
                fixed4 color = fixed4(_GlowColor.rgb, _GlowColor.a * falloff * falloff);
                UNITY_APPLY_FOG_COLOR(input.fogCoord, color, fixed4(0, 0, 0, 0));
                return color;
            }
            ENDCG
        }
    }
    Fallback "Unlit/Color"
}
