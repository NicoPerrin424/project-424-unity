using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

public sealed class WheelPerformanceRun : MonoBehaviour
{
    [Serializable] public class Frame {
        public double elapsedMs, mainMs, renderMs, cpuMs, gpuMs;
        public long draws, triangles, batches, allocatedBytes, reservedBytes, gcBytes;
        public int width, height;
    }
    [Serializable] public class Capture {
        public string name;
        public int repeat, cars;
        public float warmupSeconds=5, sampleSeconds=10;
        public List<Frame> frames=new List<Frame>();
    }
    [Serializable] public class Report {
        public string format="wheel-visual-performance-v1", variant, unity, gpu, api, cpu, sourceHash;
        public string scope="Frozen Nordschleife scene, static production car visuals; driving/physics/network scripts disabled identically. This measures wheel rendering impact, not driving or VR.";
        public string timing="Times in ms; -1 means unavailable. Main/render markers include waits and are not additive. FrameTiming samples may lag wall-frame counters.";
        public int quality, msaa, vSync, width, height;
        public bool editor;
        public List<Capture> captures=new List<Capture>();
    }
    public Camera cameraRig;
    public Transform[] cars;
    public string variant="before", sourceHash;
    const int FrameLimit=100000;
    ProfilerRecorder main, render, draws, triangles, batches, gc;
    readonly FrameTiming[] timing=new FrameTiming[1];
    Report report;
    string output;
    int frameCount;
    double runStart;

    static ProfilerRecorder Recorder(ProfilerCategory category,string name) {
        try { return ProfilerRecorder.StartNew(category,name,1); } catch {return default;}
    }
    static long Read(ProfilerRecorder r) {return r.Valid&&r.Count>0?r.LastValue:-1;}
    static double Ms(ProfilerRecorder r) {long n=Read(r);return n<0?-1:n/1000000d;}
    IEnumerator Start() {
        Application.runInBackground=true;AudioListener.volume=0;Physics.autoSimulation=false;
        QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
        Screen.SetResolution(1280,720,false);
        string[] args=Environment.GetCommandLineArgs();int ix=Array.IndexOf(args,"-wheelReport");
        output=ix>=0&&ix+1<args.Length?args[ix+1]:Path.Combine(Application.persistentDataPath,"wheel-performance.json");
        runStart=Time.realtimeSinceStartupAsDouble;
        main=Recorder(ProfilerCategory.Internal,"Main Thread");render=Recorder(ProfilerCategory.Internal,"Render Thread");
        draws=Recorder(ProfilerCategory.Render,"Draw Calls Count");triangles=Recorder(ProfilerCategory.Render,"Triangles Count");
        batches=Recorder(ProfilerCategory.Render,"Batches Count");gc=Recorder(ProfilerCategory.Memory,"GC Allocated In Frame");
        report=new Report {variant=variant,unity=Application.unityVersion,gpu=SystemInfo.graphicsDeviceName,
            api=SystemInfo.graphicsDeviceType.ToString(),cpu=SystemInfo.processorType,sourceHash=sourceHash,
            quality=QualitySettings.GetQualityLevel(),msaa=QualitySettings.antiAliasing,vSync=QualitySettings.vSyncCount,
            width=1280,height=720,editor=Application.isEditor};
        if(Array.IndexOf(args,"-wheelInventory")>=0) {
            Configure(2);
            double warm=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-warm<5)yield return null;
            WheelMemoryInventory.Write(output+".inventory.json",variant);
            Application.Quit(0);yield break;
        }
        for(int repeat=0;repeat<3;repeat++) {
            for(int scenario=0;scenario<4;scenario++) {
                Configure(scenario);
                var capture=new Capture {name=new[]{"single-wheel-close","single-car","ten-cars-near","ten-cars-mid"}[scenario],repeat=repeat,cars=scenario<2?1:10};
                double warm=Time.realtimeSinceStartupAsDouble;
                while(Time.realtimeSinceStartupAsDouble-warm<capture.warmupSeconds) {FrameTimingManager.CaptureFrameTimings();yield return null;}
                string image=Path.Combine(Path.GetDirectoryName(output),variant+"-"+capture.name+".png");
                if(repeat==0) {ScreenCapture.CaptureScreenshot(image);yield return null;}
                double start=Time.realtimeSinceStartupAsDouble,previous=start;
                while(Time.realtimeSinceStartupAsDouble-start<capture.sampleSeconds) {
                    FrameTimingManager.CaptureFrameTimings();yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    uint n=FrameTimingManager.GetLatestTimings(1,timing);
                    capture.frames.Add(new Frame {elapsedMs=(now-previous)*1000,mainMs=Ms(main),renderMs=Ms(render),
                        cpuMs=n>0&&timing[0].cpuFrameTime>0?timing[0].cpuFrameTime:-1,
                        gpuMs=n>0&&timing[0].gpuFrameTime>0?timing[0].gpuFrameTime:-1,
                        draws=Read(draws),triangles=Read(triangles),batches=Read(batches),gcBytes=Read(gc),
                        allocatedBytes=Profiler.GetTotalAllocatedMemoryLong(),reservedBytes=Profiler.GetTotalReservedMemoryLong(),
                        width=Screen.width,height=Screen.height});
                    previous=now;frameCount++;
                    if(frameCount>=FrameLimit||now-runStart>260) {report.captures.Add(capture);Finish(false);yield break;}
                }
                report.captures.Add(capture);
            }
        }
        Finish(true);
    }
    void Configure(int scenario) {
        for(int i=0;i<cars.Length;i++)cars[i].gameObject.SetActive(scenario>=2||i==0);
        Vector3 position,target;
        if(scenario==0){position=new Vector3(-1.7f,.6f,.55f);target=new Vector3(-.76f,.36f,0);cameraRig.fieldOfView=40;}
        else if(scenario==1){position=new Vector3(-5,1.8f,3);target=new Vector3(0,.6f,-1.5f);cameraRig.fieldOfView=50;}
        else if(scenario==2){position=new Vector3(-3.2f,2.2f,7);target=new Vector3(0,.5f,-10);cameraRig.fieldOfView=58;}
        else{position=new Vector3(-16,7,24);target=new Vector3(0,.5f,-15);cameraRig.fieldOfView=50;}
        cameraRig.transform.position=cars[0].TransformPoint(position);
        cameraRig.transform.rotation=Quaternion.LookRotation(cars[0].TransformPoint(target)-cameraRig.transform.position,Vector3.up);
    }
    void Finish(bool complete) {
        Directory.CreateDirectory(Path.GetDirectoryName(output));File.WriteAllText(output,JsonUtility.ToJson(report));
        File.WriteAllText(output+".status",complete?"complete":"bounded-stop");
        Debug.Log("WHEEL_BENCHMARK_"+(complete?"COMPLETE":"BOUNDED_STOP")+" "+output);
        main.Dispose();render.Dispose();draws.Dispose();triangles.Dispose();batches.Dispose();gc.Dispose();
        Application.Quit(complete?0:2);
    }
}
