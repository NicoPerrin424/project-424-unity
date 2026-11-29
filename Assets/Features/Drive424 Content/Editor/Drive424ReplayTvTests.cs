using System.Collections;
using System.Linq;
using Cinemachine;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object=UnityEngine.Object;
public sealed class Drive424ReplayTvTests
{
    [UnityTest] public IEnumerator PausedReplayChoosesANewNearbyTvShotAfterASeek(){return Verify(0);}
    [UnityTest] public IEnumerator PlayingReplayChoosesANewNearbyTvShotAsTheCarMoves(){return Verify(1);}
    IEnumerator Verify(float speed)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach(var camera in Object.FindObjectsOfType<VRCamera>()){camera.autoInitializeVR=false;camera.forceDeviceTrackingMode=false;}
        foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
        foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
        yield return new EnterPlayMode();
        for(int frame=0;frame<3;frame++)yield return null;
        var source=Object.FindObjectOfType<Perrinn424CarController>();
        var controller=Object.FindObjectOfType<CameraController>();
        var brain=controller.tvCameraSystem.GetComponent<CinemachineBrain>();
        Assert.That(source,Is.Not.Null);Assert.That(controller,Is.Not.Null);
        var pilot=source.GetComponentInChildren<Autopilot>();Assert.That(pilot,Is.Not.Null);
        float ready=Time.realtimeSinceStartup+5;
        while((pilot.recordedLap==null || pilot.recordedLap.samples.Count==0) && Time.realtimeSinceStartup<ready)yield return null;
        var lap=pilot.recordedLap;Assert.That(lap,Is.Not.Null);pilot.enabled=false;
        source.GetComponent<Rigidbody>().isKinematic=true;
        var target=new GameObject("Recorded camera regression target");
        var director=Object.FindObjectOfType<SilverstoneBroadcastDirector>();
        var originalTarget=director.target;var originalClock=director.EvaluationClock;
        var hud=source.GetComponentInChildren<Perrinn424.OnboardHudDisplay>(true);
        Drive424CloneCameraView view=null;
        var cockpit=new Drive424ReplayCockpit(source);cockpit.Follow(source);
        var normalFps=new Perrinn424.FPSCounter();
        try {
            view=Drive424CloneCameraView.Create(source.transform);Time.timeScale=speed;
            string previous=null;
            foreach(int quarter in new[]{0,2,1,3}) {
                target.transform.position=lap.samples[quarter*lap.samples.Count/4].position;
                view.FollowVehicle(target.transform);controller.SetMode(CameraController.Mode.Tv);
                float until=Time.realtimeSinceStartup+1.2f;
                while(Time.realtimeSinceStartup<until){
                    view.FollowVehicle(target.transform);normalFps.Update();cockpit.Tick(new Drive424PairProtocol.State());
                    Assert.That(hud.framesPerSecond.text,Is.EqualTo(normalFps.Current>0?normalFps.Current.ToString("0",System.Globalization.CultureInfo.InvariantCulture):"--"),"Replay and normal HUD use the same one-second FPS averaging cadence");
                    yield return null;
                }
                var clear=brain.ActiveVirtualCamera as CinemachineClearShot;
                Assert.That(clear,Is.Not.Null);
                var best=clear.ChildCameras.Where(c=>c.gameObject.activeInHierarchy).OrderByDescending(c=>c.State.ShotQuality).ThenByDescending(c=>c.Priority).First();
                var active=clear.LiveChild;
                Debug.Log("REPLAY_TV_SELECTION speed="+speed+" quarter="+quarter+" active="+active.Name+" best="+best.Name+" activeDistance="+Vector3.Distance(active.State.FinalPosition,target.transform.position)+" bestDistance="+Vector3.Distance(best.State.FinalPosition,target.transform.position));
                Assert.That(director.target.IsChildOf(target.transform),Is.True,"The selector must track the replay car, not the held source car");
                Assert.That(active,Is.SameAs(director.shots[director.ActiveShotIndex].camera));
                Assert.That(active,Is.SameAs(best),"A distant previous shot must not survive a replay seek or moving-car update.");
                Assert.That(controller.mainCamera.fieldOfView,Is.EqualTo(active.State.Lens.FieldOfView).Within(.01f),"Replay preserves the authored shot lens after selecting the correct camera");
                if(previous!=null)Assert.That(active.Name,Is.Not.EqualTo(previous));previous=active.Name;
            }
        }finally{cockpit.Dispose();view?.Dispose();Object.DestroyImmediate(target);Time.timeScale=1;}
        Assert.That(director.target,Is.SameAs(originalTarget));Assert.That(director.EvaluationClock,Is.SameAs(originalClock));
        yield return new ExitPlayMode();
    }

    [UnityTest] public IEnumerator ReplayTelemetryFollowsSelectionAndRestoresDrivingHistory()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach(var camera in Object.FindObjectsOfType<VRCamera>()){camera.autoInitializeVR=false;camera.forceDeviceTrackingMode=false;}
        foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
        foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
        foreach(var input in Object.FindObjectsOfType<Perrinn424.DynismaInputProvider>(true))input.enabled=false;
        yield return new EnterPlayMode();
        for(int i=0;i<5;i++)yield return null;
        var source=Object.FindObjectOfType<Perrinn424CarController>();
        var integration=Object.FindObjectOfType<Perrinn424.UI.TelemetryUIIntegration>();
        var originalDisplay=integration.telemetryDisplay;var originalTools=integration.telemetryTools;
        var datasetField=typeof(VPTelemetryDisplay).GetFields(System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
            .Single(field=>field.FieldType==typeof(TelemetryDataset));
        var originalDataset=(TelemetryDataset)datasetField.GetValue(originalDisplay);
        var origin=source.transform.position;var rotation=source.transform.rotation;
        var setMode=typeof(Perrinn424.UI.TelemetryUIIntegration).GetMethod("SetMode",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        setMode.Invoke(integration,new object[]{Perrinn424.UI.TelemetryUIIntegration.Mode.Slim});
        Drive424ReplayActors actors=null;
        try {
            actors=new Drive424ReplayActors(source,"telemetry-test");
            for(int frame=0;frame<30;frame++) {
                for(int slot=0;slot<2;slot++) {
                    var state=new Drive424PairProtocol.State {timed=true,sequence=(uint)frame+1,sourceTime=100+frame*.05,
                        simulationRate=1,position=origin+rotation*(Vector3.forward*15+Vector3.right*slot*6),rotation=rotation,
                        throttle=(ushort)(slot==0?7000:2000),gear=2};
                    actors.Feed(new Drive424RecordingData.Frame {at=1000+frame*50,state=state},
                        new Drive424RecordedDriver {id="telemetry-"+slot,slot=slot,name="Replay car "+slot,bot=true,colourId="white"},1000+frame*50);
                }
                actors.Tick(1000+frame*50,false);
                yield return null;
            }
            var selected=actors.SelectedCar.GetComponent<Perrinn424CarController>();
            Assert.That(integration.telemetryDisplay.vehicle,Is.SameAs(selected),"T graphs must sample the followed replay car instead of the parked driver");
            Assert.That(integration.telemetryTools.vehicle,Is.SameAs(selected),"T channel values must follow the same car");
            Assert.That(integration.telemetryTools.writeToCsv,Is.False);Assert.That(integration.telemetryTools.enableTelemetryLog,Is.False);
            Assert.That(selected.GetComponentInChildren<VPTelemetryProvider>(),Is.Not.Null,"Replay needs the suspension, velocity and tyre channel providers");
            Assert.That(selected.GetComponentInChildren<Perrinn424.BatteryTelemetryProvider>(),Is.Not.Null);
            var replayDataset=(TelemetryDataset)datasetField.GetValue(integration.telemetryDisplay);
            Assert.That(replayDataset.count,Is.GreaterThan(2),"The graph must accumulate real physics samples");
            int throttle=selected.telemetry.GetChannelIndex("Throttle");Assert.That(throttle,Is.GreaterThanOrEqualTo(0));
            Assert.That(integration.telemetryDisplay.GetChannelValue(throttle,replayDataset.count-1),Is.GreaterThan(.5f));
            Time.timeScale=0;int frozen=replayDataset.count;
            for(int i=0;i<3;i++){actors.Tick(2450,true);yield return null;}
            Assert.That(replayDataset.count,Is.EqualTo(frozen),"Paused replay adds no duplicate graph samples");
            foreach(var mode in new[]{Perrinn424.UI.TelemetryUIIntegration.Mode.Wide,Perrinn424.UI.TelemetryUIIntegration.Mode.ChannelList,Perrinn424.UI.TelemetryUIIntegration.Mode.Off}) {
                setMode.Invoke(integration,new object[]{mode});
                Assert.That(integration.telemetryDisplay.showDisplay,Is.EqualTo(mode==Perrinn424.UI.TelemetryUIIntegration.Mode.Wide));
                Assert.That(integration.telemetryTools.showChannelList,Is.EqualTo(mode==Perrinn424.UI.TelemetryUIIntegration.Mode.ChannelList));
            }
            integration.telemetryTools.filter="Speed";
            actors.SelectNext();actors.Tick(2450,true);
            Assert.That(integration.telemetryTools.filter,Is.EqualTo("Speed"),"Car switching preserves the selected channel filter");
            Assert.That(integration.telemetryDisplay.vehicle,Is.SameAs(actors.SelectedCar.GetComponent<Perrinn424CarController>()));
            Assert.That(selected.GetComponentInChildren<VPTelemetryProvider>(),Is.Null,"Only the followed car gets the additional telemetry workload");
            actors.Reset();Assert.That(integration.telemetryDisplay.gameObject.activeInHierarchy,Is.False,"A seek gap releases the actor safely");
            actors.Dispose();actors=null;
            Assert.That(integration.telemetryDisplay,Is.SameAs(originalDisplay));Assert.That(integration.telemetryTools,Is.SameAs(originalTools));
            Assert.That(datasetField.GetValue(originalDisplay),Is.SameAs(originalDataset),"Driving graph history survives replay");
            Assert.That(Object.FindObjectsOfType<VPTelemetryDisplay>().Length,Is.EqualTo(1),"No replay display survives close");
            int beforeResume=originalDataset.count;Time.timeScale=1;
            for(int i=0;i<5;i++)yield return null;
            Assert.That(originalDataset.count,Is.GreaterThan(beforeResume),"Normal driving telemetry resumes after replay closes");
        } finally {Time.timeScale=1;actors?.Dispose();}
        yield return new ExitPlayMode();
    }
    [UnityTearDown] public IEnumerator LeavePlayMode(){Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();}
}
