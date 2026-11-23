Shader "PERRINN/Machined Wheel Steel"
{
 Properties {
  _Color("Steel tint",Color)=(.3,.31,.32,1)
  _Metallic("Metallic",Range(0,1))=.9
  _Glossiness("Smoothness",Range(0,1))=.5
  _Machining("Machining relief",Range(0,1))=.08
  _Pitch("Tool marks per metre",Float)=1600
 }
 SubShader {
  Tags {"RenderType"="Opaque"}
  CGPROGRAM
  #pragma surface surf Standard fullforwardshadows vertex:vert
  #pragma target 3.0
  #pragma multi_compile_instancing
  fixed4 _Color;half _Metallic,_Glossiness,_Machining;float _Pitch;
  struct Input {float3 p;float3 n;float3 t;};
  void vert(inout appdata_full v,out Input o){UNITY_INITIALIZE_OUTPUT(Input,o);float3 n=normalize(v.normal),t=normalize(cross(abs(n.y)<.9?float3(0,1,0):float3(0,0,1),n));v.tangent=float4(t,1);o.p=v.vertex.xyz;o.n=n;o.t=t;}
  void surf(Input i,inout SurfaceOutputStandard o){
   float3 n=normalize(i.n),t=normalize(i.t),b=normalize(cross(n,t));float radius=max(length(i.p.yz),.00001);float phase=radius*_Pitch*6.2831853;
   float aa=saturate(1-fwidth(phase)/6.2831853),rings=sin(phase)*aa;
   float3 radial=float3(0,i.p.y/radius,i.p.z/radius);float3 perturbed=normalize(n+radial*cos(phase)*aa*_Machining*abs(n.x));
   o.Albedo=_Color.rgb*(1+rings*_Machining*.8);o.Metallic=_Metallic;o.Smoothness=saturate(_Glossiness+rings*_Machining*.6);o.Normal=normalize(float3(dot(perturbed,t),dot(perturbed,b),dot(perturbed,n)));o.Occlusion=1;o.Alpha=1;
  }
  ENDCG
 }
 Fallback Off
}
