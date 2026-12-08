using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class Drive424SingleCarCloneTests
{
    static readonly byte[] Ticket=Enumerable.Repeat((byte)9,100).ToArray(),Key=Enumerable.Range(0,32).Select(i=>(byte)i).ToArray();
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static Drive424EchoAdmission Admission(UdpClient relay) => new Drive424EchoAdmission {
        host="127.0.0.1",port=((IPEndPoint)relay.Client.LocalEndPoint).Port,expiresAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+60000,
        ticket=Convert.ToBase64String(Ticket),key=Convert.ToBase64String(Key)
    };
    static Drive424PairProtocol.State Motion() => new Drive424PairProtocol.State {
        position=new Vector3(4,5,6),rotation=Quaternion.Euler(7,30,4),velocity=new Vector3(12,2,-3),angularVelocity=new Vector3(.1f,.2f,.3f),
        steer=123,throttle=456,gear=2
    };
    static void Reply(UdpClient relay,byte[] packet,IPEndPoint peer)
    {
        packet[4]=1;
        using(var hmac=new HMACSHA256(Key)) {
            var hash=hmac.ComputeHash(packet,0,packet.Length-Drive424InputProtocol.Mac);
            Buffer.BlockCopy(hash,0,packet,packet.Length-hash.Length,hash.Length);
        }
        relay.Send(packet,packet.Length,peer);
    }
    [Test] public void FullMotionIsPublishedOnlyForTheMatchingAuthenticatedEchoAndClearsOnStop()
    {
        using var relay=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));relay.Client.ReceiveTimeout=1000;
        using var client=new Drive424InputClient(Admission(relay));Assert.That(client.Start(),Is.True);
        var original=Motion();var controls=Drive424InputMotion.Controls(original);client.Step(controls,false,original);
        IPEndPoint peer=null;var request=relay.Receive(ref peer);
        Assert.That(request.Length,Is.EqualTo(Drive424InputProtocol.Header+Ticket.Length+Drive424InputProtocol.Mac),"No wire fields were added");
        Assert.That(client.HasReturnedMotion,Is.False);
        var altered=(byte[])request.Clone();altered[28]^=1;Reply(relay,altered,peer);Thread.Sleep(5);
        var current=Motion();current.position+=Vector3.one*100;client.Step(Drive424InputMotion.Controls(current),true,current);
        Assert.That(client.HasReturnedMotion,Is.False,"A signed but changed echoed position must not release local motion");
        Reply(relay,request,peer);double deadline=Drive424InputClient.Now+1;
        while(!client.HasReturnedMotion&&Drive424InputClient.Now<deadline){client.Step(Drive424InputMotion.Controls(current),true,current);Thread.Sleep(1);}
        Assert.That(client.HasReturnedMotion,Is.True);
        Assert.That(client.LatestMotion.position,Is.EqualTo(original.position));Assert.That(client.LatestMotion.velocity,Is.EqualTo(original.velocity));
        Assert.That(client.LatestMotion.angularVelocity,Is.EqualTo(original.angularVelocity));Assert.That(client.LatestMotion.rotation,Is.EqualTo(original.rotation));
        Assert.That(client.LatestMotion.sequence,Is.EqualTo(client.Latest.sequence));
        client.Stop();Assert.That(client.HasReturnedMotion,Is.False);
    }
    [Test] public void InconsistentOrNonFiniteLocalMotionNeverReachesThePeer()
    {
        var motion=Motion();var controls=Drive424InputMotion.Controls(motion);motion.velocity.y=float.NaN;
        Assert.That(Drive424InputMotion.Matches(controls,motion),Is.False);
        using var echo=Drive424LiveConnection.CreateEditorEcho();double now=Drive424PairClient.Now;
        motion.sequence=1;motion.sentAt=now;motion.sourceTime=Time.fixedTimeAsDouble;motion.simulationRate=1;motion.timed=true;
        Assert.That(echo.AcceptEditorEcho(motion,now),Is.False);Assert.That(echo.Peer(1).HasSnapshot,Is.False);
    }
    [Test] public void EchoContainerHasOnePeerAndNoSocketAndRejectsStaleMotion()
    {
        using var echo=Drive424LiveConnection.CreateEditorEcho();Assert.That(echo.Running,Is.True);Assert.That(echo.IsEditorEcho,Is.True);
        Assert.That(typeof(Drive424LiveConnection).GetField("socket",Hidden).GetValue(echo),Is.Null);
        Assert.That(echo.Peer(0),Is.Null);Assert.That(echo.Peer(1),Is.Not.Null);
        for(int i=2;i<Drive424LiveConnection.Capacity;i++)Assert.That(echo.Peer(i),Is.Null);
        var motion=Motion();double now=Drive424PairClient.Now;motion.sequence=1;motion.sentAt=now-1;motion.sourceTime=Time.fixedTimeAsDouble;motion.simulationRate=1;motion.timed=true;
        Assert.That(echo.AcceptEditorEcho(motion,now),Is.False);
        echo.Dispose();Assert.That(echo.Running,Is.False);
    }
    [UnityTest] public IEnumerator PhysicsCameraVisualsNeverPassToNewPeersOrBots()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 4; i++) yield return null;
        VerifyIndependentCameraVisuals();
        yield return new ExitPlayMode();
    }
    static void VerifyIndependentCameraVisuals()
    {
        var source = GameObject.Find("PERRINN 424 Le Mans").GetComponent<Perrinn424CarController>();
        var controller = Object.FindObjectOfType<Perrinn424.CameraSystem.CameraController>();
        var previous = controller.CurrentMode;
        controller.SetMode(Perrinn424.CameraSystem.CameraController.Mode.SmoothFollow);
        var body = source.transform.Find("424 Onshape Body");
        var renderers = body.GetComponentsInChildren<Renderer>(true);
        var materials = renderers.Select(r => r.sharedMaterials).ToArray();
        var shadows = renderers.Select(r => r.shadowCastingMode).ToArray();
        var wheels = source.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true);
        var gizmos = wheels.Select(w => w.alwaysShowGizmos).ToArray();
        var mode = controller.physicsCameraRear.GetComponent<Perrinn424.CameraSystem.PhysicsCameraMode>();
        var hidden = mode.disableGameObjects.Where(o => o).ToArray();
        var active = hidden.Select(o => o.activeSelf).ToArray();
        try {
            foreach (bool physics in new[] { false, true })
            foreach (bool bot in new[] { false, true }) {
                controller.SetMode(physics ? Perrinn424.CameraSystem.CameraController.Mode.PhysicsRear
                    : Perrinn424.CameraSystem.CameraController.Mode.SmoothFollow);
                var viewedMaterials = renderers.Select(r => r.sharedMaterials).ToArray();
                var viewedGizmos = wheels.Select(w => w.alwaysShowGizmos).ToArray();
                using var echo = Drive424LiveConnection.CreateEditorEcho();
                double now = Drive424PairClient.Now;
                var state = Drive424PairClient.Capture(source);
                state.sequence = 1; state.slot = 1; state.replayBot = bot;
                state.sentAt = now; state.sourceTime = Time.fixedTimeAsDouble;
                state.simulationRate = 1; state.timed = true;
                Assert.That(echo.AcceptEditorEcho(state, now), Is.True);
                using var clone = new Drive424PairClone(source, echo.Peer(1));
                var copiedRenderers = clone.Root.transform.Find("424 Onshape Body").GetComponentsInChildren<Renderer>(true);
                var copiedWheels = clone.Root.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true);
                Assert.That(copiedWheels.Select(w => w.alwaysShowGizmos), Is.EqualTo(gizmos));
                for (int i = 0; i < renderers.Length; i++) {
                    Assert.That(copiedRenderers[i].sharedMaterials, Is.EqualTo(materials[i]));
                    Assert.That(copiedRenderers[i].shadowCastingMode, Is.EqualTo(shadows[i]));
                    Assert.That(renderers[i].sharedMaterials, Is.EqualTo(viewedMaterials[i]), "Spawning preserves the viewed car");
                }
                Assert.That(wheels.Select(w => w.alwaysShowGizmos), Is.EqualTo(viewedGizmos));
                for (int i = 0; i < hidden.Length; i++) {
                    var copy = clone.Root.transform.Find(AnimationUtility.CalculateTransformPath(hidden[i].transform, source.transform));
                    Assert.That(copy.gameObject.activeSelf, Is.EqualTo(active[i]));
                }
                controller.SetMode(Perrinn424.CameraSystem.CameraController.Mode.SmoothFollow);
                for (int i = 0; i < renderers.Length; i++)
                    Assert.That(copiedRenderers[i].sharedMaterials, Is.EqualTo(materials[i]), "Leaving Physics must not invalidate clone materials");
            }
        } finally { controller.SetMode(previous); }
    }
    [UnityTest] public IEnumerator PeersAndReplayBotsUseOneContactAndKeepTheDrivenCarAtSeven()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");yield return new EnterPlayMode();
        for(int i=0;i<4;i++)yield return null;
        yield return VerifySharedCloneContacts();
        yield return new ExitPlayMode();
    }
    static IEnumerator VerifySharedCloneContacts()
    {
        var source=GameObject.Find("PERRINN 424 Le Mans").GetComponent<Perrinn424CarController>();
        var ownWheels=source.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true);
        var original=ownWheels.Select(w=>JsonUtility.ToJson(w.wheelProperties)).ToArray();
        Assert.That(ownWheels.Length,Is.EqualTo(4));
        Assert.That(ownWheels.All(w=>w.wheelProperties.contactQueries==7),Is.True);
        foreach(bool bot in new[]{false,true}) {
            using var echo=Drive424LiveConnection.CreateEditorEcho();
            double now=Drive424PairClient.Now;
            var state=Drive424PairClient.Capture(source);state.sequence=1;state.slot=1;state.replayBot=bot;
            state.sentAt=now;state.sourceTime=Time.fixedTimeAsDouble;state.simulationRate=1;state.timed=true;
            Assert.That(echo.AcceptEditorEcho(state,now),Is.True);
            using var clone=new Drive424PairClone(source,echo.Peer(1));
            var wheels=clone.Root.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true);
            Assert.That(wheels.Length,Is.EqualTo(4));
            Assert.That(wheels.All(w=>w.wheelProperties.contactQueries==1),Is.True,"Configured before the first physics step");
            double until=Time.fixedTimeAsDouble+Time.fixedDeltaTime*3;int frames=0;
            while(Time.fixedTimeAsDouble<until && frames++<300)yield return null;
            Assert.That(Time.fixedTimeAsDouble,Is.GreaterThanOrEqualTo(until));
            for(int i=0;i<wheels.Length;i++) {
                var expected=JsonUtility.FromJson<VehiclePhysics.KinematicWheel.WheelProperties>(original[i]);expected.contactQueries=1;
                Assert.That(JsonUtility.ToJson(wheels[i].wheelProperties),Is.EqualTo(JsonUtility.ToJson(expected)),"Only contact sampling changes");
                var core=wheels[i].api.GetType().GetFields(Hidden).Single(f=>f.FieldType==typeof(VehiclePhysics.KinematicWheel)).GetValue(wheels[i].api);
                var contacts=typeof(VehiclePhysics.KinematicWheel).GetField("contactArray").GetValue(core);
                Assert.That(((Array)contacts.GetType().GetField("queries").GetValue(contacts)).Length,Is.EqualTo(1),"Actual live query count");
            }
            Assert.That(clone.Input.Collisions.ReplayBot,Is.EqualTo(bot));
            Assert.That(ownWheels.Select(w=>JsonUtility.ToJson(w.wheelProperties)),Is.EqualTo(original));
        }
    }
    [UnityTest] public IEnumerator LivePackKeepsOnlyTwoPhysicalRootsAndRefillsAfterDeparture()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity"); yield return new EnterPlayMode();
        for (int i = 0; i < 4; i++) yield return null;
        yield return ExercisePhysicsBudget();
        yield return new ExitPlayMode();
    }
    static IEnumerator ExercisePhysicsBudget()
    {
        var source = GameObject.Find("PERRINN 424 Le Mans").GetComponent<Perrinn424CarController>();
        using var echo = Drive424LiveConnection.CreateEditorEcho();
        var peers = (Drive424PairClient[])typeof(Drive424LiveConnection).GetField("peers", Hidden).GetValue(echo);
        for (int slot = 2; slot < peers.Length; slot++) peers[slot] = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        var runtime = Drive424LiveRuntime.Attach(source, new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),slot = 0}, "", "white", echo);
        var remotes = (Array)typeof(Drive424LiveRuntime).GetField("remotes", Hidden).GetValue(runtime);
        var update = typeof(Drive424LiveRuntime).GetMethod("UpdateDetails", Hidden);
        var roots = new int[6]; uint sequence = 0; bool removed = false;
        try {
            for (int frame = 0; frame < 90; frame++) {
                double now = Drive424PairClient.Now;
                for (int slot = 1; slot <= 5; slot++) {
                    if (removed && slot == 1) continue;
                    var state = Drive424PairClient.Capture(source); state.sequence = ++sequence; state.slot = 1;
                    state.position += source.transform.right * (slot * 6); state.replayBot = true;
                    state.sentAt = now; state.sourceTime = Time.fixedTimeAsDouble; state.simulationRate = 1; state.timed = true;
                    Assert.That((bool)typeof(Drive424PairClient).GetMethod("AcceptEditorEcho", Hidden).Invoke(peers[slot], new object[] {state, now}), Is.True);
                    if (frame != 0) continue;
                    var clone = new Drive424PairClone(source, peers[slot], false);
                    Assert.That(clone.Input.PhysicsActive, Is.False, "New peers start suspended before selection");
                    var remote = remotes.GetValue(slot); var type = remote.GetType();
                    type.GetField("Clone").SetValue(remote, clone);
                    type.GetField("Colliders").SetValue(remote, clone.Root.GetComponentsInChildren<Collider>(true));
                    type.GetField("Epoch").SetValue(remote, peers[slot].ReferenceEpoch);
                    roots[slot] = clone.Root.GetInstanceID();
                }
                update.Invoke(runtime, null);
                Assert.That(runtime.EditorPhysicsCloneCount, Is.LessThanOrEqualTo(2));
                if (frame == 30 || frame == 75) {
                    Assert.That(runtime.EditorPhysicsCloneCount, Is.EqualTo(2));
                    int nearest = removed ? 2 : 1;
                    for (int slot = nearest; slot <= 5; slot++) {
                        Assert.That(runtime.EditorCloneCar(slot).GetInstanceID(), Is.EqualTo(roots[slot]));
                        Assert.That(runtime.EditorDetail(slot).Level, Is.EqualTo(slot <= nearest + 1
                            ? Drive424CloneDetailLevel.Physics : Drive424CloneDetailLevel.Predicted));
                        if (slot > nearest + 1) {
                            Assert.That(runtime.EditorCloneCar(slot).GetComponentsInChildren<Rigidbody>(true).All(b => b.isKinematic), Is.True);
                            Assert.That(runtime.EditorCloneCar(slot).GetComponentsInChildren<Collider>(true).All(c => !c.enabled), Is.True);
                        }
                    }
                }
                if (frame == 35) {
                    typeof(Drive424LiveRuntime).GetMethod("Remove", Hidden).Invoke(runtime, new object[] {1});
                    peers[1].Dispose(); removed = true;
                    update.Invoke(runtime, null);
                    Assert.That(runtime.EditorPhysicsCloneCount, Is.EqualTo(2), "Departure immediately frees a slot");
                }
                // Physics selection is throttled in wall time. Fast batch rendering
                // must still allow its 200 ms window before the frame-count assertions.
                yield return new WaitForSecondsRealtime(.01f);
            }
        } finally { Object.DestroyImmediate(runtime); for (int slot = 2; slot < peers.Length; slot++) peers[slot].Dispose(); }
    }
    [UnityTest] public IEnumerator OneProductionRootSuspendsAndResumesAllPhysicsWhileDriving()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");yield return new EnterPlayMode();
        for(int i=0;i<4;i++)yield return null;
        yield return ExerciseTiersAfterReload();
        yield return new ExitPlayMode();
    }
    [UnityTest] public IEnumerator SustainedPhysicsRemainsVerticallyStableThroughTheFirstCorners()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");yield return new EnterPlayMode();
        for(int i=0;i<4;i++)yield return null;
        yield return ExerciseTiersAfterReload(true);
        yield return new ExitPlayMode();
    }
    [UnityTest] public IEnumerator TimingCorrectionsCannotKickThePhysicalSuspension()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");yield return new EnterPlayMode();
        for(int i=0;i<4;i++)yield return null;
        yield return ExerciseTiersAfterReload(true,true);
        yield return new ExitPlayMode();
    }
    [UnityTest] public IEnumerator GridHeldSourceCannotFreezeTheRemoteChassisOrDisplaceItsWheels()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");yield return new EnterPlayMode();
        for(int i=0;i<4;i++)yield return null;
        yield return ExerciseTiersAfterReload(true,true,true);
        yield return new ExitPlayMode();
    }
    // Allocate captured locals after EnterPlayMode; Unity does not serialize C# closures.
    static IEnumerator ExerciseTiersAfterReload(bool sustained=false,bool timingJitter=false,bool gridHeld=false)
    {
        var source=GameObject.Find("PERRINN 424 Le Mans").GetComponent<Perrinn424CarController>();
        var gridHold=new Drive424GridHold();bool releasedGrid=false;
        if(gridHeld) {
            source.RaceGridHold=()=>!releasedGrid;
            gridHold.Place(source,source.GetComponent<Rigidbody>().position,source.GetComponent<Rigidbody>().rotation);
        }
        int originalId=source.GetInstanceID();
        int previousFrameRate=Application.targetFrameRate,previousVsync=QualitySettings.vSyncCount;
        QualitySettings.vSyncCount=0;Application.targetFrameRate=120;
        using var echo=Drive424LiveConnection.CreateEditorEcho();
        var runtime=Drive424LiveRuntime.AttachEditorEcho(source,echo);
        runtime.EditorUseTestGap=true;
        var pending=new System.Collections.Generic.Queue<(double At,Drive424PairProtocol.State State)>();
        uint sequence=0;double nextSend=0;
        bool[] originalProbes=null;GameObject root=null;int rootId=0,bodyId=0;float maximumResumeSpeed=0;bool injected=false;int injectedFaults=0,correctedFaults=0,observedRecoveries=0;double nextFault=0,lastFaultAt=0;
        int schedulerWarnings=0;
        Application.LogCallback watchScheduler=(message,stack,type)=> {
            if(message.Contains("RaycastScheduler"))schedulerWarnings++;
        };
        Application.logMessageReceived+=watchScheduler;
        double measureAfter=Drive424PairClient.Now+4,nextMeasure=0,sumHeightSquared=0;int heightSamples=0;float peakHeight=0;int corrections=0;
        var feedback=source.gameObject.AddComponent<Drive424LiveFeedback>();feedback.Session=runtime;
        var presentation=source.gameObject.AddComponent<Drive424ClonePresentationProbe>();presentation.Runtime=runtime;
        if(!gridHeld) {
            var autopilot=source.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>();
            if(!autopilot.IsOn)autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn,Is.True,"Driving fixture must engage its reference before sampling");
        }
        try {
            float[] gaps=sustained?new float[]{0}:new float[]{0,0,0,1.5f,6,0,-3,-9,0};
            var levels=sustained?new[]{Drive424CloneDetailLevel.Physics}:new[]{Drive424CloneDetailLevel.Physics,Drive424CloneDetailLevel.Physics,Drive424CloneDetailLevel.Physics,Drive424CloneDetailLevel.Predicted,Drive424CloneDetailLevel.Hidden,
                Drive424CloneDetailLevel.Physics,Drive424CloneDetailLevel.Predicted,Drive424CloneDetailLevel.Hidden,Drive424CloneDetailLevel.Physics};
            for(int cycle=0;cycle<gaps.Length;cycle++) {
                runtime.EditorTestGap=gaps[cycle];
                runtime.SetEditorCloneRendering(levels[cycle]!=Drive424CloneDetailLevel.Hidden);
                double end=Drive424PairClient.Now+(sustained?25:cycle==0?3:cycle==1?4.5:1.5);
                int frames=0,controls=-1,contacts=-1;bool reached=false,pinSeen=false;
                while(Drive424PairClient.Now<end && frames++<(sustained?100000:1000)) {
                    double now=Drive424PairClient.Now;
                    if(now>=nextSend) {
                        var state=Drive424PairClient.Capture(source);state.sequence=++sequence;state.slot=1;
                        state.sentAt=now;state.sourceTime=Time.fixedTimeAsDouble;state.timed=true;state.simulationRate=Time.timeScale;
                        pending.Enqueue((now+.08,state));nextSend=now+.05;
                    }
                    while(pending.Count>0 && pending.Peek().At<=now) {
                        var sent=pending.Dequeue();bool accepted=echo.AcceptEditorEcho(sent.State,now);
                        Assert.That(accepted,Is.EqualTo(now-sent.State.sentAt<=.25),"Echo freshness after a test-runner hitch: age="+(now-sent.State.sentAt)+" velocity="+sent.State.velocity+" omega="+sent.State.angularVelocity);
                        if(sustained && timingJitter && accepted && now>=measureAfter && sent.State.sequence%2==0 && corrections<30) {
                            corrections++;
                            var peer=echo.Peer(1);var anchor=peer.TrackingTimeAnchor;
                            anchor.wallAge+=corrections%2==0?.015:-.015;
                            typeof(Drive424PairClient).GetField("<TrackingTimeAnchor>k__BackingField",Hidden).SetValue(peer,anchor);
                        }
                    }
                    Assert.That(pending.Count,Is.LessThanOrEqualTo(8));
                    yield return null;
                    var detail=runtime.EditorDetail(1);if(detail==null || detail.Level!=levels[cycle])continue;
                    reached=true;
                    var current=runtime.EditorCloneCar(1);
                    if(!root){
                        root=current;originalProbes=root.GetComponentsInChildren<ReflectionProbe>(true).Select(probe=>probe.enabled).ToArray();Assert.That(originalProbes.Length,Is.GreaterThan(0));rootId=root.GetInstanceID();bodyId=root.GetComponent<Rigidbody>().GetInstanceID();
                        var view=Drive424CloneCameraView.Create(source.transform);view.Follow(root.transform);
                        typeof(Drive424LiveFeedback).GetField("cloneView",Hidden).SetValue(feedback,view);
                        typeof(Drive424LiveFeedback).GetField("cameraSlot",Hidden).SetValue(feedback,1);
                        presentation.Clone=root.transform;
                        presentation.Proxy=((GameObject)typeof(Drive424CloneCameraView).GetField("proxy",Hidden).GetValue(view)).transform;
                    }
                    Assert.That(current.GetInstanceID(),Is.EqualTo(rootId));
                    Assert.That(current.GetComponent<Rigidbody>().GetInstanceID(),Is.EqualTo(bodyId));
                    Assert.That(Object.FindObjectsOfType<Perrinn424CarController>().Length,Is.EqualTo(2),"Original plus exactly one production clone");
                    var car=root.GetComponent<Perrinn424CarController>();var input=root.GetComponent<Drive424PairInput>();
                    Assert.That(car.asyncPhysicsQueries,Is.False,"Clone contacts must be queried from the current constrained pose");
                    Assert.That(car.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true).All(w=>w.wheelProperties.contactQueries==1),Is.True,"All detail levels retain one contact per clone wheel");
                    Assert.That(source.GetComponentsInChildren<VehiclePhysics.VPKinematicWheelCollider>(true).All(w=>w.wheelProperties.contactQueries==7),Is.True,"The driven car retains seven contacts");
                    if(input.PhysicsRecoveryCount>observedRecoveries) {
                        Debug.Log("FAULT_RECOVERY cycle="+cycle+" axes="+input.LastPhysicsRecoveryAxes+" injected="+injectedFaults);
                        Assert.That((input.LastPhysicsRecoveryAxes&Drive424CloneRecoveryAxes.Motion)!=0 || injected,
                            Is.True,"A hard recovery needs explosive motion or an injected persistent pose fault");
                        observedRecoveries=input.PhysicsRecoveryCount;
                    }
                    bool near=levels[cycle]==Drive424CloneDetailLevel.Physics;
                    if(sustained && now>=measureAfter && now>=nextMeasure) {
                        nextMeasure=now+.05;
                        float heightError=car.transform.position.y-source.transform.position.y;
                        sumHeightSquared+=heightError*heightError;peakHeight=Mathf.Max(peakHeight,Mathf.Abs(heightError));heightSamples++;
                    }
                    Assert.That(car.paused,Is.EqualTo(!near));Assert.That(input.PhysicsActive,Is.EqualTo(near));
                    Assert.That(source.GetInstanceID(),Is.EqualTo(originalId));Assert.That(source.paused,Is.False);
                    Assert.That(float.IsNaN(root.transform.position.x),Is.False);
                    if(!near) {
                        var lights=root.GetComponentsInChildren<Perrinn424CollisionWarningLights>(true);
                        Assert.That(lights.Length,Is.GreaterThan(0));
                        Assert.That(lights.All(l=>!l.enabled && l.lamps.All(r=>!r || !r.enabled)),Is.True,"Rear lights remain off across render frames");
                        var aeros=root.GetComponentsInChildren<Perrinn424Aerodynamics>(true);
                        Assert.That(aeros.Length,Is.GreaterThan(0));
                        Assert.That(aeros.All(a=>!a.enabled && (!a.drsFlap || Quaternion.Angle(a.drsFlap.localRotation,Quaternion.Euler(a.drsClosedAngle,0,0))<.01f)),Is.True,"Distant DRS stays closed");
                        Assert.That(Drive424LiveFeedback.CollisionStatus(detail.Level,input.Collisions),Does.Contain("physics disabled"));
                        Assert.That(root.GetComponentsInChildren<Rigidbody>(true).All(b=>b.isKinematic&&!b.detectCollisions),Is.True);
                        Assert.That(root.GetComponentsInChildren<Collider>(true).All(c=>!c.enabled),Is.True);
                        Assert.That(root.GetComponentsInChildren<AudioSource>(true).All(a=>!a.enabled),Is.True);
                        var probes=root.GetComponentsInChildren<ReflectionProbe>(true);
                        for(int probe=0;probe<probes.Length;probe++)Assert.That(probes[probe].enabled,Is.EqualTo(originalProbes[probe] && input.PresentationVisible),"Visible graphics-only clones retain their reflections");
                        Assert.That(detail.SuspendedActorCount,Is.GreaterThan(1),"Includes generated wheel actors");
                        if(controls>=0){Assert.That(input.PositionUpdates,Is.EqualTo(controls));Assert.That(input.CollisionCount,Is.EqualTo(contacts));}
                        controls=input.PositionUpdates;contacts=input.CollisionCount;
                    } else {
                        Assert.That(root.GetComponent<Rigidbody>().isKinematic,Is.False);
                        if(gridHeld && !releasedGrid) {
                            Assert.That(source.GetComponent<Rigidbody>().isKinematic,Is.False,"The held local car must keep settling physically");
                            gridHold.Release();releasedGrid=true;
                            source.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>().ToggleStatus();
                        }
                        foreach(var actor in root.GetComponentsInChildren<Rigidbody>(true))
                            Assert.That(actor.isKinematic,Is.False,"Near clone wheel bodies must remain dynamic");
                        Assert.That(root.GetComponentsInChildren<Perrinn424CollisionWarningLights>(true).All(l=>l.enabled),Is.True);
                        Assert.That(root.GetComponentsInChildren<Perrinn424Aerodynamics>(true).All(a=>a.enabled),Is.True);
                        Assert.That(root.GetComponentsInChildren<Collider>(true).Any(c=>c.enabled),Is.True);
                        {
                            pinSeen|=input.PositionUpdates>0;
                            if(input.PositionUpdates>0 && input.TryTrackingTarget(Drive424PairClient.Now,out var pinned,out _)) {
                                var actual=current.GetComponent<Rigidbody>().position;
                                var horizontalResidual=new Vector2(actual.x-pinned.position.x,actual.z-pinned.position.z);
                                float interval=1f/Drive424CloneCadence.Hertz;
                                float travelBound=new Vector2(pinned.velocity.x,pinned.velocity.z).magnitude*interval
                                    +.5f*Drive424TrackingFilter.MaximumAcceleration*interval*interval+.003f;
                                Assert.That(horizontalResidual.magnitude,Is.LessThan(travelBound),"Physical motion stays within one correction interval of the cached target");
                            }
                            Assert.That(Vector3.Distance(current.transform.position,source.transform.position),Is.LessThan(5),"Pinned clone stays near moving source: cycle="+cycle+" injected="+injected+" resets="+input.PhysicsRecoveryCount+" axes="+input.LastPhysicsRecoveryAxes+" clone="+current.transform.position+" source="+source.transform.position+" velocity="+current.GetComponent<Rigidbody>().velocity);
                        }
                        if(correctedFaults<injectedFaults && now-lastFaultAt>=.05
                            && input.TryTrackingTarget(now,out var corrected,out _)
                            && Mathf.Abs(root.GetComponent<Rigidbody>().position.y-corrected.position.y)<.25f
                            && Quaternion.Angle(root.GetComponent<Rigidbody>().rotation,corrected.rotation)<5)
                            correctedFaults++;
                        // Apply each next fault after the previous physical recovery has settled.
                        // Rapid repeated faults still share the limiter in Drive424CloneRecoveryTests.
                        if(cycle==1 && injectedFaults<4 && correctedFaults==injectedFaults && now>=nextFault && input.PositionUpdates>5) {
                            var actor=root.GetComponent<Rigidbody>();var raised=actor.position;raised.y+=2.5f;actor.position=raised;
                            var angle=actor.rotation.eulerAngles;actor.rotation=Quaternion.Euler(angle.x,angle.y,angle.z+80);
                            injected=true;injectedFaults++;lastFaultAt=now;nextFault=now+.3;
                        }
                        Assert.That(schedulerWarnings,Is.Zero,"Wheel contact queries must remain valid through suspension and recovery");
                        // Measure ordinary tier resumes separately from the deliberate roll/height faults in cycle 1.
                        if(cycle>2)maximumResumeSpeed=Mathf.Max(maximumResumeSpeed,root.GetComponent<Rigidbody>().velocity.magnitude);
                    }
                    if(levels[cycle]==Drive424CloneDetailLevel.Predicted && detail.PredictionValid) {
                        Assert.That(Vector3.Distance(root.transform.position,detail.Prediction.position),Is.LessThan(.001f),"Plotted prediction must be the same smoothed/raw target used by the distant clone");
                        Assert.That(Quaternion.Angle(root.transform.rotation,detail.Prediction.rotation),Is.LessThan(.01f));
                    }
                    if(levels[cycle]==Drive424CloneDetailLevel.Hidden) {
                        Assert.That(root.GetComponentsInChildren<Renderer>(true).All(r=>r.forceRenderingOff && r.shadowCastingMode==UnityEngine.Rendering.ShadowCastingMode.Off),Is.True,"Hidden clones must not cast a remaining shadow");
                        Assert.That(root.GetComponentsInChildren<Projector>(true).All(p=>!p.enabled),Is.True,"Hidden clone projectors must also be off");
                    }
                    if(cycle==4){detail.RefreshRendering();runtime.SetEditorCloneRendering(true);runtime.SetEditorCloneRendering(false);}
                }
                Assert.That(reached,Is.True,"Reached tier "+levels[cycle]);
                if(levels[cycle]==Drive424CloneDetailLevel.Physics)
                    Assert.That(pinSeen,Is.True,"Pinned a fresh prediction after startup/settling");
            }
            Assert.That(source.GetComponent<Rigidbody>().velocity.magnitude,Is.GreaterThan(1),"Source was driving during tier changes");
            Assert.That(maximumResumeSpeed,Is.LessThan(120),"Resuming must not create an explosive wheel impulse");
            if(!sustained)Assert.That(runtime.EditorDetail(1).Transitions,Is.GreaterThanOrEqualTo(6));
            if(!sustained) {
                Assert.That(injected,Is.True);
                Assert.That(injectedFaults,Is.EqualTo(4),"Exercise all four independent heave/roll faults");
                Assert.That(correctedFaults,Is.EqualTo(injectedFaults),"Physical settling and bounded recovery repair every injected heave/roll fault");
                Assert.That(root.GetComponent<Drive424PairInput>().PhysicsRecoveryCount,Is.LessThanOrEqualTo(injectedFaults),"Injected faults retain bounded recovery");
            }
            if(!sustained)Assert.That(presentation.Samples,Is.GreaterThan(20));
            Debug.Log("CLONE_CAMERA_PHASE maxFarError="+presentation.MaximumError+" samples="+presentation.Samples);
            if(!sustained) {
                Assert.That(presentation.HiddenSamples,Is.GreaterThan(20));
                Assert.That(presentation.HiddenMaximumError,Is.LessThan(.001f),"Hidden camera must follow the current prediction, not the coarse vehicle pose");
                Assert.That(presentation.HiddenRootUpdates,Is.LessThanOrEqualTo(Mathf.CeilToInt((float)presentation.HiddenSeconds*5)+4),"Observing the camera must retain the hidden vehicle's 5 Hz pose budget");
                Assert.That(presentation.HiddenSamples,Is.GreaterThan(presentation.HiddenRootUpdates*2),"The camera must update faster than the hidden vehicle");
                Debug.Log("HIDDEN_CAMERA samples="+presentation.HiddenSamples+" rootUpdates="+presentation.HiddenRootUpdates+" seconds="+presentation.HiddenSeconds+" error="+presentation.HiddenMaximumError);
            }
            if(!sustained)Assert.That(presentation.MaximumError,Is.LessThan(.001f),"Camera anchors must use the distant clone pose from this frame");
            Debug.Log("UNIFIED_LOD transitions="+runtime.EditorDetail(1).Transitions+" actors="+runtime.EditorDetail(1).SuspendedActorCount+" resumeMaxSpeed="+maximumResumeSpeed);
            if(sustained) {
                Assert.That(heightSamples,Is.GreaterThan(100));
                if(timingJitter)Assert.That(corrections,Is.EqualTo(30),"Exercise thirty bounded timing reanchors through the normal prediction path");
                double rms=System.Math.Sqrt(sumHeightSquared/heightSamples);
                Debug.Log("SUSTAINED_CLONE_HEIGHT rms="+rms+" peak="+peakHeight+" samples="+heightSamples+" corrections="+corrections+" resets="+root.GetComponent<Drive424PairInput>().PhysicsRecoveryCount);
                Assert.That(rms,Is.LessThan(.05),"Sustained physics root-height RMS relative to original");
                Assert.That(peakHeight,Is.LessThan(.25),"No recovery-induced launch through the first corners");
                Assert.That(runtime.EditorCloneCar(1).GetComponent<Drive424PairInput>().PhysicsRecoveryCount,Is.Zero,"Ordinary road features must not trigger recovery");
            }
        } finally {
            gridHold.Release();
            if(gridHeld)source.RaceGridHold=null;
            Application.targetFrameRate=previousFrameRate;QualitySettings.vSyncCount=previousVsync;
            Application.logMessageReceived-=watchScheduler;if(presentation)Object.DestroyImmediate(presentation);if(feedback)Object.DestroyImmediate(feedback);if(runtime)Object.DestroyImmediate(runtime);}
    }
}

