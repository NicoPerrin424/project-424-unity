using System;using System.Linq;using UnityEngine;
namespace Perrinn.WheelUpdate20261123 {
public static class WheelDuctCleanup {
 public static readonly string[] Names={"424_FL_BrakeDuct","424_FL_BrakeDiskDuct","424_FR_BrakeDiskDuct","424_FR_Brake_Duct","424_BrakeIntake_L","424_BrakeIntake_R"};
 public static void Remove(GameObject root){
  var found=root.GetComponentsInChildren<MeshFilter>(true).Where(f=>Names.Contains(f.name)).ToArray();if(found.Length!=6)throw new Exception("Expected exactly six legacy wheel duct/intake visuals");
  foreach(var f in found){if(!f.transform.parent.name.StartsWith("Group_Caliper ")||f.transform.childCount!=0||f.GetComponents<Component>().Any(c=>!(c is Transform)&&!(c is MeshFilter)&&!(c is MeshRenderer)))throw new Exception("Unexpected duct content "+f.name);}
  foreach(var f in found)UnityEngine.Object.DestroyImmediate(f.gameObject);
 }
}
}
