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
 static readonly float[] Anchors={0,512,1043,1600,2164,3109,4012,4500,5042,5470};
 static readonly string[] Titles={"Hamilton straight","Abbey / Farm","Village / Loop / Aintree","Wellington straight","Brooklands / Luffield","Copse","Maggotts / Becketts / Chapel","Hangar straight","Stowe","Vale / Club"};
 [MenuItem("PERRINN/Silverstone/Author broadcast cameras")]
 public static void Author()
 {
  var scene=EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
  var controller=Object.FindObjectOfType<CameraController>();var car=Object.FindObjectOfType<Perrinn424CarController>();
  var lap=Object.FindObjectOfType<Autopilot>().recordedLap;
  if(lap.Count<100||lap.Count>10000)throw new InvalidOperationException("Invalid bounded reference");
  var points=lap.samples.Select(s=>s.position).ToArray();var distances=new float[points.Length];
  for(int i=1;i<points.Length;i++)distances[i]=distances[i-1]+Vector3.Distance(points[i-1],points[i]);
  float length=distances.Last()+Vector3.Distance(points.Last(),points[0]);
  Func<float,int> indexAt=d=>{int n=Array.BinarySearch(distances,Mathf.Repeat(d,length));return n>=0?n:Mathf.Clamp(~n,0,points.Length-1);};
  var starts=new float[10];for(int i=1;i<10;i++)starts[i]=(Anchors[i-1]+Anchors[i])*.5f;
  var old=Object.FindObjectOfType<CinemachineClearShot>();if(old)Object.DestroyImmediate(old.gameObject);
  var root=new GameObject("Silverstone TV Cameras");root.transform.SetParent(controller.transform,false);
  var clear=root.AddComponent<CinemachineClearShot>();clear.m_DefaultBlend=new CinemachineBlendDefinition(CinemachineBlendDefinition.Style.Cut,0);clear.m_ActivateAfter=0;clear.m_MinDuration=0;
  var director=root.AddComponent<SilverstoneBroadcastDirector>();director.reference=lap;director.shots=new SilverstoneBroadcastDirector.Shot[10];
  var report=new System.Text.StringBuilder();Physics.SyncTransforms();
  for(int shot=0;shot<10;shot++)
  {
   float begin=starts[shot],end=shot==9?length:starts[shot+1];int anchor=indexAt(Anchors[shot]);
   Vector3 tangent=(points[(anchor+20)%points.Length]-points[(anchor+points.Length-20)%points.Length]).normalized;
   Vector3 across=Vector3.Cross(Vector3.up,tangent).normalized;Vector3 centre=points[anchor];
   Vector3 best=centre+across*80+Vector3.up*6;float bestScore=float.NegativeInfinity;
   foreach(float radius in new[]{50f,80f,120f,160f})foreach(float angle in new[]{0f,45f,90f,135f,180f,225f,270f,315f})
   {
    Vector3 offset=Quaternion.AngleAxis(angle,Vector3.up)*across*radius;Vector3 candidate=centre+offset;candidate.y=centre.y+6;
    var floor=Physics.RaycastAll(candidate+Vector3.up*50,Vector3.down,100,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
     .Where(hit=>hit.normal.y>.8f&&!hit.transform.IsChildOf(car.transform)&&Mathf.Abs(hit.point.y-centre.y)<5).OrderBy(hit=>Mathf.Abs(hit.point.y-centre.y)).FirstOrDefault();
    if(floor.collider)candidate.y=floor.point.y+6;
    float score=0;
    for(int part=0;part<5;part++)
    {
     Vector3 target=points[indexAt(Mathf.Lerp(begin,end,part/4f))]+Vector3.up*.6f;Vector3 ray=target-candidate;
     bool blocked=Physics.RaycastAll(candidate,ray.normalized,Mathf.Max(0,ray.magnitude-3),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore).Any(hit=>!hit.transform.IsChildOf(car.transform));
     score+=blocked?-100:100;score-=Mathf.Abs(ray.magnitude-150)*.02f;
    }
    if(score>bestScore){bestScore=score;best=candidate;}
   }
   var child=new GameObject("TV "+(shot+1).ToString("00")+" - "+Titles[shot]);child.transform.SetParent(root.transform,false);child.transform.position=best;
   var camera=child.AddComponent<CinemachineVirtualCamera>();camera.AddCinemachineComponent<CinemachineHardLookAt>();camera.m_Lens.FieldOfView=18;camera.m_Lens.NearClipPlane=.1f;camera.m_Lens.FarClipPlane=3000;camera.Priority=0;
   director.shots[shot]=new SilverstoneBroadcastDirector.Shot{title=Titles[shot],startProgress=starts[shot]/length,camera=camera};
   report.AppendLine(shot+" "+Titles[shot]+" position="+best+" score="+bestScore+" start="+starts[shot]/length);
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
  Debug.Log("DRAFT_BROADCAST_INSTALLED:10 low18-degree shots; ready for Editor drive testing");
 }
}
