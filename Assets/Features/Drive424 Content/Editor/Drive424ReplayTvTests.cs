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
    [UnityTearDown] public IEnumerator LeavePlayMode(){Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();}
}
