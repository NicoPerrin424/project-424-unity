using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.WheelUpdate20261123 {
[InitializeOnLoad] public static class WheelProductionInstaller {
 const string Folder="Private/Onshape/Wheel-review-20261123/Production-B";
 const string Request=Folder+"/apply-b.request.json";
 const string Base="Assets/424 Setups/PERRINN 424 base.prefab";
 const string AssetsFolder="Assets/424 3D Model/Wheels Onshape 2026";
 [Serializable] class Input {public string baseHash;}
 [Serializable] class Receipt {public string status,detail,prefab=Base,finish="B: graphite rim, machined steel hub, blackened steel nut",view;public int cadRenderers,tyres,detailGroups;public bool componentAndAnchorIdsPreserved,physicsContractsPreserved,automatedPerformanceTestsRun=false;}
 static double started;static bool busy;
 static WheelProductionInstaller(){if(File.Exists(Request)){started=EditorApplication.timeSinceStartup;EditorApplication.update+=Tick;}}
 static string Hash(string path){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(path))).Replace("-","").ToLowerInvariant();}
 static void Tick(){
  if(busy||!File.Exists(Request)){EditorApplication.update-=Tick;return;}
  if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode){if(EditorApplication.timeSinceStartup-started>120)Finish(new Receipt{status="blocked",detail="Main Editor stayed busy or in Play mode; no automatic scene changes."});return;}
  busy=true;EditorApplication.update-=Tick;
  try{Apply();}catch(Exception ex){Debug.LogException(ex);Finish(new Receipt{status="error",detail=ex.ToString()});}
 }
 static Dictionary<string,long> StableIds(GameObject root){
  var map=new Dictionary<string,long>();
  var anchors=new HashSet<Transform>();foreach(var wheel in root.GetComponentsInChildren<VPKinematicWheelCollider>(true)){wheel.GetVisualTransforms(out var spin,out var hub,out var suspension);foreach(var t in new[]{wheel.transform,spin,hub,suspension})if(t)anchors.Add(t);}
  foreach(var c in root.GetComponentsInChildren<Component>(true)){
   if(!c||c is LODGroup)continue;
   bool tyre=c.name.EndsWith("_Tire");
   if((c is Renderer||c is MeshFilter)&&!tyre)continue;
   if(c is Transform&&!anchors.Contains((Transform)c)&&!tyre)continue;
   AssetDatabase.TryGetGUIDAndLocalFileIdentifier(c,out string guid,out long id);
   string path=AnimationUtility.CalculateTransformPath(c.transform,root.transform)+"|"+c.GetType().FullName+"|"+Array.IndexOf(c.GetComponents(c.GetType()),c);map.Add(path,id);
  }return map;
 }
 static Material Steel(string part,Shader shader,Color color,float smooth){
  string path=AssetsFolder+"/"+part+".mat";var material=AssetDatabase.LoadAssetAtPath<Material>(path);
  if(!material){material=new Material(shader);AssetDatabase.CreateAsset(material,path);}material.shader=shader;material.name=part=="wheel-hub"?"424 machined steel hub":"424 blackened steel nut";material.color=color;material.SetFloat("_Metallic",.9f);material.SetFloat("_Glossiness",smooth);material.SetFloat("_Machining",.16f);material.SetFloat("_Pitch",1600);material.enableInstancing=true;EditorUtility.SetDirty(material);return material;
 }
 static void Apply(){
  var request=JsonUtility.FromJson<Input>(File.ReadAllText(Request));if(Hash(Base)!=request.baseHash)throw new Exception("Production base changed since backup; refusing overwrite.");
  var currentStage=PrefabStageUtility.GetCurrentPrefabStage();if(currentStage!=null&&currentStage.scene.isDirty)throw new Exception("Current prefab stage has unsaved edits; preserved without modification.");
  var shader=AssetDatabase.LoadAssetAtPath<Shader>(AssetsFolder+"/MachinedWheelSteel.shader");if(!shader||ShaderUtil.ShaderHasError(shader))throw new Exception("Machined steel shader missing or invalid.");
  var before=StableIds(AssetDatabase.LoadAssetAtPath<GameObject>(Base));File.WriteAllLines(Folder+"/original-retained-ids.tsv",before.Select(x=>x.Key+"\t"+x.Value));
  var hub=Steel("wheel-hub",shader,new Color(.31f,.32f,.33f),.5f);var nut=Steel("wheel-nut",shader,new Color(.12f,.125f,.13f),.38f);
  var rim=AssetDatabase.LoadAssetAtPath<Material>(AssetsFolder+"/rim.mat");rim.color=new Color(.14f,.15f,.16f);rim.SetFloat("_Metallic",.65f);rim.SetFloat("_Glossiness",.45f);EditorUtility.SetDirty(rim);AssetDatabase.SaveAssets();
  foreach(string path in new[]{ProductionWheelGeometry.Output,"Assets/424 Setups/Review/PERRINN 424 Nordschleife wheel candidate.prefab"}){
   var review=PrefabUtility.LoadPrefabContents(path);try{foreach(var r in review.GetComponentsInChildren<MeshRenderer>(true)){if(r.name.StartsWith("CAD wheel hub LOD"))r.sharedMaterial=hub;if(r.name.StartsWith("CAD wheel nut LOD"))r.sharedMaterial=nut;}PrefabUtility.SaveAsPrefabAsset(review,path,out bool ok);if(!ok)throw new Exception("Could not save review materials.");}finally{PrefabUtility.UnloadPrefabContents(review);}
  }
  var root=PrefabUtility.LoadPrefabContents(Base);
  try{ProductionWheelGeometry.ApplyToSceneCar(root);PrefabUtility.SaveAsPrefabAsset(root,Base,out bool ok);if(!ok)throw new Exception("Production base save failed.");}finally{PrefabUtility.UnloadPrefabContents(root);}
  AssetDatabase.SaveAssets();AssetDatabase.ImportAsset(Base,ImportAssetOptions.ForceSynchronousImport);
  var saved=AssetDatabase.LoadAssetAtPath<GameObject>(Base);var after=StableIds(saved);
  foreach(var pair in before)if(!after.TryGetValue(pair.Key,out long id)||id!=pair.Value)throw new Exception("Existing component/anchor asset identity changed: "+pair.Key);
  var cad=saved.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.name.StartsWith("CAD ")).ToArray();int tyres=saved.GetComponentsInChildren<MeshFilter>(true).Count(f=>f.name.EndsWith("_Tire"));int groups=saved.GetComponentsInChildren<LODGroup>(true).Count(g=>g.name=="CAD wheel detail");
  if(cad.Length!=56||tyres!=4||groups!=4||cad.Any(r=>!r.sharedMaterial||ShaderUtil.ShaderHasError(r.sharedMaterial.shader)))throw new Exception("Saved production wheel asset validation failed.");
  string view="Selected production prefab; current scene preserved";
  var stage=PrefabStageUtility.OpenPrefab(Base);var wheel=stage.prefabContentsRoot.transform.Find("Meshes/Perrinn 424 V2/Wheel FL");
  if(wheel){Selection.activeGameObject=wheel.gameObject;var r=wheel.GetComponentsInChildren<Renderer>(true).FirstOrDefault(x=>x.name=="CAD rim LOD0");if(r&&SceneView.lastActiveSceneView){SceneView.lastActiveSceneView.LookAt(r.bounds.center,Quaternion.LookRotation(new Vector3(1,-.2f,-.4f)),.65f);SceneView.lastActiveSceneView.Repaint();view="Production base open in Prefab Mode, focused on front-left wheel";}}
  Finish(new Receipt{status="complete",detail="Only shared base wheel visuals updated. Track variant inherits the base; scene assets were not saved. Performance/driving tests left to user as requested.",view=view,cadRenderers=cad.Length,tyres=tyres,detailGroups=groups,componentAndAnchorIdsPreserved=true,physicsContractsPreserved=true});
 }
 static void Finish(Receipt receipt){EditorApplication.update-=Tick;Directory.CreateDirectory(Folder);File.WriteAllText(Folder+"/result.json",JsonUtility.ToJson(receipt,true));if(File.Exists(Request))File.Move(Request,Folder+"/request.finished.json");Debug.Log("WHEEL_PRODUCTION_B_"+receipt.status.ToUpperInvariant()+" "+receipt.detail);}
}
}
