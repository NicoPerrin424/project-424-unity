using System;
using System.Collections;
using NUnit.Framework;
using Cinemachine;
using EdyCommonTools;
using Perrinn424.CameraSystem;
using Perrinn424.AutopilotSystem;
using System.Collections.Generic;
using Perrinn.Drive424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

public sealed class Drive424CloneCameraViewTests
{
    sealed class Fixture : IDisposable
    {
        readonly GameObject staging, host, system, shotObject;
        public readonly GameObject Source, Clone;
        public readonly CameraController Controller;
        public readonly VPCameraController Rig;
        public readonly VPCameraTarget Config;
        public readonly CinemachineVirtualCamera Shot;
        public Fixture(bool targetCarRoot = true)
        {
            staging = new GameObject("Inactive camera source"); staging.SetActive(false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            Source = Object.Instantiate(prefab, staging.transform); Config = Source.GetComponentInChildren<VPCameraTarget>(true);
            Clone = GameObject.CreatePrimitive(PrimitiveType.Cube); Clone.name = "Graphics camera target";
            Clone.transform.SetPositionAndRotation(new Vector3(1000, 2, 2000), Quaternion.Euler(3, 40, 1));
            system = new GameObject("Output rig"); system.SetActive(false);
            Rig = system.AddComponent<VPCameraController>(); Rig.target = targetCarRoot ? Source.transform : Config.transform;
            system.AddComponent<CinemachineBrain>();
            var output = new GameObject("Output camera"); output.transform.SetParent(system.transform);
            var camera = output.AddComponent<Camera>(); output.AddComponent<CameraFovController>();
            host = new GameObject("Camera mode controls"); host.SetActive(false);
            Controller = host.AddComponent<CameraController>(); Controller.tvCameraSystem = system.transform; Controller.mainCamera = camera;
            Controller.physicsCameraFront = Config.customCameras[6].reference.gameObject;
            Controller.physicsCameraRear = Config.customCameras[7].reference.gameObject;
            system.SetActive(true); host.SetActive(true);
            if (!Application.isPlaying) {
                const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(VPCameraController).GetMethod("Awake", hidden).Invoke(Rig, null);
                typeof(VPCameraController).GetMethod("OnEnable", hidden).Invoke(Rig, null);
                typeof(CameraController).GetMethod("OnEnable", hidden).Invoke(Controller, null);
            }
            shotObject = new GameObject("Fixed TV shot"); shotObject.transform.position = new Vector3(-30, 10, 20);
            Shot = shotObject.AddComponent<CinemachineVirtualCamera>(); Shot.LookAt = Config.lookAtPoint;
        }
        public void Dispose()
        {
            Object.DestroyImmediate(host); Object.DestroyImmediate(system); Object.DestroyImmediate(shotObject);
            Object.DestroyImmediate(Clone); Object.DestroyImmediate(staging);
        }
    }
    [Test] public void NormalDroneUsesTheLoadedBenchmarkWhenAutopilotHasNoLiveSample()
    {
        using var fixture = new Fixture();
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        var control = ScriptableObject.CreateInstance<RecordedLap>();
        var pilot = fixture.Source.GetComponentInChildren<Autopilot>(true);
        var previous = pilot.recordedLap;
        try {
            var pivot = fixture.Config.lookAtPoint.position;
            var forward = Vector3.ProjectOnPlane(fixture.Config.transform.forward, Vector3.up).normalized;
            var right = Vector3.Cross(Vector3.up, forward);
            foreach (var recording in new[] { lap, control }) {
                recording.frequency = 10f; recording.lapTime = 20f; recording.samples = new List<Sample>();
                for (int i = 0; i <= 200; i++) recording.samples.Add(new Sample {
                    position = pivot + forward * i + right * (recording == lap ? .3f : -.3f) * i, speed = 30f });
            }
            lap.timingBenchmark = true; lap.controlRecording = control; pilot.recordedLap = lap;
            Assert.That(pilot.IsOn, Is.False);
            Assert.That(pilot.ReferenceSample.speed, Is.EqualTo(0f));
            Assert.That(fixture.Controller.DroneReferenceProvider, Is.Null);
            fixture.Controller.SetMode(CameraController.Mode.Drone);
            fixture.Rig.driver.SetTargetConfig(fixture.Config);
            fixture.Rig.driver.Update(fixture.Controller.mainCamera.transform, fixture.Source.transform, 0f);
            var actual = Vector3.ProjectOnPlane(fixture.Controller.mainCamera.transform.forward, Vector3.up);
            Assert.That(Vector3.Angle(actual, forward + right * .3f), Is.LessThan(1f),
                "The rendered drone must use the current benchmark geometry, without depending on Autopilot's live sample or control-recording clock");
            Assert.That(pilot.IsOn, Is.False);
            Assert.That(pilot.isActiveAndEnabled, Is.False);
        } finally { pilot.recordedLap = previous; Object.DestroyImmediate(lap); Object.DestroyImmediate(control); }
    }

