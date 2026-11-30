using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Perrinn.Drive424;
using Perrinn424;
using VehiclePhysics;
using Object=UnityEngine.Object;

// Explicit offline diagnostic: no backend, account, hardware or production Editor writes.
public sealed class SpeedContinuityDiagnosticTests
{
    static readonly string Root=Environment.GetEnvironmentVariable("SPEED_CONTINUITY_OUTPUT");
    [UnityTest,Timeout(90000)] public IEnumerator RecordedStraightMeasuresSpeedAtPhysicsTelemetryAndAudioPhases()
    {
        if(string.IsNullOrEmpty(Root))Assert.Ignore("Explicit local fixture/output required");
        EditorSceneManager.OpenScene("Assets/Scenes/424 Spa Scene.unity");
        yield return new EnterPlayMode();
        yield return null;yield return null;
        var data=Drive424RecordingData.Decode(File.ReadAllBytes(Path.Combine(Root,"spa-1217-anonymized.bin")),"spa-francorchamps");
        var motion=data.Motion;int cursor=0;long start=data.Header.startedAt+1000,at=start,end=data.Header.startedAt+12000;
        var source=Object.FindObjectsOfType<Perrinn424CarController>().First(c=>c.gameObject.scene.name=="424 Spa Scene");
        Drive424ReplayActors actors=null;SpeedContinuityProbe probe=null;
        float oldScale=Time.timeScale;int oldRate=Application.targetFrameRate,oldSync=QualitySettings.vSyncCount;
        bool oldIgnore=LogAssert.ignoreFailingMessages;
        try {
            LogAssert.ignoreFailingMessages=true;AudioListener.volume=0;Application.targetFrameRate=100;QualitySettings.vSyncCount=0;
            actors=new Drive424ReplayActors(source,"recorded-owner",()=>false);Time.timeScale=0;
            var warm=new Dictionary<int,List<int>>();
            while(cursor<motion.Frames.Length && motion.Frames[cursor].at<=start) {
                int i=cursor++;var frame=motion.Frames[i];
                if(!warm.TryGetValue(frame.car,out var list))warm[frame.car]=list=new List<int>();
                list.Add(i);if(list.Count>2)list.RemoveAt(0);
            }
            foreach(int i in warm.Values.SelectMany(x=>x).OrderBy(x=>x)) {
                var frame=motion.Frames[i];if(start-frame.at<=250)actors.Feed(frame,data.Header.drivers[frame.car],start,motion.Next(i),true);
            }
            actors.Rebase(start);actors.Tick(start,true);
            var car=actors.SelectedCar;Assert.That(car,Is.Not.Null);
            probe=car.AddComponent<SpeedContinuityProbe>();probe.Input=car.GetComponent<Drive424PairInput>();probe.Car=car.GetComponent<Perrinn424CarController>();
            probe.Begin=Time.fixedTimeAsDouble;probe.At=at;Time.timeScale=1;
            double wall=Drive424PairClient.Now,playback=start;
            while(at<end && Drive424PairClient.Now-wall<45) {
                yield return null;playback+=Time.deltaTime*1000;at=(long)playback;
                int work=0;
                while(cursor<motion.Frames.Length && motion.Frames[cursor].at<=at && work++<200) {
                    int i=cursor++;var frame=motion.Frames[i];actors.Feed(frame,data.Header.drivers[frame.car],playback,motion.Next(i),true);
                }
                actors.Tick(at,false);probe.At=at;probe.Read("frame");
            }
            Assert.That(at,Is.GreaterThanOrEqualTo(end));Assert.That(probe.Rows.Count,Is.GreaterThan(1000));
        } finally {
            probe?.Save(Path.Combine(Root,"signals.csv"));actors?.Dispose();Time.timeScale=oldScale;
            Application.targetFrameRate=oldRate;QualitySettings.vSyncCount=oldSync;LogAssert.ignoreFailingMessages=oldIgnore;
        }
        yield return new ExitPlayMode();
    }
}
public sealed class SpeedContinuityProbe:VehicleBehaviour
{
    public struct Row {public string phase;public double time,recorded;public float body,point,speed,data,target,raw,rpmFront,rpmRear,torqueFront,torqueRear,frontSlip,rearSlip;public uint sequence;public int updates,transports,recoveries;}
    public readonly List<Row> Rows=new List<Row>(15000);
    public Perrinn424CarController Car;public Drive424PairInput Input;public double Begin;public long At;
    public override void FixedUpdateVehicle()=>Read("fixed");
    public override void UpdateAfterFixedUpdate()=>Read("audio");
    public void Read(string phase)
    {
        if(!Car || !Input || Input.Client==null || Rows.Count>=15000)return;
        var b=Car.GetComponent<Rigidbody>();var custom=Car.data.Get(Channel.Custom);
        Input.TryTrackingTarget(Drive424PairClient.Now,out var target,out _);
        Rows.Add(new Row {phase=phase,time=Time.fixedTimeAsDouble-Begin,recorded=At,
            body=b.velocity.magnitude,point=b.GetPointVelocity(b.position).magnitude,speed=Car.speed,
            data=Car.data.Get(Channel.Vehicle,VehicleData.Speed)/1000f,target=target.velocity.magnitude,
            raw=Input.Client.TrackingState.velocity.magnitude,sequence=Input.TargetSequence,
            
            rpmFront=custom[Perrinn424Data.FrontMguBase+Perrinn424Data.Rpm]/1000f,
            rpmRear=custom[Perrinn424Data.RearMguBase+Perrinn424Data.Rpm]/1000f,
            torqueFront=custom[Perrinn424Data.FrontMguBase+Perrinn424Data.MguTorque]/1000f,
            torqueRear=custom[Perrinn424Data.RearMguBase+Perrinn424Data.MguTorque]/1000f,
            updates=Input.PositionUpdates,transports=Input.TransportUpdates,recoveries=Input.PhysicsRecoveryCount});
    }
    public void Save(string path)
    {
        string N(double n)=>n.ToString("R",CultureInfo.InvariantCulture);
        var lines=new List<string>{"phase,time,recorded,body,point,speed,data,target,raw,rpmFront,rpmRear,torqueFront,torqueRear,sequence,updates,transports,recoveries"};
        foreach(var r in Rows)lines.Add(string.Join(",",r.phase,N(r.time),N(r.recorded),N(r.body),N(r.point),N(r.speed),N(r.data),N(r.target),N(r.raw),N(r.rpmFront),N(r.rpmRear),N(r.torqueFront),N(r.torqueRear),r.sequence,r.updates,r.transports,r.recoveries));
        File.WriteAllLines(path,lines);
    }
}
