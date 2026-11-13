Shader "Perrinn424/GoodwoodFoliage"
{
    Properties
    {
        _MainTex ("Foliage atlas", 2D) = "white" {}
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        Cull Off
        CGPROGRAM
        #pragma surface surf Lambert alphatest:_Cutoff addshadow
        sampler2D _MainTex;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 foliage = tex2D(_MainTex, IN.uv_MainTex);
            o.Albedo = foliage.rgb * 0.70;
            o.Emission = foliage.rgb * 0.44;
            o.Alpha = foliage.a;
        }
        ENDCG
    }
}
