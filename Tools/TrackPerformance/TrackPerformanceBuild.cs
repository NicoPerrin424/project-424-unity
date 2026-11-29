using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object=UnityEngine.Object;
using Path=System.IO.Path;

public static class TrackPerformanceBuild
{
    [Serializable] public class Route { public Vector3[] points; }
    [Serializable] public class MeshInfo {
        public string name,mesh,path; public Vector3 center,size;
        public int vertices,submeshes,staticFlags; public long triangles;
        public string[] materials; public string shadowCasting; public bool active;
    }
    [Serializable] public class Inventory { public string track; public List<MeshInfo> meshes=new List<MeshInfo>(); }
    public static void Baseline() { Build("baseline"); }
    public static void Comparison() { Build(Environment.GetEnvironmentVariable("TRACK_VARIANT") ?? "current"); }
    public static void Candidate() { SpaGraphicsOptimization.ApplyFromEnvironment(); Build(Environment.GetEnvironmentVariable("TRACK_VARIANT") ?? "split-200"); }
    static void Build(string variant) {
        Directory.CreateDirectory("Assets/TrackPerformance/Scenes");
        var scenes=new List<string>();
        foreach(string track in new[]{"silverstone","spa","le-mans","nordschleife"}) {
            string source=track=="spa" ? SetupSpaScene.ScenePath : track=="le-mans" ? "Assets/Scenes/424 Le Mans Scene.unity" : track=="nordschleife" ? "Assets/Scenes/424 Nordschleife Scene.unity" : SilverstoneCircuitTools.ScenePath;
            var scene=EditorSceneManager.OpenScene(source);
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            if(!car)throw new Exception("Missing shared car");
            var graphics=GameObject.Find(track=="spa" ? "Spa Graphics" : track=="le-mans" ? "Le Mans Environment" : track=="nordschleife" ? "Nordschleife Graphics" : "Silverstone Graphics");
            if(track=="spa"&&variant=="baseline")SpaGraphicsOptimization.Restore(graphics);
            InventoryScene(track,graphics,variant,track=="le-mans" ? GameObject.Find("Le Mans Track") : null);
            foreach(var brand in car.GetComponentsInChildren<Perrinn424CadBranding>(true))brand.Initialize();
            foreach(var script in Object.FindObjectsOfType<MonoBehaviour>(true))if(script)script.enabled=false;
            foreach(var camera in Object.FindObjectsOfType<Camera>(true))camera.enabled=false;
            foreach(var canvas in Object.FindObjectsOfType<Canvas>(true))canvas.enabled=false;
            foreach(var listener in Object.FindObjectsOfType<AudioListener>(true))listener.enabled=false;
            foreach(var body in Object.FindObjectsOfType<Rigidbody>(true))body.isKinematic=true;
            foreach(var ps in Object.FindObjectsOfType<ParticleSystem>(true)) {
                var main=ps.main;main.playOnAwake=false;ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            Vector3[] route;
            if(track=="spa")route=JsonUtility.FromJson<Route>(File.ReadAllText("Assets/TrackPerformance/spa-route.json")).points;
            else if(track=="nordschleife") {
                var reference=car.GetComponentInChildren<Autopilot>(true).recordedLap;
                if(!reference||reference.Count<100)throw new InvalidOperationException("Nordschleife needs its configured reference positions.");
                route=reference.samples.Select(sample=>sample.position).ToArray();
            }
            else route=AssetDatabase.LoadAssetAtPath<RecordedLap>(track=="le-mans" ? "Assets/Locations/Le Mans/Data/Le Mans_reference.asset" : SilverstoneCircuitTools.LapPath).samples.Select(s=>s.position).ToArray();
            var locations=EvenlySpaced(route,12);
            var rotations=new Quaternion[locations.Length];
            // Follow local road slope with a short centreline tangent.
            for(int i=0;i<locations.Length;i++) {
                int nearest=Enumerable.Range(0,route.Length).OrderBy(n=>(route[n]-locations[i]).sqrMagnitude).First();
                Vector3 forward=(route[(nearest+3)%route.Length]-route[(nearest-3+route.Length)%route.Length]).normalized;
                rotations[i]=Quaternion.LookRotation(forward,Vector3.up);
            }
            var cameraObject=new GameObject("Track benchmark camera",typeof(Camera),typeof(AudioListener));
            var cameraRig=cameraObject.GetComponent<Camera>();cameraRig.nearClipPlane=.05f;cameraRig.farClipPlane=1500;
            cameraRig.fieldOfView=70;cameraRig.allowHDR=true;cameraRig.allowMSAA=true;cameraRig.clearFlags=CameraClearFlags.Skybox;
            var run=new GameObject("Bounded track rendering run").AddComponent<TrackPerformanceRun>();
            run.track=track;run.variant=variant;run.car=car.transform;run.cameraRig=cameraRig;
            run.positions=locations;run.rotations=rotations;run.eye=Perrinn424CadDriverPose.NewEye;
            string path="Assets/TrackPerformance/Scenes/Track benchmark "+track+".unity";
            EditorSceneManager.SaveScene(scene,path);scenes.Add(path);
        }
        PlayerSettings.enableFrameTimingStats=true;PlayerSettings.runInBackground=true;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth=1280;PlayerSettings.defaultScreenHeight=720;
        PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone,2);
        string output=Path.GetFullPath("PerformanceResults/"+variant+"/TrackBenchmark.app");Directory.CreateDirectory(Path.GetDirectoryName(output));
        var result=BuildPipeline.BuildPlayer(new BuildPlayerOptions {scenes=scenes.ToArray(),locationPathName=output,
            target=BuildTarget.StandaloneOSX,options=BuildOptions.Development});
        File.WriteAllText("PerformanceResults/"+variant+"/build-summary.json",JsonUtility.ToJson(result.summary));
        if(result.summary.result!=BuildResult.Succeeded)throw new Exception("Track benchmark build failed: "+result.summary.result);
        Debug.Log("TRACK_BENCHMARK_BUILD "+output);
    }
    static Vector3[] EvenlySpaced(Vector3[] points,int count) {
        float total=0;var distances=new float[points.Length];
        for(int i=1;i<points.Length;i++){total+=Vector3.Distance(points[i-1],points[i]);distances[i]=total;}
        var result=new Vector3[count];
        for(int i=0;i<count;i++) {
            float target=total*i/count;int n=Array.FindIndex(distances,d=>d>=target);n=Mathf.Max(1,n);
            result[i]=Vector3.Lerp(points[n-1],points[n],Mathf.InverseLerp(distances[n-1],distances[n],target));
        }
        return result;
    }
    public static void InventoryScene(string track,GameObject graphics,string variant,GameObject secondary=null) {
        var inventory=new Inventory {track=track};
        var filters=graphics.GetComponentsInChildren<MeshFilter>(true).AsEnumerable();
        if(secondary)filters=filters.Concat(secondary.GetComponentsInChildren<MeshFilter>(true));
        foreach(var filter in filters) {
            var mesh=filter.sharedMesh;var renderer=filter.GetComponent<MeshRenderer>();if(!mesh||!renderer)continue;
            long triangles=0;for(int s=0;s<mesh.subMeshCount;s++)triangles+=(long)mesh.GetIndexCount(s)/3;
            inventory.meshes.Add(new MeshInfo {name=filter.name,mesh=mesh.name,path=AssetDatabase.GetAssetPath(mesh),
                center=renderer.bounds.center,size=renderer.bounds.size,vertices=mesh.vertexCount,submeshes=mesh.subMeshCount,
                triangles=triangles,staticFlags=(int)GameObjectUtility.GetStaticEditorFlags(filter.gameObject),
                materials=renderer.sharedMaterials.Select(m=>m?m.name:"MISSING").ToArray(),shadowCasting=renderer.shadowCastingMode.ToString(),active=renderer.enabled&&filter.gameObject.activeInHierarchy});
        }
        Directory.CreateDirectory("PerformanceResults/"+variant);
        File.WriteAllText("PerformanceResults/"+variant+"/"+track+"-inventory.json",JsonUtility.ToJson(inventory,true));
    }
}
