Shader "PERRINN/CAD Race Glass"
{
    Properties
    {
        [HideInInspector] _Opacity ("Overlap opacity", Range(0,1)) = 1
        _Color ("Transmission tint and surface opacity", Color) = (0.72,0.77,0.78,0.12)
        _SpecColor ("Dielectric reflectance", Color) = (0.035,0.035,0.035,1)
        _Smoothness ("Clean surface smoothness", Range(0,1)) = 0.92
        _WearTex ("Dust / cleaning arcs / hairlines (RGB)", 2D) = "black" {}
        _WearStrength ("Surface wear", Range(0,1)) = 0.6
        _EdgeOpacity ("Additional perimeter opacity", Range(0,0.1)) = 0.035
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200
        // CAD panes are closed solids with an inner and outer skin. Backface
        // culling draws one skin from either side, avoiding double transparency.
        Cull Back
        ZWrite Off
        CGPROGRAM
        #pragma surface surf StandardSpecular alpha:premul keepalpha vertex:vert finalcolor:FadeColour
        #pragma target 3.0

        sampler2D _WearTex;
        fixed4 _Color;
        half _Smoothness, _WearStrength, _EdgeOpacity;

        struct Input
        {
            float2 paneUV;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            // FBX-local metres, shared by both LODs. CAD UVs are per-face and
            // cannot keep wiping arcs continuous across the windscreen.
            float3 p = v.vertex.xyz;
            float side = step(0.30, abs(p.x)) * step(0.84, p.z);
            float2 windscreen = float2(p.x / 0.71 + 0.5, (p.z - 0.177) / 0.71);
            float2 window = float2((p.z - 0.857694) / 0.454707, (p.y - 0.679911) / 0.157089);
            o.paneUV = lerp(windscreen, window, side);
        }

        void surf(Input IN, inout SurfaceOutputStandardSpecular o)
        {
            float2 uv = saturate(IN.paneUV);
            float2 toEdge = min(uv, 1.0 - uv);
            half perimeter = 1.0 - smoothstep(0.035, 0.24, min(toEdge.x, toEdge.y));
            half3 marks = tex2D(_WearTex, uv).rgb;
            half dust = marks.r * perimeter;
            half cleaning = marks.g * lerp(0.12, 1.0, perimeter);
            half hairlines = marks.b * lerp(0.08, 1.0, perimeter);
            half wear = saturate((dust + cleaning + hairlines) * _WearStrength);

            o.Albedo = lerp(_Color.rgb, half3(0.68, 0.67, 0.63), dust * _WearStrength);
            o.Specular = _SpecColor.rgb;
            o.Smoothness = max(0.65, _Smoothness - wear * 0.4);
            o.Occlusion = 1;
            // Premultiplied transparency retains physically lit reflections
            // independently of the almost-clear transmission layer.
            o.Alpha = saturate(_Color.a + perimeter * _EdgeOpacity + wear * 0.35);
        }
        half _Opacity;
        void FadeColour(Input IN, SurfaceOutputStandardSpecular surface, inout fixed4 colour)
        {
            // Scale premultiplied reflections as well as transmission.
            colour *= _Opacity;
        }
        ENDCG
    }
    Fallback Off
}
