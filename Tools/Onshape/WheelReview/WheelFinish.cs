using System;
using System.IO;
using UnityEditor;
using UnityEngine;
public static class WheelFinish {
 public static void Apply(){
  if(!File.Exists(".drive424-build-copy"))throw new Exception("Use a disposable review project");
  var rim=AssetDatabase.LoadAssetAtPath<Material>(WheelCandidate.AssetFolder+"/rim.mat");if(!rim)throw new Exception("Missing rim material");var restored=WheelCandidate.OriginalRimFinish();EditorUtility.CopySerialized(restored,rim);UnityEngine.Object.DestroyImmediate(restored);EditorUtility.SetDirty(rim);
  foreach(var path in new[]{WheelCandidate.Output,WheelCandidate.NordOutput}){var root=PrefabUtility.LoadPrefabContents(path);try{var anchor=root.transform.Find("Meshes/Reflection Probe Ext");if(!anchor)throw new Exception("Missing exterior probe anchor");foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true))if(renderer.name.StartsWith("CAD rim LOD")||renderer.name.StartsWith("CAD wheel hub LOD")||renderer.name.StartsWith("CAD wheel nut LOD")||renderer.name.StartsWith("CAD wheel barrel LOD")||renderer.name.StartsWith("CAD brake disc LOD")||renderer.name.StartsWith("CAD brake caliper LOD")||renderer.name.StartsWith("CAD disc bell LOD")){if(renderer.name.StartsWith("CAD rim LOD"))renderer.sharedMaterial=rim;renderer.reflectionProbeUsage=UnityEngine.Rendering.ReflectionProbeUsage.Simple;renderer.lightProbeUsage=UnityEngine.Rendering.LightProbeUsage.BlendProbes;renderer.probeAnchor=anchor;}PrefabUtility.SaveAsPrefabAsset(root,path);}finally{PrefabUtility.UnloadPrefabContents(root);}}
  Set("brake-disc",new Color(.18f,.17f,.13f),.65f,.4f);
  Set("brake-caliper",new Color(.45f,.015f,.01f),.2f,.5f);
  Set("disc-bell",new Color(.25f,.2f,.08f),.65f,.5f);
  Set("wheel-barrel",new Color(.18f,.19f,.20f),.25f,.35f);
  Set("wheel-hub",new Color(.31f,.32f,.33f),.9f,.5f);
  Set("wheel-nut",new Color(.12f,.125f,.13f),.9f,.38f);
  AssetDatabase.SaveAssets();
 }
 static void Set(string name,Color color,float metallic,float smooth){
  var mat=AssetDatabase.LoadAssetAtPath<Material>(WheelCandidate.AssetFolder+"/"+name+".mat");if(!mat)throw new Exception("Missing wheel material "+name);
  {var shader=Shader.Find(WheelCandidate.ShaderName);if(!shader||ShaderUtil.ShaderHasError(shader))throw new Exception("Invalid steel shader");mat.shader=shader;mat.SetOverrideTag("RenderType","Opaque");mat.SetFloat("_Mode",0);mat.SetInt("_SrcBlend",1);mat.SetInt("_DstBlend",0);mat.SetInt("_ZWrite",1);mat.renderQueue=2000;}
  mat.color=color;mat.SetFloat("_Metallic",metallic);mat.SetFloat("_Glossiness",smooth);EditorUtility.SetDirty(mat);
 }
}
