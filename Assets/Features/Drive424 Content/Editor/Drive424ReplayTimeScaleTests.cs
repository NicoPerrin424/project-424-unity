#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.Utilities;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics;
using Object=UnityEngine.Object;

public sealed class Drive424ReplayTimeScaleTests
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static void Set(object target,string name,object value)=>target.GetType().GetField(name,Hidden).SetValue(target,value);
    static T Get<T>(object target,string name)=>(T)target.GetType().GetField(name,Hidden).GetValue(target);
    static object Call(object target,string name,params object[] args)=>target.GetType().GetMethod(name,Hidden).Invoke(target,args);
    static Drive424PairProtocol.State State(uint sequence,double time,Vector3 position,Quaternion rotation)=>new Drive424PairProtocol.State {
        timed=true,sequence=sequence,sourceTime=time,simulationRate=1,position=position,rotation=rotation,velocity=rotation*Vector3.forward,gear=2};

    [TestCase(0)] [TestCase(.1f)] [TestCase(.3f)] [TestCase(1)] [TestCase(2)] [TestCase(5)] [TestCase(10)]
    public void RecordedSamplesAreAcceptedAtEveryAuthoredPlaybackSpeed(float speed)
    {
        float previous=Time.timeScale;
        using var peer=Drive424PairClient.CreateRecordingPeer();
        try {
            Time.timeScale=speed;
            Assert.That(peer.AcceptRecording(State(1,100,Vector3.zero,Quaternion.identity),Drive424PairClient.Now,.05),Is.True);
            Assert.That(peer.LatestTimeAnchor.localRate,Is.EqualTo(1),"One Unity simulation second remains one recorded second at any playback speed");
            Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime,peer.Clock,peer.Latest,
                Drive424PairClient.Now,Time.timeAsDouble+.1,peer.LatestTimeAnchor,out float age),Is.True);
            Assert.That(age,Is.EqualTo(.15).Within(.0001));
            Assert.That(peer.AcceptRecording(State(2,100.05,Vector3.zero,Quaternion.identity),Drive424PairClient.Now,.251),Is.False,
                "Slow motion does not relax the recorded age bound");
        } finally {Time.timeScale=previous;}
    }

    [Test] public void LoadedRecordingFreshnessUsesSimulationTimeInsteadOfWallTime()
    {
        float previous=Time.timeScale;Time.timeScale=.1f;
        using var peer=Drive424PairClient.CreateRecordingPeer();
        try {
            double now=Drive424PairClient.Now;
            Assert.That(peer.AcceptRecording(State(1,100,Vector3.zero,Quaternion.identity),now-1,0),Is.True);
            Assert.That(peer.AcceptRecording(State(2,100.05,Vector3.forward*.05f,Quaternion.identity),now-.95,0),Is.True);
            Assert.That(peer.HasFreshSnapshot,Is.True,"No playback time has elapsed during the simulated wall-time stall");
            Assert.That(Drive424PairTargetPrediction.TryPredict(peer,Drive424PairClockMode.PhysicsStepTime,now,Time.timeAsDouble,
                out _,out _,out _,out _,out var failure),Is.True,failure.ToString());
            Assert.That(Drive424PairTargetPrediction.TryPredict(peer,Drive424PairClockMode.PhysicsStepTime,now,Time.timeAsDouble+.251,
                out _,out _,out _,out _,out failure),Is.False,"Recorded prediction still expires after 250 ms of simulation time");
        } finally {Time.timeScale=previous;}
    }

    [Test] public void RebasingPlaybackCannotRenewARejectedTrackingReference()
    {
        float previous=Time.timeScale;Time.timeScale=1;
        using var peer=Drive424PairClient.CreateRecordingPeer();
        try {
            double now=Drive424PairClient.Now;
            Assert.That(peer.AcceptRecording(State(1,100,Vector3.zero,Quaternion.identity),now,0),Is.True);
            Assert.That(peer.AcceptRecording(State(2,100.05,Vector3.forward*.05f,Quaternion.identity),now+.05,0),Is.True);
            double accepted=peer.TrackingReceivedAt;
            Assert.That(peer.AcceptRecording(State(3,100.1,Vector3.forward*10000,Quaternion.identity),now+.1,0),Is.True);
            Assert.That(peer.TrackingState.sequence,Is.EqualTo(2));
            Assert.That(peer.RebaseRecording(now+.4,.1),Is.True);
            Assert.That(peer.TrackingReceivedAt,Is.EqualTo(accepted),"Only an accepted motion reference may be kept fresh");
        } finally {Time.timeScale=previous;}
    }

    static void Speed(TimeScaleController controller,float value)
    {
        for(int i=0;i<8 && controller.TimeScale!=value;i++)Call(controller,controller.TimeScale<value?"NextTimeScale":"PreviousTimeScale");
        Assert.That(controller.TimeScale,Is.EqualTo(value));
    }
    static Drive424RecordingData Recording(long start,Vector3 origin,Quaternion rotation,int sampleOffset=0)
    {
        var data=new Drive424RecordingData();
        var drivers=Enumerable.Range(0,2).Select(slot=>new Drive424RecordedDriver {
            id="speed-car-"+slot,slot=slot,name="Replay car "+slot,bot=true,colourId="white"}).ToArray();
        var frames=new List<Drive424RecordingData.Frame>();
        for(int sample=0;sample<1200;sample++)for(int slot=0;slot<2;slot++) {
            var position=origin+rotation*(Vector3.forward*((sample+sampleOffset)*.05f-15)+Vector3.right*slot*5);
            frames.Add(new Drive424RecordingData.Frame {at=start+sample*50,car=slot,state=State((uint)(sample+sampleOffset)+1,100+(sample+sampleOffset)*.05,position,rotation)});
        }
        typeof(Drive424RecordingData).GetProperty("Header").SetValue(data,new Drive424RecordingData.Metadata {
            version=1,id="speed-fixture",trackId="silverstone",startedAt=start,endedAt=start+60000,drivers=drivers});
        typeof(Drive424RecordingData).GetProperty("Frames").SetValue(data,frames.ToArray());
        return data;
    }
    static void Capture(string name)
    {
        string output=Environment.GetEnvironmentVariable("DRIVE424_REPLAY_SPEED_PROOF");if(string.IsNullOrEmpty(output))return;
        Directory.CreateDirectory(output);
        var camera=Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>().mainCamera;
        var image=new RenderTexture(1280,720,24);var prior=camera.targetTexture;var active=RenderTexture.active;
        try {
            camera.targetTexture=image;camera.Render();RenderTexture.active=image;
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();
            File.WriteAllBytes(Path.Combine(output,name+".png"),pixels.EncodeToPNG());Object.Destroy(pixels);
        } finally {camera.targetTexture=prior;RenderTexture.active=active;Object.Destroy(image);}
    }

    [UnityTest,Timeout(90000)] public IEnumerator ShiftArrowSpeedChangesKeepReplayCarsVisibleAndPreservePauseAndSeeking()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach(var camera in Object.FindObjectsOfType<VRCamera>()){camera.autoInitializeVR=false;camera.forceDeviceTrackingMode=false;}
        foreach(var behaviour in Object.FindObjectsOfType<MonoBehaviour>())
            if(behaviour.GetType().Name=="MotionSystemsPlatform" || behaviour.GetType().Name=="TelemetryLapWriter" || behaviour.GetType().Name=="DynismaInputProvider")behaviour.enabled=false;
        yield return new EnterPlayMode();
        for(int i=0;i<3;i++)yield return null;
        var source=Object.FindObjectOfType<Perrinn424CarController>();
        var controller=Object.FindObjectOfType<TimeScaleController>();Assert.That(controller,Is.Not.Null);
        Speed(controller,1);
        var canvas=new GameObject("Replay speed test canvas",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster));
        canvas.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
        var host=new GameObject("Replay speed test runtime");var runtime=host.AddComponent<Drive424ReplayRuntime>();
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),start=now/86400000*86400000+12*3600000;
        var access=new Drive424RecordingAccess {version=1,accountUid="speed-test",trackId="silverstone",token="test.scoped",expiresAt=now+60000,
            indexUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
            chunkUrl="https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk"};
        Drive424RecordingAccess.SetEditorAccess(access,"speed-test","silverstone");
        Set(runtime,"oldTime",Time.timeScale);
        IEnumerator NoNetwork(string url,string body,int maximum,Action<byte[]> complete){while(true)yield return null;}
        Set(runtime,"recordingDownloadForTests",(Func<string,string,int,Action<byte[]>,IEnumerator>)NoNetwork);
        try {
            Call(runtime,"Begin",source,canvas.transform);Call(runtime,"CancelLoad");Set(runtime,"indexDeadline",0d);
            var data=Recording(start,source.transform.position,source.transform.rotation);
            var part=new Drive424RecordingPart {id=data.Header.id,startedAt=start,endedAt=start+60000};
            var index=new Drive424RecordingIndex {version=1,trackId="silverstone",parts=new[]{part}};
            Set(runtime,"hour",start/86400000*86400000);Set(runtime,"index",index);
            Get<Dictionary<long,Drive424RecordingIndex>>(runtime,"hours")[start/3600000*3600000]=index;
            Get<Dictionary<string,Drive424RecordingData>>(runtime,"cache")[part.id]=data;
            Set(runtime,"loading",runtime.StartCoroutine((IEnumerator)Call(runtime,"LoadAt",start+30000,false,false)));
            for(int i=0;i<30 && Get<Coroutine>(runtime,"loading")!=null;i++)yield return null;
            Assert.That(Get<Coroutine>(runtime,"loading"),Is.Null);
            var actors=Get<Drive424ReplayActors>(runtime,"actors");Assert.That(actors.Count,Is.EqualTo(2));
            Call(runtime,"Toggle");yield return null;
            Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>().SetMode(Perrinn424.CameraSystem.CameraController.Mode.SmoothFollow);
            Speed(controller,.1f);
            double before=Get<double>(runtime,"at"),simulationBefore=Time.timeAsDouble;
            double until=Time.realtimeSinceStartupAsDouble+.85;
            while(Time.realtimeSinceStartupAsDouble<until) {
                yield return null;
            }
            Capture("slow-motion");
            Assert.That(Get<double>(runtime,"at")-before,Is.EqualTo((Time.timeAsDouble-simulationBefore)*1000).Within(1),"Replay time must slow with the physics clock");
            Assert.That(actors.Count,Is.EqualTo(2));
            Assert.That(actors.SelectedCar.GetComponent<Drive424PairInput>().PresentationVisible,Is.True,"A recording must not expire after 250 ms of wall time in slow motion");
            Assert.That(actors.SelectedCar.GetComponentsInChildren<Renderer>().Any(renderer=>renderer.enabled),Is.True);
            foreach(float speed in new[]{.3f,1,2,5,10}) {
                Speed(controller,speed);before=Get<double>(runtime,"at");simulationBefore=Time.timeAsDouble;
                for(int i=0;i<6;i++)yield return null;
                Assert.That(Get<double>(runtime,"at")-before,Is.EqualTo((Time.timeAsDouble-simulationBefore)*1000).Within(1));
                Assert.That(actors.SelectedCar.GetComponent<Drive424PairInput>().PresentationVisible,Is.True,"speed="+speed);
            }
            Speed(controller,1);before=Get<double>(runtime,"at");simulationBefore=Time.timeAsDouble;
            System.Threading.Thread.Sleep(140);yield return null;yield return null;
            Assert.That(Get<double>(runtime,"at")-before,Is.EqualTo((Time.timeAsDouble-simulationBefore)*1000).Within(1),
                "A frame hitch cannot advance replay and physical motion by different amounts");
            Speed(controller,.3f);Call(runtime,"Toggle");before=Get<double>(runtime,"at");
            Speed(controller,.1f);
            for(int i=0;i<3;i++)yield return null;
            Assert.That(Time.timeScale,Is.Zero,"Changing selected speed cannot restart a paused replay");
            Assert.That(Get<double>(runtime,"at"),Is.EqualTo(before));
            Call(runtime,"Toggle");Assert.That(Time.timeScale,Is.EqualTo(.1f));
            Call(runtime,"Seek",start+35000L);
            Speed(controller,.3f);Assert.That(Time.timeScale,Is.Zero,"A speed shortcut cannot unpause a pending seek/load");
            for(int i=0;i<45 && (Get<Coroutine>(runtime,"loading")!=null || Get<long?>(runtime,"pendingSeek").HasValue);i++)yield return null;
            Assert.That(Time.timeScale,Is.EqualTo(.3f),"Seek completion retains the newly selected speed");
            var nextData=Recording(start+60000,source.transform.position,source.transform.rotation,1200);
            nextData.Header.id="speed-next";
            var nextPart=new Drive424RecordingPart {id=nextData.Header.id,startedAt=start+60000,endedAt=start+120000};
            index.parts=new[]{part,nextPart};
            Get<Dictionary<string,Drive424RecordingData>>(runtime,"cache")[nextPart.id]=nextData;
            Set(runtime,"loading",runtime.StartCoroutine((IEnumerator)Call(runtime,"LoadAt",nextPart.startedAt,true,true)));
            for(int i=0;i<30 && Get<Coroutine>(runtime,"loading")!=null;i++)yield return null;
            Assert.That(Time.timeScale,Is.EqualTo(.3f),"Advancing into the next segment retains replay speed");
            Assert.That(actors.Count,Is.EqualTo(2),"Continuous seats survive the recording boundary");
            Speed(controller,0);before=Get<double>(runtime,"at");
            for(int i=0;i<3;i++)yield return null;
            Assert.That(Get<double>(runtime,"at"),Is.EqualTo(before));
            Speed(controller,.1f);yield return null;
            Assert.That(Get<double>(runtime,"at"),Is.GreaterThan(before),"Shift+Up resumes a zero-speed replay");
            Speed(controller,0);Call(runtime,"Toggle");Assert.That(Time.timeScale,Is.EqualTo(.1f),"Play resumes the previous positive speed");
            runtime.Close();
            Assert.That(source.GetComponentInChildren<MGUAudioUpdater>(true).gameObject.activeSelf,Is.True,"Closing replay restores the driving audio hierarchy");
            Speed(controller,.3f);Assert.That(Time.timeScale,Is.EqualTo(.3f),"Closing removes the replay's speed callback");
        } finally {
            if(runtime)runtime.Close();Drive424RecordingAccess.ClearEditorAccess(access);Object.Destroy(canvas);Speed(controller,1);
        }
        yield return new ExitPlayMode();
    }
    [UnityTearDown] public IEnumerator LeavePlayMode(){Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();}
}
#endif
