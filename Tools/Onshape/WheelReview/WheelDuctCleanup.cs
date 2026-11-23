using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
public static class WheelDuctCleanup {
 public static readonly string[] Names={"424_FL_BrakeDuct","424_FL_BrakeDiskDuct","424_FR_BrakeDiskDuct","424_FR_Brake_Duct","424_BrakeIntake_L","424_BrakeIntake_R"};
 public static void Remove(GameObject root){
  var found=root.GetComponentsInChildren<MeshFilter>(true).Where(f=>Names.Contains(f.name)).ToArray();if(found.Length!=6)throw new Exception("Expected exactly six legacy wheel duct/intake visuals");
  foreach(var f in found){if(!f.transform.parent.name.StartsWith("Group_Caliper ")||f.transform.childCount!=0||f.GetComponents<Component>().Any(c=>!(c is Transform)&&!(c is MeshFilter)&&!(c is MeshRenderer)))throw new Exception("Unexpected duct content "+f.name);}
  foreach(var f in found)UnityEngine.Object.DestroyImmediate(f.gameObject);
 }
 public static void SavedReviews(){
  if(!File.Exists(".drive424-build-copy"))throw new Exception("Disposable project required");
  foreach(string path in new[]{WheelCandidate.Output,WheelCandidate.NordOutput}){var root=PrefabUtility.LoadPrefabContents(path);try{if(root.GetComponentsInChildren<MeshFilter>(true).Any(f=>Names.Contains(f.name))){Remove(root);PrefabUtility.SaveAsPrefabAsset(root,path);}}finally{PrefabUtility.UnloadPrefabContents(root);}}AssetDatabase.SaveAssets();Debug.Log("REMOVED_SIX_LEGACY_DUCTS_PER_REVIEW_CAR");
 }
}
