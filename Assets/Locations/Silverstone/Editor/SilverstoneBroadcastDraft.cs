using System;
using System.IO;
using System.Linq;
using Cinemachine;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static class SilverstoneBroadcastDraft
{
 // Map positions refined toward the local asphalt/kerb edge, with four-metre clearance.
 // Numbering follows that map; ground clearance is applied by the Editor raycast below.
 const float CameraHeight = 4;
 static readonly Vector2[] MapPositions = {
  new Vector2(-183.3062f, -223.8962f), // 01 Abbey
  new Vector2(-408.5176f, -255.6821f), // 02 Farm
  new Vector2(-631.2828f, -315.6662f), // 03 Village
  new Vector2(-649.9870f, -341.9938f), // 04 The Loop
  new Vector2(-697.0462f, -465.5503f), // 05 Aintree
  new Vector2(-178.4396f, -876.8520f), // 06 Brooklands
  new Vector2(-112.5692f, -777.0162f), // 07 Luffield
  new Vector2(-178.1056f, -1017.8420f), // 08 Woodcote
  new Vector2(-706.0555f, -1067.1990f), // 09 Copse
  new Vector2(-844.7869f, -556.5366f), // 10 Maggotts approach
  new Vector2(-846.2576f, -465.9094f), // 11 Maggotts
  new Vector2(-843.8107f, -328.0658f), // 12 Becketts
  new Vector2(-853.6349f, -175.8611f), // 13 Chapel
  new Vector2(-772.0062f, -84.5391f), // 14 Hangar straight
  new Vector2(-299.0015f, 605.8285f), // 15 Stowe
  new Vector2(9.4757f, 327.1508f), // 16 Vale
  new Vector2(57.7230f, 312.6391f), // 17 Club
  new Vector2(142.6657f, 179.9036f), // 18 Hamilton straight
 };
 static readonly float[] Anchors={428.251f,663.046f,900f,1050f,1300f,1959.649f,2092.373f,2520.2f,3072.291f,3620.04f,3711.564f,3853.215f,4022.811f,4149.143f,5033.156f,5498.49f,5545.611f,5712.313f};
 static readonly string[] Titles={"Abbey","Farm","Village","The Loop","Aintree","Brooklands","Luffield","Woodcote","Copse","Maggotts approach","Maggotts","Becketts","Chapel","Hangar straight","Stowe","Vale","Club","Hamilton straight"};
 [MenuItem("PERRINN 424/Circuits/Silverstone/Author broadcast cameras", priority = 102)]
 public static void Author()
 {
  if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
   throw new InvalidOperationException("Exit Play Mode and finish the player build before authoring cameras.");
  if (Enumerable.Range(0, EditorSceneManager.sceneCount).Any(i => EditorSceneManager.GetSceneAt(i).isDirty))
   throw new InvalidOperationException("Save open scenes before authoring cameras.");
  var scene=EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
  var controller=Object.FindObjectOfType<CameraController>();var car=Object.FindObjectOfType<Perrinn424CarController>();
  var lap=Object.FindObjectOfType<Autopilot>().recordedLap;
  if(lap.Count<100||lap.Count>10000)throw new InvalidOperationException("Invalid bounded reference");
  var points=lap.samples.Select(s=>s.position).ToArray();var distances=new float[points.Length];
  for(int i=1;i<points.Length;i++)distances[i]=distances[i-1]+Vector3.Distance(points[i-1],points[i]);
  float length=distances.Last()+Vector3.Distance(points.Last(),points[0]);
  Func<float,int> indexAt=d=>{int n=Array.BinarySearch(distances,Mathf.Repeat(d,length));return n>=0?n:Mathf.Clamp(~n,0,points.Length-1);};
  var starts=new float[Anchors.Length];for(int i=1;i<Anchors.Length;i++)starts[i]=(Anchors[i-1]+Anchors[i])*.5f;
  var positions=new Vector3[Anchors.Length];
  Physics.SyncTransforms();
  for(int shot=0;shot<Anchors.Length;shot++)
  {
   int anchor=indexAt(Anchors[shot]);
   Vector3 centre=points[anchor];
   Vector3 best=new Vector3(MapPositions[shot].x,centre.y,MapPositions[shot].y);
   // A single vertical query per camera, restricted to ground-like circuit surfaces.
   var floor=Physics.RaycastAll(best+Vector3.up*50,Vector3.down,100,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
    .Where(hit=>hit.normal.y>.8f&&!hit.transform.IsChildOf(car.transform)&&Mathf.Abs(hit.point.y-centre.y)<5)
    .OrderBy(hit=>Mathf.Abs(hit.point.y-centre.y)).FirstOrDefault();
   if (!floor.collider) throw new InvalidOperationException("No local ground below map camera "+(shot+1));
   best.y=floor.point.y+CameraHeight;
   positions[shot]=best;
  }
  var old=Object.FindObjectOfType<CinemachineClearShot>();if(old)Object.DestroyImmediate(old.gameObject);
  var root=new GameObject("Silverstone TV Cameras");root.transform.SetParent(controller.transform,false);
  var clear=root.AddComponent<CinemachineClearShot>();clear.m_DefaultBlend=new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut,0);clear.m_ActivateAfter=0;clear.m_MinDuration=0;
  var director=root.AddComponent<SilverstoneBroadcastDirector>();director.reference=lap;director.shots=new SilverstoneBroadcastDirector.Shot[Anchors.Length];
  var report=new System.Text.StringBuilder();Physics.SyncTransforms();
  for(int shot=0;shot<Anchors.Length;shot++)
  {
   float begin=starts[shot],end=shot==Anchors.Length-1?length:starts[shot+1];int anchor=indexAt(Anchors[shot]);
   Vector3 best=positions[shot];
   var child=new GameObject("TV "+(shot+1).ToString("00")+" - "+Titles[shot]);child.transform.SetParent(root.transform,false);child.transform.position=best;
   var camera=child.AddComponent<CinemachineVirtualCamera>();camera.AddCinemachineComponent<CinemachineHardLookAt>();camera.m_Lens.FieldOfView=18;camera.m_Lens.NearClipPlane=.1f;camera.m_Lens.FarClipPlane=3000;camera.Priority=0;
   director.shots[shot]=new SilverstoneBroadcastDirector.Shot{title=Titles[shot],startProgress=starts[shot]/length,camera=camera};
   report.AppendLine(shot+" "+Titles[shot]+" position="+best+" ground="+(best.y-CameraHeight)+" height="+CameraHeight+" start="+starts[shot]/length);
  }
  clear.OnTransformChildrenChanged();
  const string prefab="Assets/Locations/Silverstone/Prefabs/Silverstone TV Cameras.prefab";
  PrefabUtility.SaveAsPrefabAsset(root,prefab);Object.DestroyImmediate(root);
  root=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab),controller.transform);
  var com=car.transform.Find("CoM")??car.transform;clear=root.GetComponent<CinemachineClearShot>();clear.LookAt=com;PrefabUtility.RecordPrefabInstancePropertyModifications(clear);
  director=root.GetComponent<SilverstoneBroadcastDirector>();director.target=com;director.output=controller.tvCameraSystem.GetComponent<CinemachineBrain>();PrefabUtility.RecordPrefabInstancePropertyModifications(director);
  foreach(var camera in root.GetComponentsInChildren<CinemachineVirtualCamera>(true)){camera.LookAt=com;PrefabUtility.RecordPrefabInstancePropertyModifications(camera);}
  EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
  File.WriteAllText("/private/tmp/drive424-broadcast-draft-positions.txt",report.ToString());
  Debug.Log("DRAFT_BROADCAST_INSTALLED:18 map positions, four metres above local ground, 18-degree shots; ready for Editor drive testing");
 }
}