[DefaultExecutionOrder(20000)]
public sealed class Drive424ClonePresentationProbe:MonoBehaviour
{
    public Drive424LiveRuntime Runtime;
    public Transform Clone,Proxy;
    public int Samples;
    public float MaximumError,HiddenMaximumError;
    public int HiddenSamples,HiddenRootUpdates;
    public double HiddenSeconds;
    bool wasHidden;
    double previousHiddenTime;
    Vector3 previousHiddenPosition;
    void LateUpdate()
    {
        var detail=Runtime?Runtime.EditorDetail(1):null;
        if(Clone && Proxy && detail!=null && detail.Level==Drive424CloneDetailLevel.Predicted && detail.PredictionValid) {
            Samples++;MaximumError=Mathf.Max(MaximumError,Vector3.Distance(Clone.position,Proxy.position));
        }
        bool hidden=Clone && Proxy && detail!=null && detail.Level==Drive424CloneDetailLevel.Hidden && detail.PredictionValid;
        if(hidden) {
            double now=Drive424PairClient.Now;HiddenSamples++;
            HiddenMaximumError=Mathf.Max(HiddenMaximumError,Vector3.Distance(detail.Prediction.position,Proxy.position));
            if(wasHidden) {
                HiddenSeconds+=now-previousHiddenTime;
                if(Vector3.Distance(previousHiddenPosition,Clone.position)>.0001f)HiddenRootUpdates++;
            }
            previousHiddenTime=now;previousHiddenPosition=Clone.position;
        }
        wasHidden=hidden;
    }
}
