using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

// Investigation only: reads an anonymized local D4R1 fixture, never joins a session or requests cloud data.
public sealed class Drive424SpaReplayDiagnosticTests
{
    static readonly string Root=Environment.GetEnvironmentVariable("SPA_REPLAY_DIAGNOSTIC");
    static string Mode=>"production";
    [SetUp] public void RequireLocalFixture() {if(string.IsNullOrEmpty(Root))Assert.Ignore("Requires an explicit local anonymized Spa fixture");}
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static Drive424RecordingData Data()=>Drive424RecordingData.Decode(File.ReadAllBytes(Path.Combine(Root,"spa-1217-anonymized.bin")),"spa-francorchamps");
    static object Get(object o,string name)=>o.GetType().GetField(name,Private).GetValue(o);
    static void Set(object o,string name,object value)=>o.GetType().GetField(name,Private).SetValue(o,value);
    static string N(double x)=>x.ToString("R",CultureInfo.InvariantCulture);
    static Drive424RecordingData.Frame[] Human(Drive424RecordingData data)=>data.Frames.Where(f=>!data.Header.drivers[f.car].bot).ToArray();
    static Drive424TrackingTarget Interpolate(Drive424RecordingData.Frame[] frames,long time,out bool gap)
    {
        int i=Array.FindLastIndex(frames,x=>x.at<=time);i=Math.Max(0,Math.Min(frames.Length-2,i));
        var a=frames[i];var b=frames[i+1];float dt=(b.at-a.at)*.001f;
        // Do not bridge source resets, implausible relocations or more than 250 ms of absent motion.
        gap=dt<=0 || dt>.25f || b.state.sourceTime<=a.state.sourceTime
            || Vector3.Distance(a.state.position,b.state.position)>.5f+150*dt;
        float t=gap?0:Mathf.Clamp01((time-a.at)/(float)(b.at-a.at));
        return new Drive424TrackingTarget {position=Vector3.Lerp(a.state.position,b.state.position,t),
            rotation=Quaternion.Slerp(a.state.rotation,b.state.rotation,t),velocity=Vector3.Lerp(a.state.velocity,b.state.velocity,t),
            angularVelocity=Vector3.Lerp(a.state.angularVelocity,b.state.angularVelocity,t)};
    }
    static Drive424RecordingData.Frame[] SourceAligned(Drive424RecordingData.Frame[] frames)
    {
        // Test-only clock mapping over this bounded, monotonic, rate-one recording.
        // A production implementation needs per-identity continuity across minute boundaries/rate changes.
        Assert.That(frames.All(f=>Mathf.Abs(f.state.simulationRate-1)<.0001f),Is.True);
        var offsets=frames.Select(f=>f.at-f.state.sourceTime*1000-f.state.poseAge*1000).OrderBy(x=>x).ToArray();
        double offset=offsets[offsets.Length/2];
        return frames.Select(f=>new Drive424RecordingData.Frame {at=(long)Math.Round(f.state.sourceTime*1000+offset),car=f.car,state=f.state}).ToArray();
    }
    [Test] public void RecordedAccidentMeasuresGapsTrackingRejectionsAndReferenceResets()
    {
        Assert.That(Root,Is.Not.Null.And.Not.Empty,"Set SPA_REPLAY_DIAGNOSTIC to the private local evidence directory");
        var data=Data();var frames=Human(data);Assert.That(data.Frames.Length,Is.EqualTo(5495));
        float old=Time.timeScale;Time.timeScale=1;
        var rows=new List<string>{"seconds,receiptGapMs,sourceGapMs,sequence,trackingSequence,epoch,accepted,positionX,positionY,positionZ,pitch,yaw,roll,angularSpeed,velocity,extrapolationCorrectionM,extrapolationCorrectionDeg"};
        int rejected=0,resets=0;double now=Drive424PairClient.Now;
        using(var peer=Drive424PairClient.CreateRecordingPeer())try {
            for(int i=0;i<frames.Length;i++) {
                var f=frames[i];var state=f.state;uint epoch=peer.ReferenceEpoch;
                bool ok=peer.AcceptRecording(state,now+(f.at-data.Header.startedAt)*.001,state.poseAge);
                Assert.That(ok,Is.True,"Recorded sequence acceptance");
                bool tracked=peer.TrackingState.sequence==state.sequence;if(!tracked)rejected++;
                if(peer.ReferenceEpoch!=epoch)resets++;
                var previous=i>0?frames[i-1]:f;float dt=(float)(state.sourceTime-previous.state.sourceTime);
                var v=state.rotation.eulerAngles;var predicted=previous.state.position+previous.state.velocity*Mathf.Max(0,dt);
                var q=Quaternion.AngleAxis(previous.state.angularVelocity.magnitude*Mathf.Max(0,dt)*Mathf.Rad2Deg,previous.state.angularVelocity.normalized)*previous.state.rotation;
                rows.Add(string.Join(",",N((f.at-data.Header.startedAt)*.001),f.at-previous.at,N(dt*1000),state.sequence,peer.TrackingState.sequence,peer.ReferenceEpoch,tracked?1:0,
                    N(state.position.x),N(state.position.y),N(state.position.z),N(Mathf.DeltaAngle(0,v.x)),N(v.y),N(Mathf.DeltaAngle(0,v.z)),N(state.angularVelocity.magnitude),N(state.velocity.magnitude),N(Vector3.Distance(predicted,state.position)),N(Quaternion.Angle(q,state.rotation))));
            }
        } finally {Time.timeScale=old;}
        File.WriteAllLines(Path.Combine(Root,"source-tracking.csv"),rows);
        TestContext.WriteLine("Human samples="+frames.Length+" tracking rejections="+rejected+" relocations="+resets);
        // Characterization, not an assertion that current replay quality is acceptable.
        Assert.That(frames.Any(f=>Mathf.Abs(Mathf.DeltaAngle(0,f.state.rotation.eulerAngles.z))>60),Is.True,"Fixture contains the recorded rollover");
    }
    [UnityTest,Timeout(180000)] public IEnumerator SpaAccidentRunsProductionReplayActorsAndMeasuresPhysicsCorrections()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Spa Scene.unity",OpenSceneMode.Single);
        yield return new EnterPlayMode();
        Drive424ReplayActors actors=null;
        var rows=new List<string>{"seconds,frameMs,carId,sequence,trackingSequence,epoch,physicsRecovery,physicsRecoveryAxes,positionUpdates,level,predicted,coasting,bodyX,bodyY,bodyZ,pitch,yaw,roll,recordedX,recordedY,recordedZ,recordedPitch,recordedYaw,recordedRoll,positionErrorM,rotationErrorDeg,bodyStepM,bodyStepDeg,fixtureGap"};
        var data=Data();var playback=data.Motion;var playbackFrames=playback.Frames;var human=SourceAligned(Human(data));int cursor=0;long start=data.Header.startedAt+1000,end=data.Header.startedAt+24000;
        int oldRate=Application.targetFrameRate,oldVsync=QualitySettings.vSyncCount;Application.targetFrameRate=90;QualitySettings.vSyncCount=0;
        float oldTime=Time.timeScale;bool oldIgnore=LogAssert.ignoreFailingMessages;
        var recoveries=new Dictionary<int,int>();var last=new Dictionary<int,(Vector3,Quaternion)>();
        int frameCount=0;double begin=0;double playbackAt=start;long at=start;
        try {
            LogAssert.ignoreFailingMessages=true;
            AudioListener.volume=0;
            yield return null;yield return null;
            var source=Object.FindObjectsOfType<Perrinn424CarController>().First(x=>x.gameObject.scene.name=="424 Spa Scene");
            // Disable only outputs/control paths that could acquire hardware or join a live session.
            foreach(var b in source.GetComponentsInChildren<MonoBehaviour>(true))
                if(b && (b.GetType().Name.Contains("LiveRuntime") || b.GetType().Name.Contains("PairRuntime")))b.enabled=false;
            actors=new Drive424ReplayActors(source,"recorded-owner",()=>false);
            Time.timeScale=0;
            var warm=new Dictionary<int,List<Drive424RecordingData.Frame>>();
            while(cursor<playbackFrames.Length && playbackFrames[cursor].at<=start) {
                var f=playbackFrames[cursor++];int slot=data.Header.drivers[f.car].slot;
                if(!warm.ContainsKey(slot))warm[slot]=new List<Drive424RecordingData.Frame>();
                warm[slot].Add(f);if(warm[slot].Count>2)warm[slot].RemoveAt(0);
            }
            foreach(var f in warm.Values.SelectMany(v=>v).OrderBy(f=>f.at))if(start-f.at<=250)actors.Feed(f,data.Header.drivers[f.car],start,playback.Next(Array.FindIndex(playbackFrames,x=>x.car==f.car && x.state.sequence==f.state.sequence)),true);
            actors.Rebase(start);actors.Tick(start,true);
            Assert.That(actors.Count,Is.EqualTo(9));
            begin=Time.realtimeSinceStartupAsDouble;Time.timeScale=1;
            var dictionary=(IDictionary)Get(actors,"actors");
            var camera=Object.FindObjectsOfType<Camera>().FirstOrDefault(c=>c.enabled && c.targetTexture==null);
            var aligned=data.Frames.GroupBy(f=>f.car).ToDictionary(g=>g.Key,g=>SourceAligned(g.ToArray()));
            var selectedBySlot=data.Header.drivers.Select((d,i)=>new {d.slot,car=i}).ToDictionary(x=>x.slot,x=>x.car);
            int shot=0;
            while(at<end && Time.realtimeSinceStartupAsDouble-begin<75) {
                yield return null;
                // Match runtime's one 100 ms-capped advance and 200-frame drain per Update.
                playbackAt+=Time.deltaTime*1000;at=(long)playbackAt;int work=0;
                while(cursor<playbackFrames.Length && playbackFrames[cursor].at<=at && work++<200) {
                    int index=cursor++;var f=playbackFrames[index];actors.Feed(f,data.Header.drivers[f.car],playbackAt,playback.Next(index),true);
                }
                actors.Tick(at,false);
                frameCount++;
                foreach(DictionaryEntry entry in dictionary) {
                    var actor=entry.Value;var type=actor.GetType();
                    var clone=(Drive424PairClone)type.GetField("Clone").GetValue(actor);
                    var peer=(Drive424PairClient)type.GetField("Peer").GetValue(actor);
                    var driver=(Drive424RecordedDriver)type.GetField("Driver").GetValue(actor);
                    if(clone==null)continue;
                    int slot=driver.slot;recoveries.TryGetValue(slot,out int before);int count=clone.Input.PhysicsRecoveryCount;
                    recoveries[slot]=count;
                    var body=clone.Root.GetComponent<Rigidbody>();
                    var e=body.rotation.eulerAngles;
                    var reference=Interpolate(human,at,out bool gap);var r=reference.rotation.eulerAngles;
                    bool hasPrior=last.TryGetValue(slot,out var prior);float step=!hasPrior?0:Vector3.Distance(body.position,prior.Item1);
                    float turn=!hasPrior?0:Quaternion.Angle(body.rotation,prior.Item2);last[slot]=(body.position,body.rotation);
                    if(slot==0 || count>before)rows.Add(string.Join(",",N((at-data.Header.startedAt)*.001),N(Time.unscaledDeltaTime*1000),slot,peer.Latest.sequence,peer.TrackingState.sequence,peer.ReferenceEpoch,
                        count,clone.Input.LastPhysicsRecoveryAxes.ToString().Replace(", ","|"),clone.Input.PositionUpdates,clone.Detail.Level,clone.Detail.PredictionValid?1:0,clone.Detail.Coasting?1:0,
                        N(body.position.x),N(body.position.y),N(body.position.z),N(Mathf.DeltaAngle(0,e.x)),N(e.y),N(Mathf.DeltaAngle(0,e.z)),
                        N(reference.position.x),N(reference.position.y),N(reference.position.z),N(Mathf.DeltaAngle(0,r.x)),N(r.y),N(Mathf.DeltaAngle(0,r.z)),
                        N(Vector3.Distance(body.position,reference.position)),N(Quaternion.Angle(body.rotation,reference.rotation)),N(step),N(turn),gap?1:0));
                }
                if(Environment.GetEnvironmentVariable("SPA_REPLAY_CAPTURE")=="1" && camera && shot<4 && at-start>new[]{4000,8000,12000,18000}[shot]) {
                    var rt=new RenderTexture(960,540,24);var prior=camera.targetTexture;var active=RenderTexture.active;
                    try {camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;var tex=new Texture2D(960,540,TextureFormat.RGB24,false);
                        tex.ReadPixels(new Rect(0,0,960,540),0,0);tex.Apply();File.WriteAllBytes(Path.Combine(Root,"unity-"+Mode+"-"+shot+".png"),tex.EncodeToPNG());Object.Destroy(tex);
                    } finally {camera.targetTexture=prior;RenderTexture.active=active;Object.Destroy(rt);}shot++;
                }
            }
            Assert.That(at,Is.GreaterThanOrEqualTo(end),"Bounded test must finish the requested sequence");
            Assert.That(frameCount,Is.GreaterThan(100));
            TestContext.WriteLine(Mode+" replay frames="+frameCount+" recovery counts by slot="+string.Join(",",recoveries.Select(p=>p.Key+":"+p.Value)));
        } finally {
            File.WriteAllLines(Path.Combine(Root,"unity-"+Mode+".csv"),rows);
            actors?.Dispose();Application.targetFrameRate=oldRate;QualitySettings.vSyncCount=oldVsync;Time.timeScale=oldTime;LogAssert.ignoreFailingMessages=oldIgnore;
        }
        yield return new ExitPlayMode();
    }
    [Test] public void FullPoseInterpolationMatchesEveryContinuousSampleAndBoundsMissingHistory()
    {
        var frames=SourceAligned(Human(Data()));int tested=0,gaps=0;
        for(int i=0;i<frames.Length-1;i++) {
            var pose=Interpolate(frames,frames[i].at,out bool gap);if(gap){gaps++;continue;}
            // Duplicated receipt times have no duration and are intentionally treated as a gap.
            Assert.That(Vector3.Distance(pose.position,frames[i].state.position),Is.LessThan(.001f));
            Assert.That(Quaternion.Angle(pose.rotation,frames[i].state.rotation),Is.LessThan(.1f));
            long mid=(frames[i].at+frames[i+1].at)/2;var middle=Interpolate(frames,mid,out _);
            Assert.That(Vector3.Distance(middle.position,frames[i].state.position),Is.LessThanOrEqualTo(Vector3.Distance(frames[i].state.position,frames[i+1].state.position)+.001f));tested++;
        }
        TestContext.WriteLine("Continuous full-pose interpolation spans="+tested+" guarded missing/reset spans="+gaps);
        Assert.That(tested,Is.GreaterThan(400));Assert.That(gaps,Is.GreaterThan(0));
    }
}
