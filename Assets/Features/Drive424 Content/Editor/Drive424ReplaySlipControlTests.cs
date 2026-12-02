using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.SpeedEstimatorSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

public sealed class Drive424ReplaySlipControlTests
{
    Perrinn424CarController source;
    Drive424ReplayActors actors;
    Vector3 origin;
    Quaternion rotation;
    double begin;
    uint sequence;
    bool brake;
    static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [UnitySetUp] public IEnumerator OpenCircuit()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach(var camera in Object.FindObjectsOfType<VRCamera>())
        {camera.autoInitializeVR=false;camera.forceDeviceTrackingMode=false;}
        foreach(var platform in Object.FindObjectsOfType<MotionSystemsPlatform>(true))platform.enabled=false;
        foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
        foreach(var input in Object.FindObjectsOfType<DynismaInputProvider>(true))input.enabled=false;
        yield return new EnterPlayMode();
        for(int i=0;i<5;i++)yield return null;
        source=Object.FindObjectOfType<Perrinn424CarController>();
        origin=source.transform.position;rotation=source.transform.rotation;
        begin=Time.timeAsDouble;sequence=0;brake=false;
    }

    void Feed(int cars=2)
    {
        double elapsed=Time.timeAsDouble-begin;
        long at=1000+(long)(elapsed*1000);
        for(int slot=0;slot<cars;slot++)
        {
            var state=new Drive424PairProtocol.State {timed=true,sequence=++sequence,sourceTime=100+elapsed,
                simulationRate=1,position=origin+rotation*(Vector3.forward*(15+(float)elapsed*25)+Vector3.right*slot*6),
                rotation=rotation,velocity=rotation*Vector3.forward*25,throttle=(ushort)(brake?0:7000),
                brake=(ushort)(brake?3500:0),gear=2};
            actors.Feed(new Drive424RecordingData.Frame {at=at,state=state},
                new Drive424RecordedDriver {id="slip-"+slot,slot=slot,name="Replay car "+slot,bot=true,colourId="white"},at);
        }
        actors.Tick(at,Time.timeScale==0);
    }

    IEnumerator RunFor(float seconds,int cars=2)
    {
        double end=Time.timeAsDouble+seconds;
        float deadline=Time.realtimeSinceStartup+15;
        while(Time.timeAsDouble<end && Time.realtimeSinceStartup<deadline)
        {Feed(cars);yield return null;}
        Assert.That(Time.timeAsDouble,Is.GreaterThanOrEqualTo(end),"Bounded replay fixture must advance");
    }

    [UnityTest] public IEnumerator ReplayEstimatesRemainIndependentAcrossSpeedSelectionPauseAndSeek()
    {
        var original=source.GetComponentInChildren<KFSpeedEstimator>();
        actors=new Drive424ReplayActors(source,"replay-test");
        foreach(float rate in new[]{.5f,1f,2f})
        {
            Time.timeScale=rate;
            yield return RunFor(.5f);
            var cars=Object.FindObjectsOfType<Drive424PairInput>().Select(input=>input.GetComponent<Perrinn424CarController>()).ToArray();
            Assert.That(cars.Length,Is.EqualTo(2));
            foreach(var car in cars)
            {
                var estimator=car.GetComponentInChildren<KFSpeedEstimator>();
                Assert.That(estimator,Is.Not.Null);
                Assert.That(estimator.vehicle,Is.SameAs(car));
                Assert.That(estimator,Is.Not.SameAs(original));
                Assert.That(typeof(KFSpeedEstimator).GetField("lapTimer",Private).GetValue(estimator),Is.Null);
                Assert.That(estimator.KFSpeed,Is.GreaterThan(1).And.LessThan(150));
                estimator.GetEstimatedAxleSlip(out float front,out float rear);
                Assert.That(float.IsNaN(front)||float.IsInfinity(front)||float.IsNaN(rear)||float.IsInfinity(rear),Is.False);
                Assert.That(car.telemetry.GetChannelIndex("KFEstimatedSpeed")>=0,
                    Is.EqualTo(car.gameObject==actors.SelectedCar),"Display channels belong only to the followed car");
            }
        }
        var selected=actors.SelectedCar.GetComponent<Perrinn424CarController>();
        var oldEstimator=selected.GetComponentInChildren<KFSpeedEstimator>();
        actors.SelectNext();Feed();
        Assert.That(selected.GetComponentInChildren<KFSpeedEstimator>(),Is.SameAs(oldEstimator),"Changing camera must not restart estimation");
        Assert.That(selected.GetComponentInChildren<KFSpeedEstimatorTelemetryProvider>(),Is.Null);
        Assert.That(oldEstimator.KFSpeed,Is.GreaterThan(1));
        Time.timeScale=0;
        float frozen=oldEstimator.KFSpeed,distance=oldEstimator.EstimatedLapDistance;
        for(int i=0;i<5;i++){Feed();yield return null;}
        Assert.That(oldEstimator.KFSpeed,Is.EqualTo(frozen));
        Assert.That(oldEstimator.EstimatedLapDistance,Is.EqualTo(distance));
        actors.Reset();Assert.That(!oldEstimator,Is.True,"Seeking releases filter and controller state with its car");
        Feed();
        var fresh=actors.SelectedCar.GetComponentInChildren<KFSpeedEstimator>();
        Assert.That(fresh.KFSpeed,Is.Zero);
        Assert.That(fresh.EstimatedLapDistance,Is.Zero);
        Time.timeScale=1;yield return RunFor(.4f);
        Assert.That(fresh.KFSpeed,Is.GreaterThan(1));
        actors.Dispose();actors=null;
        Assert.That(source.GetComponentInChildren<KFSpeedEstimator>(),Is.SameAs(original));
    }

    [UnityTest] public IEnumerator ReplayControllerCutsDriveAndRegenAndRespectsZeroAuthority()
    {
        actors=new Drive424ReplayActors(source,"replay-test");
        yield return RunFor(1.5f,1);
        var car=actors.SelectedCar.GetComponent<Perrinn424CarController>();
        var estimator=car.GetComponentInChildren<KFSpeedEstimator>();
        Assert.That(estimator,Is.Not.Null);
        Assert.That(estimator.KFSpeed,Is.GreaterThan(1));
        Action inject=()=> {
            SetMotorSlip(car,estimator,Perrinn424Data.FrontMguBase,car.frontDifferential.gearRatio,brake?.3f:2f);
            SetMotorSlip(car,estimator,Perrinn424Data.RearMguBase,car.rearDifferential.gearRatio,brake?-.5f:0f);
        };
        car.onBeforeUpdateBlocks+=inject;
        try
        {
            yield return RunFor(.25f,1);
            Assert.That(car.FrontPowerCutFraction,Is.GreaterThan(0),"Replay estimator must feed actual drive intervention");
            Assert.That(car.RearPowerCutFraction,Is.Zero,"Rear axle retains independent state");
            Assert.That(Value(car,"SlipControlPowerCutFront"),Is.GreaterThan(0));
            car.tractionStrength=0;
            yield return RunFor(.15f,1);
            Assert.That(car.FrontPowerCutFraction,Is.Zero);
            car.tractionStrength=100;brake=true;
            yield return RunFor(.25f,1);
            Assert.That(Value(car,"SlipControlPowerCutRear"),Is.GreaterThan(0),"Replay also limits regenerative power");
            car.brakingStrength=0;
            yield return RunFor(.15f,1);
            Assert.That(Value(car,"SlipControlPowerCutRear"),Is.Zero);

            // Exercise the real prediction-only suspension path, then expire its
            // filter state before physics resumes. No display is needed to reset it.
            var input=car.GetComponent<Drive424PairInput>();
            var physics=new Drive424ClonePhysicsState(car,input);
            physics.Suspend();
            float frozen=estimator.KFSpeed;
            estimator.FixedUpdateVehicle();
            Assert.That(estimator.KFSpeed,Is.EqualTo(frozen));
            var filter=typeof(KFSpeedEstimator).GetField("filter",Private).GetValue(estimator);
            filter.GetType().GetField("<Speed>k__BackingField",Private).SetValue(filter,1000d);
            typeof(KFSpeedEstimator).GetField("lastUpdate",Private).SetValue(estimator,Time.fixedTimeAsDouble-1);
            physics.Resume(new Drive424TrackingTarget {position=car.transform.position,rotation=car.transform.rotation,velocity=rotation*Vector3.forward*25});
            estimator.FixedUpdateVehicle();
            Assert.That(estimator.KFSpeed,Is.LessThan(150),"Resuming discards the pre-gap filter");
        }
        finally {if(car)car.onBeforeUpdateBlocks-=inject;}
    }

    [UnityTest] public IEnumerator ReplaySlipTelemetryRenders()
    {
        string output=Environment.GetEnvironmentVariable("DRIVE424_REPLAY_SLIP_PROOF");
        if(string.IsNullOrEmpty(output))Assert.Ignore("Explicit local render output required");
        Directory.CreateDirectory(output);
        var integration=Object.FindObjectOfType<Perrinn424.UI.TelemetryUIIntegration>();
        var mode=typeof(Perrinn424.UI.TelemetryUIIntegration).GetMethod("SetMode",Private);
        mode.Invoke(integration,new object[]{Perrinn424.UI.TelemetryUIIntegration.Mode.Wide});
        actors=new Drive424ReplayActors(source,"replay-render");
        Feed(1);
        integration.telemetryDisplay.currentTemplate=Array.FindIndex(integration.telemetryDisplay.templates,item=>item && item.name=="Slip Control");
        yield return RunFor(2,1);
        Time.timeScale=0;
        foreach(bool portrait in new[]{false,true})
        {
            var view=SetGameViewSize(portrait?720:1280,portrait?1280:720);
            for(int frame=0;frame<8;frame++){Feed(1);view.Repaint();yield return null;}
            RenderTexture target=null;
            for(Type type=view.GetType();type!=null;type=type.BaseType)
                foreach(var field in type.GetFields(Private|BindingFlags.Public|BindingFlags.DeclaredOnly))
                    if(typeof(RenderTexture).IsAssignableFrom(field.FieldType))target=field.GetValue(view) as RenderTexture ?? target;
            Assert.That(target,Is.Not.Null,"The real Game view must have a rendered target");
            var saved=RenderTexture.active;RenderTexture.active=target;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);RenderTexture.active=saved;
            // Game view targets on Metal have a top-left origin; PNG rows are bottom-left.
            var pixels=image.GetPixels32();var upright=new Color32[pixels.Length];
            for(int y=0;y<target.height;y++)Array.Copy(pixels,y*target.width,upright,(target.height-1-y)*target.width,target.width);
            image.SetPixels32(upright);image.Apply();
            File.WriteAllBytes(Path.Combine(output,portrait?"portrait.png":"desktop.png"),image.EncodeToPNG());
            Object.DestroyImmediate(image);
        }
    }

    static UnityEditor.EditorWindow SetGameViewSize(int width,int height)
    {
        var assembly=typeof(UnityEditor.EditorWindow).Assembly;
        var sizesType=assembly.GetType("UnityEditor.GameViewSizes");
        var sizes=sizesType.GetProperty("instance",BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy).GetValue(null);
        var getGroup=sizesType.GetMethod("GetGroup");
        var group=getGroup.Invoke(sizes,new[]{Enum.ToObject(getGroup.GetParameters()[0].ParameterType,0)});
        var sizeType=assembly.GetType("UnityEditor.GameViewSize");
        var constructor=sizeType.GetConstructors(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).First(c=>c.GetParameters().Length==4);
        var size=constructor.Invoke(new[]{Enum.ToObject(constructor.GetParameters()[0].ParameterType,1),(object)width,height,"Replay proof"});
        group.GetType().GetMethod("AddCustomSize").Invoke(group,new[]{size});
        int count=(int)group.GetType().GetMethod("GetTotalCount").Invoke(group,null);
        var view=UnityEditor.EditorWindow.GetWindow(assembly.GetType("UnityEditor.GameView"));
        view.GetType().GetProperty("selectedSizeIndex",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance).SetValue(view,count-1);
        view.Show();view.Repaint();return view;
    }

    static float Value(Perrinn424CarController car,string name)
    {
        int index=car.telemetry.GetChannelIndex(name);
        Assert.That(index,Is.GreaterThanOrEqualTo(0),name);
        return car.telemetry.latest.values[index];
    }

    static void SetMotorSlip(Perrinn424CarController car,KFSpeedEstimator estimator,int axle,float ratio,float slip)
    {
        double rpm=estimator.KFSpeed*(1+slip)*ratio*60/(.350*2*Math.PI);
        car.data.Set(Channel.Custom,axle+Perrinn424Data.Rpm,(int)Math.Round(rpm*1000));
    }

    [UnityTearDown] public IEnumerator CloseCircuit()
    {
        Time.timeScale=1;actors?.Dispose();actors=null;
        if(Application.isPlaying)yield return new ExitPlayMode();
    }
}
