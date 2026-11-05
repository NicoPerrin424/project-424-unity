Shader "PERRINN/CAD Branding"
{
    Properties
    {
        _MainTex ("Approved artwork", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.45
    }
    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        LOD 200
        CGPROGRAM
        #pragma surface surf Standard alphatest:_Cutoff
        #pragma target 3.0
        sampler2D _MainTex;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 ink = tex2D(_MainTex, IN.uv_MainTex);
            o.Albedo = ink.rgb;
            o.Alpha = ink.a;
            o.Metallic = 0;
            o.Smoothness = 0.45;
        }
        ENDCG
    }
    Fallback "Transparent/Cutout/Diffuse"
}
