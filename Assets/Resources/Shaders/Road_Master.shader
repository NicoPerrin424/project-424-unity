Shader "Custom/Road_Master"
{
    Properties
    {
        [Header(ROAD TEXTURE ARRAYS)]
        [NoScaleOffset] _RoadBaseArray ("Road Base Array", 2DArray) = "" {}
        [NoScaleOffset] _RoadNormalArray ("Road Normal Array", 2DArray) = "" {}
        [NoScaleOffset] _RoadRMAOArray ("Road RMAO Array", 2DArray) = "" {}

        [Header(ROAD TEXTURE SLICE SELECTOR)]
        _MainRoadSlice ("Main Road Slice", Range(0,2)) = 0
        _AccessoryRoadASlice ("Accessory Road A Slice", Range(0,2)) = 1
        _AccessoryRoadBSlice ("Accessory Road B Slice", Range(0,2)) = 2
        _MainRoadTiling ("Main Road Tiling", Float) = 1

        [Header(SECONDARY CRACKS)]
        [NoScaleOffset] _OverlayColorArray ("Crack / Pond / Oil Color Array", 2DArray) = "" {}
        [NoScaleOffset] _OverlayNormalArray ("Crack / Pond / Oil Normal Array", 2DArray) = "" {}
        [NoScaleOffset] _OverlayMaskArray ("Crack / Pond / Oil Mask Array", 2DArray) = "" {}

        _CrackTiling ("Crack Tiling", Float) = 1
        _CrackBlend ("Crack Blend", Range(0,1)) = 1
        _CrackSmoothness ("Crack Smoothness", Range(0,1)) = 0.45
        _CrackNormalStrength ("Crack Normal Strength", Range(0,2)) = 1

        _PondTiling ("Pond Tiling", Float) = 1
        _PondBlend ("Pond Blend", Range(0,1)) = 1
        _PondSmoothness ("Pond Smoothness", Range(0,1)) = 0.95
        _PondMetallic ("Pond Metallic", Range(0,1)) = 0
        _PondNormalStrength ("Pond Normal Strength", Range(0,2)) = 1

        _OilTiling ("Oil Tiling", Float) = 1
        _OilBlend ("Oil Blend", Range(0,1)) = 1
        _OilSmoothness ("Oil Smoothness", Range(0,1)) = 0.9
        _OilMetallic ("Oil Metallic", Range(0,1)) = 0
        _OilNormalStrength ("Oil Normal Strength", Range(0,2)) = 1

        [Header(TERTIARY TYRE MARKS)]
        [NoScaleOffset] _TireMarkTex ("4K Tire Mark Color / Alpha", 2D) = "black" {}
        [NoScaleOffset] _TireMarkMask ("4K Tire Mark Mask", 2D) = "black" {}
        [NoScaleOffset] _TireMarkNormal ("4K Tire Mark Normal", 2D) = "bump" {}

        _DetailUV ("Tire Mark UV Channel (0=UV1, 1=UV2, 2=UV3)", Range(0,2)) = 1
        _TireMarkTiling ("Tire Mark Tiling", Float) = 1
        _TireMarkBlend ("Tire Mark Blend", Range(0,1)) = 1
        _TireMarkSmoothness ("Tire Mark Smoothness", Range(0,1)) = 0.8
        _TireMarkNormalStrength ("Tire Mark Normal Strength", Range(0,2)) = 1

        [Header(GLOBALS)]
        _Tint ("Tint", Color) = (1,1,1,1)
        _NormalStrength ("Road Normal Strength", Range(0,2)) = 1
        _Metallic ("Road Metallic", Range(0,1)) = 0
        _Smoothness ("Smoothness Multiplier", Range(0,1)) = 1
        _AOStrength ("AO Strength", Range(0,1)) = 1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        LOD 300

        CGPROGRAM
        #pragma target 3.5
        #pragma require 2darray
        #pragma surface surf Standard vertex:vert fullforwardshadows

        #include "UnityCG.cginc"

        UNITY_DECLARE_TEX2DARRAY(_RoadBaseArray);
        UNITY_DECLARE_TEX2DARRAY(_RoadNormalArray);
        UNITY_DECLARE_TEX2DARRAY(_RoadRMAOArray);

        UNITY_DECLARE_TEX2DARRAY(_OverlayColorArray);
        UNITY_DECLARE_TEX2DARRAY(_OverlayNormalArray);
        UNITY_DECLARE_TEX2DARRAY(_OverlayMaskArray);

        sampler2D _TireMarkTex;
        sampler2D _TireMarkMask;
        sampler2D _TireMarkNormal;

        float _MainRoadSlice;
        float _AccessoryRoadASlice;
        float _AccessoryRoadBSlice;
        float _MainRoadTiling;
        float _DetailUV;

        fixed4 _Tint;

        half _CrackTiling;
        half _CrackBlend;
        half _CrackSmoothness;
        half _CrackNormalStrength;

        half _PondTiling;
        half _PondBlend;
        half _PondSmoothness;
        half _PondMetallic;
        half _PondNormalStrength;

        half _OilTiling;
        half _OilBlend;
        half _OilSmoothness;
        half _OilMetallic;
        half _OilNormalStrength;

        half _TireMarkTiling;
        half _TireMarkBlend;
        half _TireMarkSmoothness;
        half _TireMarkNormalStrength;

        half _NormalStrength;
        half _Metallic;
        half _Smoothness;
        half _AOStrength;

        struct Input
        {
            float2 roadCoords;
            float2 detailCoords1;
            float2 detailCoords2;
            float2 detailCoords3;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);

            o.roadCoords = v.texcoord.xy;
            o.detailCoords1 = v.texcoord1.xy;
            o.detailCoords2 = v.texcoord2.xy;
            o.detailCoords3 = v.texcoord3.xy;
        }

        half3 ApplyNormalStrength(half3 normal, half strength)
        {
            normal.xy *= strength;
            return normalize(normal);
        }

        int GetRoadArraySlice(int tileX)
        {
            if (tileX == 0)
                return (int)_MainRoadSlice;

            if (tileX == 1)
                return (int)_AccessoryRoadASlice;

            if (tileX == 2)
                return (int)_AccessoryRoadBSlice;

            // Outside 0–2, fall back to the main road slice.
            return (int)_MainRoadSlice;
        }

        float2 GetLocalRoadUV(float2 uv)
        {
            // Clamp U (horizontal), repeat V (vertical).
            float u = saturate(frac(uv.x));
            float v = frac(uv.y);
            return float2(u, v);
        }

        float2 GetTireUV(Input IN)
        {
            if (_DetailUV > 1.5)
                return IN.detailCoords3;

            if (_DetailUV > 0.5)
                return IN.detailCoords2;

            return IN.detailCoords1;
        }

        half4 SampleRoadBase(int slice, float2 uv)
        {
            return UNITY_SAMPLE_TEX2DARRAY(
                _RoadBaseArray,
                float3(uv, slice)
            );
        }

        half3 SampleRoadNormal(int slice, float2 uv)
        {
            half4 packed = UNITY_SAMPLE_TEX2DARRAY(
                _RoadNormalArray,
                float3(uv, slice)
            );

            return UnpackNormal(packed);
        }

        half4 SampleRoadRMAO(int slice, float2 uv)
        {
            return UNITY_SAMPLE_TEX2DARRAY(
                _RoadRMAOArray,
                float3(uv, slice)
            );
        }

        half4 SampleOverlayColor(int overlaySlice, float2 uv)
        {
            return UNITY_SAMPLE_TEX2DARRAY(
                _OverlayColorArray,
                float3(uv, overlaySlice)
            );
        }

        half3 SampleOverlayNormal(int overlaySlice, float2 uv)
        {
            half4 packed = UNITY_SAMPLE_TEX2DARRAY(
                _OverlayNormalArray,
                float3(uv, overlaySlice)
            );

            return UnpackNormal(packed);
        }

        half SampleOverlayMask(int overlaySlice, float2 uv)
        {
            return UNITY_SAMPLE_TEX2DARRAY(
                _OverlayMaskArray,
                float3(uv, overlaySlice)
            ).r;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            int2 tile = (int2)floor(IN.roadCoords);
            int roadSlice = GetRoadArraySlice(tile.x);

            float2 roadUV = GetLocalRoadUV(IN.roadCoords);

            // Apply lengthwise tiling only to the main-road column.
            if (tile.x == 0)
            {
                roadUV.y = frac(roadUV.y * max(_MainRoadTiling, 0.0001));
            }

            half4 roadBase = SampleRoadBase(roadSlice, roadUV);
            half3 roadNormal = SampleRoadNormal(roadSlice, roadUV);
            half4 roadRMAO = SampleRoadRMAO(roadSlice, roadUV);

            half3 albedo = roadBase.rgb * _Tint.rgb;
            half3 normal = ApplyNormalStrength(
                roadNormal,
                _NormalStrength
            );

            half smoothness = roadRMAO.g;
            half occlusion = roadRMAO.b;
            half metallic = _Metallic;

            // Secondary overlays: cracks
            float2 crackUV = IN.roadCoords * _CrackTiling;
            half crackAmount = saturate(
                SampleOverlayMask(0, crackUV) * _CrackBlend
            );

            half3 crackColor = SampleOverlayColor(0, crackUV).rgb;
            half3 crackNormal = SampleOverlayNormal(0, crackUV);

            albedo = lerp(
                albedo,
                crackColor * _Tint.rgb,
                crackAmount
            );

            normal = normalize(lerp(
                normal,
                ApplyNormalStrength(crackNormal, _CrackNormalStrength),
                crackAmount
            ));

            smoothness = lerp(
                smoothness,
                _CrackSmoothness,
                crackAmount
            );

            // Ponds
            float2 pondUV = IN.roadCoords * _PondTiling;
            half pondAmount = saturate(
                SampleOverlayMask(1, pondUV) * _PondBlend
            );

            half3 pondColor = SampleOverlayColor(1, pondUV).rgb;
            half3 pondNormal = SampleOverlayNormal(1, pondUV);

            albedo = lerp(
                albedo,
                pondColor * _Tint.rgb,
                pondAmount
            );

            normal = normalize(lerp(
                normal,
                ApplyNormalStrength(pondNormal, _PondNormalStrength),
                pondAmount
            ));

            smoothness = lerp(
                smoothness,
                _PondSmoothness,
                pondAmount
            );

            metallic = lerp(
                metallic,
                _PondMetallic,
                pondAmount
            );

            // Oil
            float2 oilUV = IN.roadCoords * _OilTiling;
            half oilAmount = saturate(
                SampleOverlayMask(2, oilUV) * _OilBlend
            );

            half3 oilColor = SampleOverlayColor(2, oilUV).rgb;
            half3 oilNormal = SampleOverlayNormal(2, oilUV);

            albedo = lerp(
                albedo,
                oilColor * _Tint.rgb,
                oilAmount
            );

            normal = normalize(lerp(
                normal,
                ApplyNormalStrength(oilNormal, _OilNormalStrength),
                oilAmount
            ));

            smoothness = lerp(
                smoothness,
                _OilSmoothness,
                oilAmount
            );

            metallic = lerp(
                metallic,
                _OilMetallic,
                oilAmount
            );

            // Tire marks
            float2 tireUV = GetTireUV(IN) * _TireMarkTiling;

            half4 tireMark = tex2D(_TireMarkTex, tireUV);
            half tireMask = tex2D(_TireMarkMask, tireUV).r;
            half tireAmount = saturate(
                tireMark.a * tireMask * _TireMarkBlend
            );

            albedo = lerp(
                albedo,
                tireMark.rgb * _Tint.rgb,
                tireAmount
            );

            half3 tireNormal = UnpackNormal(
                tex2D(_TireMarkNormal, tireUV)
            );

            normal = normalize(lerp(
                normal,
                ApplyNormalStrength(
                    tireNormal,
                    _TireMarkNormalStrength
                ),
                tireAmount
            ));

            smoothness = lerp(
                smoothness,
                _TireMarkSmoothness,
                tireAmount
            );

            o.Albedo = albedo;
            o.Normal = normalize(normal);
            o.Metallic = saturate(metallic);
            o.Smoothness = saturate(smoothness * _Smoothness);
            o.Occlusion = lerp(1.0, occlusion, _AOStrength);
            o.Alpha = 1.0;
        }
        ENDCG
    }

    FallBack "Standard"
}