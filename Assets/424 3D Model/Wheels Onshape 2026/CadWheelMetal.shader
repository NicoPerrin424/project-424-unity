Shader "PERRINN/CAD Wheel Metal"
{
    Properties
    {
        [HideInInspector] _Opacity ("Overlap opacity", Range(0,1)) = 1
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth write", Float) = 1
        _Color ("Colour", Color) = (0.80, 0.82, 0.84, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0.9
        _Glossiness ("Smoothness", Range(0, 1)) = 0.48
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]
        CGPROGRAM
        // Keep Standard lighting, additional lights, shadows and reflection probes,
        // without Standard's unused texture/normal-map feature permutations.
        #pragma surface surf Standard fullforwardshadows keepalpha finalcolor:FadeColour
        #pragma target 3.0
        #pragma multi_compile_instancing
        fixed4 _Color;
        half _Metallic;
        half _Glossiness;
        struct Input { float3 worldPos; };
        void surf(Input input, inout SurfaceOutputStandard output)
        {
            output.Albedo = _Color.rgb;
            output.Metallic = _Metallic;
            output.Smoothness = _Glossiness;
            output.Alpha = 1;
        }
        half _Opacity;
        void FadeColour(Input IN, SurfaceOutputStandard surface, inout fixed4 colour)
        {
            colour.a *= _Opacity;
        }
        ENDCG
    }
    // The supported Mac/Windows renderers compile this shader directly.
    // Avoid retaining Standard's unused fallback feature variants.
    Fallback Off
}
