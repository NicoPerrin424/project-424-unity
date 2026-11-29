using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

// Diagnostic player only. Never included in a released driving scene.
public sealed class TrackPerformanceRun : MonoBehaviour
{
    [Serializable] public class Frame {
        public double ms, mainMs, renderMs, cpuMs, gpuMs;
        public long draws, batches, setPass, triangles, vertices, gcBytes, allocatedBytes;
        public int width, height;
    }
    [Serializable] public class Capture {
        public int repeat, view;
        public Vector3 position;
        public Quaternion rotation;
        public List<Frame> frames = new List<Frame>();
    }
    [Serializable] public class Report {
        public string format="track-render-performance-v1", track, variant, unity, gpu, cpu, api;
        public string scope="Fixed on-track cockpit viewpoints with shared car visuals. Driving, UI, physics and external integrations disabled equally. No mirror/post effects; not full driving or VR FPS.";
        public string timing="ms is wall time between rendered frames; CPU/GPU FrameTiming samples can lag. -1 indicates unavailable. Main/render markers include waits and must not be added.";
        public int quality, msaa, vSync, width, height;
        public float farClip, fov, shadowDistance, warmup=2, sample=3;
        public bool complete;
        public List<Capture> captures = new List<Capture>();
    }
    public string track, variant;
    public Camera cameraRig;
    public Transform car;
    public Vector3 eye;
    public Vector3[] positions;
    public Quaternion[] rotations;
    ProfilerRecorder main, render, draws, batches, setPass, triangles, vertices, gc;
    readonly FrameTiming[] timing = new FrameTiming[1];
    Report report;
    string output;
    int frameCount;
    double runStart;
    static string Arg(string name, string fallback) {
        var args=Environment.GetCommandLineArgs(); int i=Array.IndexOf(args,name);
        return i>=0 && i+1<args.Length ? args[i+1] : fallback;
    }
    static ProfilerRecorder Record(ProfilerCategory category, string name) {
        try { return ProfilerRecorder.StartNew(category,name,1); } catch { return default; }
    }
    static long Read(ProfilerRecorder r) { return r.Valid && r.Count>0 ? r.LastValue : -1; }
    static double Ms(ProfilerRecorder r) { long n=Read(r); return n<0 ? -1 : n/1000000d; }
    IEnumerator Start() {
        string requested=Arg("-track",track);
        if(requested!=track) { SceneManager.LoadScene("Track benchmark "+requested); yield break; }
        output=Arg("-trackReport",Path.GetFullPath("track-performance.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        Application.runInBackground=true; AudioListener.volume=0; Physics.autoSimulation=false;
        QualitySettings.SetQualityLevel(0,true); QualitySettings.vSyncCount=0; Application.targetFrameRate=-1;
        Screen.SetResolution(1280,720,FullScreenMode.Windowed); Time.timeScale=1;
        main=Record(ProfilerCategory.Internal,"Main Thread"); render=Record(ProfilerCategory.Internal,"Render Thread");
        draws=Record(ProfilerCategory.Render,"Draw Calls Count"); batches=Record(ProfilerCategory.Render,"Batches Count");
        setPass=Record(ProfilerCategory.Render,"SetPass Calls Count"); triangles=Record(ProfilerCategory.Render,"Triangles Count");
        vertices=Record(ProfilerCategory.Render,"Vertices Count"); gc=Record(ProfilerCategory.Memory,"GC Allocated In Frame");
        report=new Report {track=track,variant=variant,unity=Application.unityVersion,gpu=SystemInfo.graphicsDeviceName,
            cpu=SystemInfo.processorType,api=SystemInfo.graphicsDeviceType.ToString(),quality=QualitySettings.GetQualityLevel(),
            msaa=QualitySettings.antiAliasing,vSync=QualitySettings.vSyncCount,width=1280,height=720,
            farClip=cameraRig.farClipPlane,fov=cameraRig.fieldOfView,shadowDistance=QualitySettings.shadowDistance};
        runStart=Time.realtimeSinceStartupAsDouble;
        yield return null;
        // One complete untimed traversal warms shader/texture variants, independent of order.
        for(int view=0;view<positions.Length;view++) {
            Configure(view); double start=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-start<1) yield return null;
        }
        for(int repeat=0;repeat<3;repeat++) for(int j=0;j<positions.Length;j++) {
            int view=repeat%2==0 ? j : positions.Length-1-j;
            Configure(view);
            double warm=Time.realtimeSinceStartupAsDouble;
            while(Time.realtimeSinceStartupAsDouble-warm<report.warmup) { FrameTimingManager.CaptureFrameTimings(); yield return null; }
            if(repeat==0) {
                ScreenCapture.CaptureScreenshot(Path.Combine(Path.GetDirectoryName(output),track+"-"+variant+"-view-"+view.ToString("00")+".png"));
                // Exclude screenshot readback from measured frames.
                double captureEnd=Time.realtimeSinceStartupAsDouble+.5;
                while(Time.realtimeSinceStartupAsDouble<captureEnd) yield return null;
            }
            var capture=new Capture {repeat=repeat,view=view,position=cameraRig.transform.position,rotation=cameraRig.transform.rotation};
            double begin=Time.realtimeSinceStartupAsDouble,previous=begin;
            while(Time.realtimeSinceStartupAsDouble-begin<report.sample) {
                FrameTimingManager.CaptureFrameTimings(); yield return null;
                double now=Time.realtimeSinceStartupAsDouble;
                uint n=FrameTimingManager.GetLatestTimings(1,timing);
                capture.frames.Add(new Frame {ms=(now-previous)*1000,mainMs=Ms(main),renderMs=Ms(render),
                    cpuMs=n>0 && timing[0].cpuFrameTime>0 ? timing[0].cpuFrameTime : -1,
                    gpuMs=n>0 && timing[0].gpuFrameTime>0 ? timing[0].gpuFrameTime : -1,
                    draws=Read(draws),batches=Read(batches),setPass=Read(setPass),triangles=Read(triangles),vertices=Read(vertices),
                    gcBytes=Read(gc),allocatedBytes=Profiler.GetTotalAllocatedMemoryLong(),width=Screen.width,height=Screen.height});
                previous=now; frameCount++;
                if(frameCount>120000 || now-runStart>300) {report.captures.Add(capture);Finish(false);yield break;}
            }
            report.captures.Add(capture);
            Debug.Log("TRACK_CAPTURE "+track+" "+variant+" repeat="+repeat+" view="+view+" frames="+capture.frames.Count);
        }
        Finish(true);
    }
    void Configure(int view) {
        car.SetPositionAndRotation(positions[view],rotations[view]);
        cameraRig.transform.SetPositionAndRotation(car.TransformPoint(eye),rotations[view]);
    }
    void Finish(bool complete) {
        report.complete=complete; File.WriteAllText(output,JsonUtility.ToJson(report));
        main.Dispose();render.Dispose();draws.Dispose();batches.Dispose();setPass.Dispose();triangles.Dispose();vertices.Dispose();gc.Dispose();
        Debug.Log("TRACK_BENCHMARK_COMPLETE "+complete+" "+output); Application.Quit(complete?0:2);
    }
}
