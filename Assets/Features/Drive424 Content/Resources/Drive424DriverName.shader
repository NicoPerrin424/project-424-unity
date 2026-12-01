Shader "PERRINN/Drive 424/Driver name"
{
    Properties { _Opacity ("Overlap opacity", Range(0,1)) = 1
        _MainTex ("Font atlas", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Lighting Off Cull Off ZWrite Off ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            half _Opacity;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 colour : COLOR; };
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; fixed4 colour : COLOR; };
            Output vert(Input value) { Output result; result.position = UnityObjectToClipPos(value.vertex); result.uv = value.uv; result.colour = value.colour; return result; }
            fixed4 frag(Output value) : SV_Target { fixed4 colour = value.colour; colour.a *= tex2D(_MainTex, value.uv).a * _Opacity; return colour; }
            ENDCG
        }
    }
}
