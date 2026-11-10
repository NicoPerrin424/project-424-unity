Shader "PERRINN/Paired Car Ghost"
{
    Properties {
        _Color ("Colour", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Metallic ("Metallic", Range(0,1)) = 0
        _MetallicGlossMap ("Metallic map", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = .5
        _GlossMapScale ("Map smoothness", Range(0,1)) = 1
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0,1)) = 1
        _EmissionColor ("Emission", Color) = (0,0,0,0)
        _EmissionMap ("Emission map", 2D) = "white" {}
        _CollisionOpacity ("Non-collidable opacity", Range(0,1)) = .55
    }
    SubShader {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZWrite Off
        CGPROGRAM
        #pragma surface surf Standard alpha:fade
        #pragma target 3.0
        #pragma shader_feature_local _NORMALMAP
        #pragma shader_feature_local _METALLICGLOSSMAP
        #pragma shader_feature_local _EMISSION
        #include "UnityStandardUtils.cginc"
        sampler2D _MainTex, _BumpMap, _MetallicGlossMap, _OcclusionMap, _EmissionMap;
        fixed4 _Color, _EmissionColor;
        half _Metallic, _Glossiness, _GlossMapScale, _BumpScale, _OcclusionStrength, _CollisionOpacity;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o) {
            fixed4 colour = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = colour.rgb; o.Alpha = colour.a * _CollisionOpacity;
            o.Metallic = _Metallic; o.Smoothness = _Glossiness;
            #ifdef _METALLICGLOSSMAP
                fixed4 metal = tex2D(_MetallicGlossMap, IN.uv_MainTex);
                o.Metallic = metal.r; o.Smoothness = metal.a * _GlossMapScale;
            #endif
            #ifdef _NORMALMAP
                o.Normal = UnpackScaleNormal(tex2D(_BumpMap, IN.uv_MainTex), _BumpScale);
            #endif
            o.Occlusion = lerp(1, tex2D(_OcclusionMap, IN.uv_MainTex).g, _OcclusionStrength);
            #ifdef _EMISSION
                o.Emission = tex2D(_EmissionMap, IN.uv_MainTex).rgb * _EmissionColor.rgb;
            #endif
        }
        ENDCG
    }
    Fallback Off
}
