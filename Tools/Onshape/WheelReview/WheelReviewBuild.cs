using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor.Build.Reporting;
using Perrinn.Drive424;

public static class WheelReviewBuild
{
    static string suffix="";
    public static void MemoryPlayers(){suffix="-inventory";Build("before");Build("after");}
    public static void OptimizedPlayers(){suffix="-v2";Build("before");WheelCandidateReview.Run();Build("after");}
    public static void FinishedCandidate(){suffix="-v3";WheelFinish.Apply();WheelCandidateReview.Run();Build("after");}
    const string Folder="Assets/WheelReview";
    public static void Baseline() {Build("before");}
    public static void Candidate() {WheelCandidateReview.Run();Build("after");}
    static void Build(string variant) {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Nordschleife Scene.unity",OpenSceneMode.Single);
        var car=UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        if(!car)throw new Exception("Production car missing");
        var grid=new Vector3[10];var rotations=new Quaternion[10];
        for(int i=0;i<10;i++)if(!Drive424RaceGrid.TryPose(car,i+1,out grid[i],out rotations[i]))throw new Exception("Grid pose missing "+i);
        var original=car.gameObject;
        if(variant=="after"){var shader=Shader.Find(WheelCandidate.ShaderName);if(!shader||ShaderUtil.ShaderHasError(shader))throw new Exception("Candidate shader compilation failed");WheelCandidate.ApplyToSceneCar(original);}
        foreach(var brand in original.GetComponentsInChildren<Perrinn424CadBranding>(true))brand.Initialize();
        foreach(var script in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>(true))if(script)script.enabled=false;
        foreach(var camera in UnityEngine.Object.FindObjectsOfType<Camera>(true))camera.enabled=false;
        foreach(var listener in UnityEngine.Object.FindObjectsOfType<AudioListener>(true))listener.enabled=false;
        foreach(var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>(true))body.isKinematic=true;
        foreach(var ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>(true)) {var main=ps.main;main.playOnAwake=false;ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);}
        var cars=new Transform[10];
        for(int i=0;i<10;i++) {
            var clone=i==0?original:UnityEngine.Object.Instantiate(original);
            clone.name="Wheel benchmark car "+i;clone.transform.SetPositionAndRotation(grid[i],rotations[i]);cars[i]=clone.transform;
            foreach(var lod in clone.GetComponentsInChildren<LODGroup>(true))lod.RecalculateBounds();
        }
        var cameraObject=new GameObject("Wheel benchmark camera",typeof(Camera),typeof(AudioListener));
        var cameraRig=cameraObject.GetComponent<Camera>();cameraRig.nearClipPlane=.05f;cameraRig.farClipPlane=1500;
        cameraRig.clearFlags=CameraClearFlags.Skybox;cameraRig.allowHDR=true;cameraRig.allowMSAA=true;
        var runner=new GameObject("Bounded wheel performance run").AddComponent<WheelPerformanceRun>();
        runner.cameraRig=cameraRig;runner.cars=cars;runner.variant=variant;
        runner.sourceHash=File.ReadAllText("source-inputs.json");
        string scene=Folder+"/Wheel benchmark "+variant+".unity";
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene(),scene);
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.runInBackground=true;
        PlayerSettings.defaultIsFullScreen=false;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth=1280;PlayerSettings.defaultScreenHeight=720;
        PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone,2);
        string output=Path.GetFullPath("Evidence/"+variant+suffix+"/WheelBenchmark.app");Directory.CreateDirectory(Path.GetDirectoryName(output));
        var result=BuildPipeline.BuildPlayer(new BuildPlayerOptions {scenes=new[]{scene},locationPathName=output,
            target=BuildTarget.StandaloneOSX,options=BuildOptions.Development});
        File.WriteAllText("Evidence/"+variant+suffix+"/build-summary.json",JsonUtility.ToJson(result.summary));
        if(result.summary.result!=BuildResult.Succeeded)throw new Exception("Benchmark build failed: "+result.summary.result);
        Debug.Log("WHEEL_BENCHMARK_BUILD "+output);
    }
}