    [Test] public void ReplayDroneProjectsTheSelectedCarOntoTheLoadedTrackAndRestoresItsBinding()
    {
        using var fixture = new Fixture();
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        lap.frequency = 10f; lap.lapTime = 19.9f; lap.samples = new List<Sample>();
        for (int i = 0; i < 200; i++) lap.samples.Add(new Sample {
            position = new Vector3(i * i * .01f, 0f, i), speed = 30f });
        var pilot = fixture.Source.GetComponentInChildren<Autopilot>(true);
        var previous = pilot.recordedLap; pilot.recordedLap = lap;
        Func<Vector3, DroneReferenceSample> original = _ => default;
        fixture.Controller.DroneReferenceProvider = original;
        try {
            using (var view = new Drive424CloneCameraView(fixture.Controller, fixture.Source.transform)) {
                Assert.That(fixture.Clone.GetComponentInChildren<Autopilot>(), Is.Null);
                foreach (int index in new[] { 50, 150, 20 }) {
                    fixture.Clone.transform.position = lap[index].position;
                    view.FollowVehicle(fixture.Clone.transform);
                    var reference = fixture.Controller.DroneReferenceProvider(fixture.Clone.transform.position);
                    Assert.That(reference.Lap, Is.SameAs(lap));
                    Assert.That(reference.Time, Is.EqualTo(index / 10f).Within(.001f));
                    Assert.That(DroneTrajectoryAim.TryReference(fixture.Clone.transform.position, 15f, reference, out var ahead), Is.True);
                    Assert.That(ahead.z, Is.GreaterThan(fixture.Clone.transform.position.z));
                }
                int calls = 0;
                var binding = fixture.Controller.DroneReferenceProvider;
                fixture.Controller.DroneReferenceProvider = target => { calls++; return binding(target); };
                fixture.Controller.SetMode(CameraController.Mode.Drone);
                Assert.That(fixture.Rig.driver, Is.InstanceOf<SharedOrbitCameraMode>());
                fixture.Rig.driver.SetTargetConfig(fixture.Rig.target.GetComponent<VPCameraTarget>());
                fixture.Rig.driver.Update(fixture.Controller.mainCamera.transform, fixture.Clone.transform, 1f / 60f);
                Assert.That(calls, Is.EqualTo(1), "The actual shared Drone camera must consume the replay binding");
                fixture.Controller.DroneReferenceProvider = binding;
                Assert.That(binding(Vector3.one * 10000f).Lap, Is.Null, "Off-track views must not reuse a stale projection");
                pilot.recordedLap = null;
                Assert.That(binding(fixture.Clone.transform.position).Lap, Is.Null);
                pilot.recordedLap = lap;
                Assert.That(binding(fixture.Clone.transform.position).Lap, Is.SameAs(lap));
                view.ReleaseVehicle();
                Assert.That(fixture.Controller.DroneReferenceProvider, Is.SameAs(original));
                view.FollowVehicle(fixture.Clone.transform);
            }
            Assert.That(fixture.Controller.DroneReferenceProvider, Is.SameAs(original));
            Assert.That(pilot.isActiveAndEnabled, Is.False, "Reference access must not enable the held driving car");
        } finally { pilot.recordedLap = previous; Object.DestroyImmediate(lap); }
    }

