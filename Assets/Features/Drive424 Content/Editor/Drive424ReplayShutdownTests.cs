#if UNITY_EDITOR
using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics;

public class Drive424ReplayShutdownTests
{
    const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    static void Set(Drive424ReplayRuntime runtime,string name,object value) => typeof(Drive424ReplayRuntime).GetField(name,Instance).SetValue(runtime,value);
    static object Get(Drive424ReplayRuntime runtime,string name) => typeof(Drive424ReplayRuntime).GetField(name,Instance).GetValue(runtime);
    [UnityTest] public IEnumerator StopPlayModeWithAPausedReplayAndOpenDatePicker() => Stop("paused");
    [UnityTest] public IEnumerator StopPlayModeWithAPlayingReplayCar() => Stop("playing");
    [UnityTest] public IEnumerator StopPlayModeWithAPendingRecordingDownload() => Stop("loading");
    [UnityTest] public IEnumerator StopPlayModeWithAPausedReplayAgain() => Stop("paused");
    IEnumerator Stop(string mode)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach(var camera in UnityEngine.Object.FindObjectsOfType<VRCamera>()){camera.autoInitializeVR=false;camera.forceDeviceTrackingMode=false;}
        foreach(var behaviour in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            if(behaviour.GetType().Name=="MotionSystemsPlatform" || behaviour.GetType().Name=="TelemetryLapWriter")behaviour.enabled=false;
        foreach(var provider in UnityEngine.Object.FindObjectsOfType<DynismaInputProvider>())provider.enabled=false;
        yield return new EnterPlayMode();
        yield return null;
        {
        var source=UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        Assert.That(source,Is.Not.Null,"Driving car exists");
        var body=source.GetComponent<Rigidbody>();Assert.That(body,Is.Not.Null,"Driving car owns its rigidbody");
        body.velocity=Vector3.zero;body.angularVelocity=Vector3.zero;
        var canvasObject=new GameObject("Replay shutdown canvas",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
        Assert.That(canvasObject,Is.Not.Null,"Replay canvas host exists");
        var canvas=canvasObject.GetComponent<UnityEngine.Canvas>();
        if(!canvas)canvas=canvasObject.AddComponent<UnityEngine.Canvas>();
        Assert.That(canvas,Is.Not.Null,"Replay fixture requires an active Unity Canvas");
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        if(!UnityEngine.EventSystems.EventSystem.current)new GameObject("Replay shutdown events",typeof(UnityEngine.EventSystems.EventSystem));
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var access=new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version=1,accountUid="stop-test",trackId="silverstone",token="test.scoped",expiresAt=now+60000,
            indexUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
            chunkUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk"};
        Drive424RecordingAccess.SetEditorAccess(access,"stop-test","silverstone");
        var host=new GameObject("Replay shutdown regression");var runtime=host.AddComponent<Drive424ReplayRuntime>();
        Set(runtime,"oldTime",Time.timeScale);
        typeof(Drive424ReplayRuntime).GetField("active",Static).SetValue(null,runtime);
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start(1);
        IEnumerator Download(string url,string json,int maximum,Action<byte[]> complete)
        {
            using(var request=UnityWebRequest.Get("http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/pending")) {
                request.timeout=10;Set(runtime,"request",request);
                yield return request.SendWebRequest();
            }
        }
        Set(runtime,"recordingDownloadForTests",(Func<string,string,int,Action<byte[]>,IEnumerator>)Download);
        try {typeof(Drive424ReplayRuntime).GetMethod("Begin",Instance).Invoke(runtime,new object[]{source,canvas.transform});}
        catch(TargetInvocationException error){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();throw;}
        double downloadDeadline=EditorApplication.timeSinceStartup+2;
        while(Get(runtime,"request")==null && EditorApplication.timeSinceStartup<downloadDeadline)yield return null;
        Assert.That(Get(runtime,"request"),Is.Not.Null,"Replay has a pending local download before stopping");
        var actors=(Drive424ReplayActors)Get(runtime,"actors");
        if(mode!="loading") {
            for(int i=0;i<2;i++)actors.Feed(new Drive424RecordingData.Frame {at=now-50+i*50,state=new Drive424PairProtocol.State {
                timed=true,sequence=(uint)i+1,sourceTime=100+i*.05,simulationRate=1,rotation=Quaternion.identity,
                position=source.transform.position+Vector3.forward*10,gear=1}},
                new Drive424RecordedDriver {id="car",slot=0,name="Replay car",bot=true,colourId="white"},now);
            actors.Tick(now,true);
            Assert.That(actors.SelectedCar,Is.Not.Null);
        }
        if(mode=="paused") {
            yield return null; // The overview request can start before the newly created dropdown has awakened.
            var root=canvas.transform.Find("Replay timeline");root.GetComponentInChildren<Dropdown>().Show();
            yield return null;
        }
        Set(runtime,"playing",mode=="playing");Time.timeScale=mode=="playing"?1:0;
        SessionState.SetBool("ReplayStopObserved",false);
        void Exit(PlayModeStateChange state) {
            if(state!=PlayModeStateChange.ExitingPlayMode)return;
            SessionState.SetBool("ReplayStopObserved",true);
            SessionState.SetBool("ReplayStopClosed",(bool)Get(runtime,"closed"));
            var root=canvas?canvas.transform.Find("Replay timeline"):null;
            SessionState.SetBool("ReplayStopUiInactive",!root || !root.gameObject.activeInHierarchy);
            SessionState.SetBool("ReplayStopDownloadCancelled",Get(runtime,"request")==null && Get(runtime,"loading")==null && Get(runtime,"indexing")==null);
            SessionState.SetBool("ReplayStopActorsRemoved",actors.Count==0);
            EditorApplication.playModeStateChanged-=Exit;listener.Stop();Drive424RecordingAccess.ClearEditorAccess(access);
        }
        EditorApplication.playModeStateChanged+=Exit;
        yield return new ExitPlayMode();
        }
        Assert.That(SessionState.GetBool("ReplayStopObserved",false),Is.True);
        Assert.That(SessionState.GetBool("ReplayStopClosed",false),Is.True,"Replay must close at ExitingPlayMode, before Unity's final layout pass");
        Assert.That(SessionState.GetBool("ReplayStopUiInactive",false),Is.True,"The timeline and date popup must stop participating in layout immediately");
        Assert.That(SessionState.GetBool("ReplayStopDownloadCancelled",false),Is.True,"Pending replay work must end before scene teardown");
        Assert.That(SessionState.GetBool("ReplayStopActorsRemoved",false),Is.True);
    }
}
#endif
