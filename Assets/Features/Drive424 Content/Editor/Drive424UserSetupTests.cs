using System;
using System.Collections;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;
using NUnit.Framework;
using Perrinn424;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.Drive424.EditorTools
{
    public class Drive424UserSetupTests
    {
        [Test] public void LegacyJsonKeepsTractionDefaults() {
            var data=JsonUtility.FromJson<Drive424UserSetupData>("{\"schemaVersion\":1,\"modelRevision\":1,\"throttle\":1.6,\"pedal\":1}");
            Assert.That(data.simulationVolume,Is.EqualTo(100));
            Assert.That(data.tcSlipTarget,Is.EqualTo(10));Assert.That(data.tcStrength,Is.EqualTo(100));
        }
        [UnityTest] public IEnumerator AudioChangesPreserveLapSetupAndPhysicsAndRestoreOnDisconnect()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            yield return new EnterPlayMode();
            yield return ExerciseAudioChanges();
            yield return new ExitPlayMode();
        }
        static IEnumerator ExerciseAudioChanges()
        {
            yield return null;
            var car=UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car,Is.Not.Null);
            float previousVolume=AudioListener.volume;AudioListener.volume=1;
            int applying=0;Action<Perrinn424CarController> observe=c=>applying++;
            Drive424CarSetupModel.Applying+=observe;
            try {
                var model=new Drive424CarSetupModel();Assert.That(model.Load(car),Is.True,model.Error);
                var reader=new Drive424SetupReader(car);Assert.That(reader.Capture(),Is.True,reader.Error);
                string fingerprint=Drive424LapSetup.Capture(car,reader).Fingerprint();
                model.Values["simulationVolume"]=50;Assert.That(model.Apply(),Is.True,model.Error);
                var applied=car.GetComponent<Drive424UserSetup>();Assert.That(applied,Is.Not.Null);
                Assert.That(AudioListener.volume,Is.EqualTo(.5f));Assert.That(applying,Is.Zero);
                var map=car.torqueMap;
                foreach(float volume in new[]{0f,100f,35f}) {
                    Assert.That(model.Load(car),Is.True);Assert.That(model.Values["simulationVolume"],Is.EqualTo(AudioListener.volume*100).Within(.0001));
                    model.Values["simulationVolume"]=volume;Assert.That(model.Apply(),Is.True,model.Error);
                    Assert.That(AudioListener.volume,Is.EqualTo(volume/100));Assert.That(car.torqueMap,Is.SameAs(map));
                    Assert.That(reader.Capture(),Is.True);Assert.That(reader.FrozenMatches,Is.True);
                    Assert.That(Drive424LapSetup.Capture(car,reader).Fingerprint(),Is.EqualTo(fingerprint));
                    Assert.That(applying,Is.Zero,"Audio changes must not signal timed-lap invalidation");
                }
                model.Values["brake"]-=1;Assert.That(model.Apply(),Is.True,model.Error);Assert.That(applying,Is.EqualTo(1));
                var invalid=model.Data();invalid.simulationVolume=float.NaN;
                Assert.Throws<System.IO.InvalidDataException>(()=>Drive424UserSetup.UpdateLive(car.gameObject,invalid));
                Assert.That(AudioListener.volume,Is.EqualTo(.35f));
                applied.Dispose();Assert.That(AudioListener.volume,Is.EqualTo(1));
            } finally {Drive424CarSetupModel.Applying-=observe;AudioListener.volume=previousVolume;}
        }
        static Drive424UserSetupData Data() => new Drive424UserSetupData { schemaVersion = 1, modelRevision = 1,
            flap = 3, brake = 63, drive = 45, regen = 61, throttle = 1.9f, pedal = 1.2f,
            overrunTorque = -400, overrunBalance = 20, hydraulicGain = 110, tcSlipTarget = 15, tcStrength = 75, brakingSlipTarget=7, brakingStrength=25 };
        [UnityTest] public IEnumerator RunningCarKeepsOnePhysicsLoopAcrossSetupApplicationAndRestore()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            yield return new EnterPlayMode();
            yield return ExerciseRunningCar();
            yield return new ExitPlayMode();
        }
        static IEnumerator ExerciseRunningCar()
        {
            Time.timeScale = 1;
            for (int i = 0; i < 4; i++) yield return null;
            var car = UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car, Is.Not.Null);
            var original = car.torqueMap;
            var wheelStates = (VehicleBase.WheelState[])car.wheelState.Clone();
            var dataBus = car.data;
            var liveReader=new Drive424SetupReader(car);
            int warnings = 0;
            Application.LogCallback watch = (message, stack, type) => {
                if (message.Contains("RaycastScheduler")) warnings++;
            };
            Application.logMessageReceived += watch;
            Drive424UserSetup applied = null;
            try {
                for (int cycle = 0; cycle < 2; cycle++) {
                    applied = Drive424UserSetup.Apply(car.gameObject, Data());
                    Assert.That(car.enabled, Is.True);
                    Assert.That(car.tractionSlipTarget, Is.EqualTo(15));
                    Assert.That(car.tractionStrength, Is.EqualTo(75));
                    Assert.That(car.brakingSlipTarget,Is.EqualTo(7));Assert.That(car.brakingStrength,Is.EqualTo(25));
                    Assert.That(car.data, Is.SameAs(dataBus));
                    for (int wheel = 0; wheel < wheelStates.Length; wheel++)
                        Assert.That(car.wheelState[wheel], Is.SameAs(wheelStates[wheel]), "Setup must preserve suspension and telemetry wheel references");
                    var observed = new Perrinn424RuntimeSetup.Setup();
                    Assert.That(Perrinn424RuntimeSetup.CaptureSetup(car, observed), Is.True);
                    Assert.That(Data().Matches(observed), Is.True);
                    yield return ObservePhysics();
                    Assert.That(car.wheelState[0].suspensionState.springRate, Is.GreaterThan(0), "Setup must preserve working springs");
                    Assert.That(warnings, Is.Zero, "Applying a saved setup duplicated VPP's post-physics loop");
                    for(int edit=0;edit<6;edit++) {
                        var selected=Data();selected.brake=60+edit;selected.throttle=1.5f+edit*.05f;
                        Assert.That(Drive424UserSetup.UpdateLive(car.gameObject,selected),Is.SameAs(applied));
                        Assert.That(Perrinn424RuntimeSetup.CaptureSetup(car,observed),Is.True);
                        Assert.That(selected.Matches(observed),Is.True);
                        yield return ObservePhysics(.25f);
                        Assert.That(warnings,Is.Zero,"Repeated in-game Apply must preserve one physics loop");
                        Assert.That(liveReader.Capture(),Is.True,liveReader.Error);
                        Assert.That(liveReader.FrozenMatches,Is.True,"The actual running car must retain the permitted frozen setup");
                        Assert.That(car.data,Is.SameAs(dataBus));
                    }
                    yield return ObservePhysics(2f);
                    applied.Dispose(); applied = null;
                    Assert.That(car.torqueMap, Is.SameAs(original));
                    Assert.That(car.enabled, Is.True);
                    Assert.That(car.tractionSlipTarget, Is.EqualTo(10));
                    Assert.That(car.tractionStrength, Is.EqualTo(100));
                    Assert.That(car.brakingSlipTarget,Is.EqualTo(10));Assert.That(car.brakingStrength,Is.EqualTo(100));
                    Assert.That(car.data, Is.SameAs(dataBus));
                    for (int wheel = 0; wheel < wheelStates.Length; wheel++)
                        Assert.That(car.wheelState[wheel], Is.SameAs(wheelStates[wheel]), "Setup must preserve suspension and telemetry wheel references");
                    yield return ObservePhysics();
                    Assert.That(car.wheelState[0].suspensionState.springRate, Is.GreaterThan(0), "Setup must preserve working springs");
                    Assert.That(warnings, Is.Zero, "Restoring a saved setup duplicated VPP's post-physics loop");
                }
            } finally {
                Application.logMessageReceived -= watch;
                if (applied) applied.Dispose();
            }
        }
        static IEnumerator ObservePhysics(float seconds=.08f)
        {
            float target = Time.fixedTime + seconds, deadline = Time.realtimeSinceStartup + seconds+5;
            for (int frame = 0; frame < 12000 && Time.fixedTime < target && Time.realtimeSinceStartup < deadline; frame++)
                yield return null;
            Assert.That(Time.fixedTime, Is.GreaterThanOrEqualTo(target), "Vehicle physics must keep advancing");
        }
        [Test] public void InvalidVersionsAndRangesFailBeforeApplication()
        {
            foreach (var mutate in new Action<Drive424UserSetupData>[] { d => d.schemaVersion = 2, d => d.modelRevision = 2,
                d => d.throttle = .9f, d => d.pedal = 2.1f, d => d.brake = -1, d => d.regen = 101,
                d => d.flap = float.NaN, d => d.drive = float.PositiveInfinity, d => d.overrunTorque = 1,
                d => d.overrunBalance = 101, d => d.hydraulicGain = 201, d=>d.tcSlipTarget=4, d=>d.tcSlipTarget=21, d=>d.tcStrength=95,
                d=>d.brakingSlipTarget=4, d=>d.brakingSlipTarget=20.5f, d=>d.brakingStrength=101, d=>d.brakingStrength=1 }) {
                var data = Data(); mutate(data); Assert.Throws<System.IO.InvalidDataException>(() => data.Validate());
            }
        }
        [Test] public void PrivateMapAppliesPercentageConversionsAndRestoresAuthoredValues()
        {
            var root = new GameObject("Setup test"); root.SetActive(false);
            var original = AssetDatabase.LoadAssetAtPath<DualMguTorqueMapAsset>("Assets/424 Setups/MGU/PERRINN 424 Dual-MGU Torque Maps.asset");
            Assert.That(original, Is.Not.Null);
            string before = JsonUtility.ToJson(original);
            try {
                var car = root.AddComponent<Perrinn424CarController>(); car.enabled = false;
                car.centerOfMass = new GameObject("CoM").transform; car.centerOfMass.SetParent(root.transform);
                car.torqueMap = original;
                var aero = root.AddComponent<Perrinn424Aerodynamics>(); aero.frontFlapStaticAngle = 2.5f;
                var data = Data(); var applied = Drive424UserSetup.Apply(root, data);
                Assert.That(car.torqueMap, Is.Not.SameAs(original));
                var observed = new Perrinn424RuntimeSetup.Setup();
                Assert.That(Perrinn424RuntimeSetup.CaptureSetup(car, aero, observed), Is.True);
                Assert.That(data.Matches(observed), Is.True);
                Assert.That(observed.hydraulicBrakeBalance, Is.EqualTo(.63f));
                Assert.That(observed.powerBalanceOverrun, Is.EqualTo(.2f));
                Assert.That(JsonUtility.ToJson(original), Is.EqualTo(before));
                applied.Dispose();
                Assert.That(car.torqueMap, Is.SameAs(original)); Assert.That(car.enabled, Is.False);
                Assert.That(aero.frontFlapStaticAngle, Is.EqualTo(2.5f));
                Assert.That(JsonUtility.ToJson(original), Is.EqualTo(before));
            } finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