    [TestCase(true)] [TestCase(false)] public void CameraModesFollowCloneAndRestoreTargetsWithoutAddingActorsOrChangingSource(bool targetCarRoot)
    {
        using var fixture = new Fixture(targetCarRoot);
        var originalTarget = fixture.Rig.target; var originalFront = fixture.Controller.physicsCameraFront;
        var originalRear = fixture.Controller.physicsCameraRear; var originalLookAt = fixture.Shot.LookAt;
        var shotPosition = fixture.Shot.transform.position;
        var sourcePosition = fixture.Source.transform.position;
        float fov = fixture.Controller.mainCamera.fieldOfView;
        bool followVelocity = fixture.Rig.smoothFollow.followVelocity;
        string config = EditorJsonUtility.ToJson(fixture.Config);
        Transform proxyTarget;
        using (var view = new Drive424CloneCameraView(fixture.Controller, fixture.Source.transform)) {
            Assert.That(view.Follow(fixture.Clone.transform), Is.True);
            proxyTarget = fixture.Rig.target;
            Assert.That(proxyTarget, Is.Not.SameAs(originalTarget));
            Assert.That(proxyTarget.GetComponentsInParent<Rigidbody>(), Is.Empty);
            var proxy = proxyTarget.GetComponent<VPCameraTarget>();
            Assert.That(proxy, Is.Not.Null); Assert.That(proxy.vehicle, Is.Null);
            Assert.That(Drive424EditorCameraOwner.Resolve(fixture.Controller.mainCamera), Is.SameAs(fixture.Source.GetComponent<VehicleBase>()));
            var actionsType = typeof(Perrinn424CarController).Assembly.GetType("VehiclePhysics.UI.VRDrivingActions");
            var actions = Activator.CreateInstance(actionsType, new object[] { fixture.Controller.mainCamera });
            Assert.That(actionsType.GetField("car", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(actions), Is.SameAs(fixture.Source.GetComponent<VehicleBase>()));
            Assert.That(proxy.customCameras.Length, Is.EqualTo(fixture.Config.customCameras.Length));
            foreach (var camera in proxy.customCameras) {
                Assert.That(camera.key, Is.EqualTo(VersionCompatibility.UnityKey.None));
                Assert.That(camera.onEnableMessage, Is.Empty);
            }
            Assert.That(Vector3.Distance(fixture.Shot.LookAt.position,
                fixture.Clone.transform.TransformPoint(fixture.Source.transform.InverseTransformPoint(originalLookAt.position))), Is.LessThan(.001));
            foreach (var mode in CameraController.SelectableModes) {
                fixture.Controller.SetMode(mode);
                Assert.That(fixture.Controller.CurrentMode, Is.EqualTo(mode));
                Assert.That(fixture.Rig.target, Is.SameAs(proxyTarget));
            }
            Assert.That(EditorJsonUtility.ToJson(fixture.Config), Is.EqualTo(config));
            Assert.That(fixture.Source.transform.position, Is.EqualTo(sourcePosition));
            Assert.That(fixture.Shot.transform.position, Is.EqualTo(shotPosition));
            fixture.Clone.SetActive(false); Assert.That(view.Follow(fixture.Clone.transform), Is.False);
        }
        Assert.That(proxyTarget == null, Is.True);
        Assert.That(fixture.Rig.target, Is.SameAs(originalTarget));
        Assert.That(Drive424EditorCameraOwner.Resolve(fixture.Controller.mainCamera), Is.Null);
        Assert.That(fixture.Controller.physicsCameraFront, Is.SameAs(originalFront));
        Assert.That(fixture.Controller.physicsCameraRear, Is.SameAs(originalRear));
        Assert.That(fixture.Controller.CurrentMode, Is.EqualTo(CameraController.Mode.Driver));
        Assert.That(fixture.Rig.smoothFollow.followVelocity, Is.EqualTo(followVelocity));
        Assert.That(fixture.Shot.LookAt, Is.SameAs(originalLookAt));
        Assert.That(fixture.Controller.mainCamera.fieldOfView, Is.EqualTo(fov));
        LogAssert.NoUnexpectedReceived();
    }
    [Test] public void CameraPoseCanAdvanceWhileTheHiddenVehiclePoseIsHeld()
    {
        using var fixture=new Fixture();
        using var view=new Drive424CloneCameraView(fixture.Controller,fixture.Source.transform);
        var held=fixture.Clone.transform.position;
        const System.Reflection.BindingFlags hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        for(int frame=0;frame<20;frame++) {
            var position=held+Vector3.forward*(frame*.5f);var rotation=Quaternion.Euler(0,40+frame,0);
            Assert.That(view.FollowPose(fixture.Clone.transform,position,rotation),Is.True);
            var proxy=(GameObject)typeof(Drive424CloneCameraView).GetField("proxy",hidden).GetValue(view);
            Assert.That(Vector3.Distance(proxy.transform.position,position),Is.LessThan(.0001));
            Assert.That(Quaternion.Angle(proxy.transform.rotation,rotation),Is.LessThan(.01));
            Assert.That(fixture.Clone.transform.position,Is.EqualTo(held));
            Assert.That(proxy.GetComponentsInChildren<Rigidbody>(true),Is.Empty);
        }
    }
    [Test] public void RetargetingAndDisposalPreserveTheOriginalSelectedMode()
    {
        using var fixture = new Fixture(); fixture.Controller.SetMode(CameraController.Mode.SmoothFollow);
        var target = fixture.Rig.target;
        using (var view = Drive424CloneCameraView.Create(fixture.Source.transform)) {
            Assert.That(view.Follow(fixture.Clone.transform), Is.True);
            view.NextMode(); Assert.That(fixture.Controller.CurrentMode, Is.EqualTo(CameraController.Mode.PhysicsRear));
            fixture.Clone.transform.position += Vector3.one * 20;
            Assert.That(view.Follow(fixture.Clone.transform), Is.True);
            Assert.That(fixture.Rig.target.position.x, Is.EqualTo(fixture.Clone.transform.position.x).Within(.01));
        }
        Assert.That(fixture.Controller.CurrentMode, Is.EqualTo(CameraController.Mode.SmoothFollow));
        Assert.That(fixture.Rig.target, Is.SameAs(target)); LogAssert.NoUnexpectedReceived();
    }
    [Test] public void FeedbackKeepsCloneViewThroughShortGapsAndReturnsOnTimeoutOrSessionEnd()
    {
        const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        using var fixture = new Fixture();
        var host = new GameObject("Inactive camera session"); host.SetActive(false);
        var socket = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var connection = (Drive424LiveConnection)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
        typeof(Drive424LiveConnection).GetField("socket", hidden).SetValue(connection, socket);
        var session = host.AddComponent<Drive424LiveRuntime>();
        typeof(Drive424LiveRuntime).GetField("connection", hidden).SetValue(session, connection);
        var remotes = (Array)typeof(Drive424LiveRuntime).GetField("remotes", hidden).GetValue(session);
        var remote = Activator.CreateInstance(remotes.GetType().GetElementType(), true); remotes.SetValue(remote, 1);
        var clone = (Drive424PairClone)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Drive424PairClone));
        typeof(Drive424PairClone).GetField("<Root>k__BackingField", hidden).SetValue(clone, fixture.Clone);
        remote.GetType().GetField("Clone").SetValue(remote, clone);
        var feedback = host.AddComponent<Drive424LiveFeedback>(); feedback.Session = session;
        var viewField = typeof(Drive424LiveFeedback).GetField("cloneView", hidden);
        typeof(Drive424LiveFeedback).GetField("cameraSlot", hidden).SetValue(feedback, 1);
        var update = typeof(Drive424LiveFeedback).GetMethod("UpdateCamera", hidden);
        var original = fixture.Rig.target;
        var view = new Drive424CloneCameraView(fixture.Controller, fixture.Source.transform);
        view.Follow(fixture.Clone.transform); viewField.SetValue(feedback, view);
        try {
            update.Invoke(feedback, new object[] { 0d }); var proxy = fixture.Rig.target;
            // Repeated transient losses must not accumulate into an eventual dropout.
            for (int cycle = 0; cycle < 12; cycle++) {
                double time = cycle * 2;
                fixture.Clone.SetActive(false); update.Invoke(feedback, new object[] { time + .1 });
                update.Invoke(feedback, new object[] { time + .6 });
                Assert.That(viewField.GetValue(feedback), Is.SameAs(view)); Assert.That(fixture.Rig.target, Is.SameAs(proxy));
                fixture.Clone.SetActive(true); fixture.Clone.transform.position += Vector3.right;
                update.Invoke(feedback, new object[] { time + .7 });
                Assert.That(Vector3.Distance(proxy.position, fixture.Clone.transform.position), Is.LessThan(.01));
            }
            fixture.Clone.SetActive(false); update.Invoke(feedback, new object[] { 30d });
            update.Invoke(feedback, new object[] { 34.99d }); Assert.That(viewField.GetValue(feedback), Is.SameAs(view));
            update.Invoke(feedback, new object[] { 35d }); Assert.That(viewField.GetValue(feedback), Is.Null);
            Assert.That(fixture.Rig.target, Is.SameAs(original));
            fixture.Clone.SetActive(true); view = new Drive424CloneCameraView(fixture.Controller, fixture.Source.transform);
            view.Follow(fixture.Clone.transform); viewField.SetValue(feedback, view);
            fixture.Clone.SetActive(false); update.Invoke(feedback, new object[] { 40d });
            typeof(Drive424LiveConnection).GetField("socket", hidden).SetValue(connection, null);
            update.Invoke(feedback, new object[] { 40.01d }); Assert.That(viewField.GetValue(feedback), Is.Null);
            Assert.That(fixture.Rig.target, Is.SameAs(original));
        } finally {
            view.Dispose(); remote.GetType().GetField("Clone").SetValue(remote, null);
            typeof(Drive424LiveConnection).GetField("socket", hidden).SetValue(connection, null);
            socket.Close(); Object.DestroyImmediate(host);
        }
    }
    [UnityTest] public IEnumerator ExistingSdkCameraModesRunAgainstAGraphicsOnlyTarget()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var fixture = new Fixture(); var view = new Drive424CloneCameraView(fixture.Controller, fixture.Source.transform);
        try {
            view.Follow(fixture.Clone.transform);
            foreach (var mode in CameraController.SelectableModes) {
                fixture.Controller.SetMode(mode);
                for (int i = 0; i < 3; i++) {
                    fixture.Clone.transform.position += new Vector3(.1f, 0, .1f); view.Follow(fixture.Clone.transform);
                    yield return null;
                }
                Assert.That(fixture.Controller.CurrentMode, Is.EqualTo(mode));
                Assert.That(fixture.Rig.targetVehicle, Is.Null);
                if (mode != CameraController.Mode.Tv)
                    Assert.That(Vector3.Distance(fixture.Controller.mainCamera.transform.position, fixture.Clone.transform.position),
                        Is.LessThan(mode == CameraController.Mode.Drone ? 70 : 30), "The output must move to the remote car, not remain at the local car");
            }
            LogAssert.NoUnexpectedReceived();
        } finally { view.Dispose(); fixture.Dispose(); }
        yield return new ExitPlayMode();
    }
    [Test] public void ReplayPhysicsAndTvBindToSelectedCarAndSurviveReplacingActors()
    {
        using var fixture=new Fixture();
        var original=fixture.Rig.target;var originalShot=fixture.Shot.LookAt;
        using(var view=new Drive424CloneCameraView(fixture.Controller,fixture.Source.transform)) {
            Assert.That(view.FollowVehicle(fixture.Clone.transform),Is.True);
            Assert.That(fixture.Rig.target.IsChildOf(fixture.Clone.transform),Is.True);
            var physics=fixture.Controller.physicsCameraRear.GetComponent<PhysicsCameraMode>();
            Assert.That(physics,Is.Not.Null);
            Assert.That(Vector3.Distance(fixture.Shot.LookAt.position,fixture.Clone.transform.position),Is.LessThan(10));
            fixture.Clone.transform.position+=Vector3.forward*500;
            view.FollowVehicle(fixture.Clone.transform);
            Assert.That(Vector3.Distance(fixture.Shot.LookAt.position,fixture.Clone.transform.position),Is.LessThan(10));
            var proxy=fixture.Rig.target;
            view.ReleaseVehicle();Object.DestroyImmediate(fixture.Clone);
            Assert.That(proxy,Is.Not.Null,"Replacing replay actors must retain the owned camera rig");
        }
        Assert.That(fixture.Rig.target,Is.SameAs(original));
        Assert.That(fixture.Shot.LookAt,Is.SameAs(originalShot));
    }
    [TestCase(CameraController.Mode.SmoothFollow)] [TestCase(CameraController.Mode.PhysicsRear)]
    public void ReplayCarChangesRetainTheSharedOrbitZoomPanAndAngles(CameraController.Mode mode)
    {
        using var fixture=new Fixture();
        var first=Object.Instantiate(fixture.Source);var second=Object.Instantiate(fixture.Source);
        first.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
        second.transform.SetPositionAndRotation(new Vector3(100,2,40),Quaternion.Euler(0,120,0));
        try {
            using var view=new Drive424CloneCameraView(fixture.Controller,fixture.Source.transform);
            Assert.That(view.FollowVehicle(first.transform),Is.True);fixture.Controller.SetMode(mode);
            var shared=(SharedOrbitCameraMode)fixture.Rig.driver;
            shared.Update(fixture.Controller.mainCamera.transform,fixture.Rig.target,0);
            shared.Orbit.Rotate(new Vector2(36,12),-85,85);
            shared.Orbit.PanBy(new Vector3(.4f,.2f,-.3f),Vector3.one*5);
            shared.Orbit.Zoom(3,.06f,.05f,50);
            float yaw=shared.Orbit.Yaw,pitch=shared.Orbit.Pitch,distance=shared.Orbit.Distance;var pan=shared.Orbit.Pan;
            foreach(var target in new[]{second,first,second}) {
                Assert.That(view.FollowVehicle(target.transform),Is.True);
                shared.Update(fixture.Controller.mainCamera.transform,fixture.Rig.target,0);
                Assert.That(fixture.Controller.CurrentMode,Is.EqualTo(mode));
                Assert.That(shared.Orbit.Yaw,Is.EqualTo(yaw).Within(.0001));Assert.That(shared.Orbit.Pitch,Is.EqualTo(pitch).Within(.0001));
                Assert.That(shared.Orbit.Distance,Is.EqualTo(distance).Within(.0001));Assert.That(shared.Orbit.Pan,Is.EqualTo(pan));
            }
            view.ReleaseVehicle();Assert.That(view.FollowVehicle(first.transform),Is.True);
            shared.Update(fixture.Controller.mainCamera.transform,fixture.Rig.target,0);
            Assert.That(shared.Orbit.Distance,Is.EqualTo(distance).Within(.0001));Assert.That(shared.Orbit.Pan,Is.EqualTo(pan));
        } finally {Object.DestroyImmediate(first);Object.DestroyImmediate(second);}
    }
    [UnityTearDown] public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
}
