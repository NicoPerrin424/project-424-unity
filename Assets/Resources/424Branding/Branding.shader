Shader "PERRINN/CAD Branding"
{
    Properties
    {
        _MainTex ("Approved artwork", 2D) = "white" {}
        _InkColor ("Paint branding ink", Color) = (0,0,0,1)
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
        fixed4 _InkColor;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 ink = tex2D(_MainTex, IN.uv_MainTex);
            // Recolour black artwork on painted panels; keep authored white rear marks and coloured accents.
            fixed spread = max(ink.r, max(ink.g, ink.b)) - min(ink.r, min(ink.g, ink.b));
            fixed whiteInk = step(0.5, min(ink.r, min(ink.g, ink.b)));
            o.Albedo = lerp(_InkColor.rgb, ink.rgb, max(whiteInk, step(0.1, spread)));
            o.Alpha = ink.a;
            o.Metallic = 0;
            o.Smoothness = 0.45;
        }
        ENDCG
    }
    Fallback "Transparent/Cutout/Diffuse"
}
