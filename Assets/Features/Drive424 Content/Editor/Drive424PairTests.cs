using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn424;
using Perrinn.Drive424;

public sealed class Drive424PairTests
{
    [Test] public void RemoteAppearanceReplacesLocalPaintAndAddsTheOpponentsThreeNames()
    {
        var local = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var material = new Material(Shader.Find("Standard")) { name = "CAD White" };
        var renderer = local.GetComponent<Renderer>(); renderer.sharedMaterial = material;
        try {
            Drive424CarPaint.Apply(local, "coral");
            foreach (string colour in new[] { "blue", "white" }) {
                var remote = UnityEngine.Object.Instantiate(local);
                try {
                    // Explicitly cover engines that copy runtime property blocks during cloning.
                    Drive424CarPaint.Apply(remote, "coral");
                    Drive424CarPaint.ApplyRemote(remote, new Drive424TrafficDriver { displayName = "Alex Driver", colourId = colour });
                    var properties = new MaterialPropertyBlock(); remote.GetComponent<Renderer>().GetPropertyBlock(properties, 0);
                    var expected = colour == "white" ? material.color : new Drive424AppearanceData { colourId = colour }.Paint;
                    Assert.That(Vector4.Distance(properties.GetColor("_Color"), expected), Is.LessThan(.00001f));
                    var names = remote.GetComponent<Drive424DriverLabel>().NameRenderers;
                    Assert.That(names.Length, Is.EqualTo(3));
                    foreach (var name in names) Assert.That(name.GetComponent<TextMesh>().text, Is.EqualTo("Alex Driver"));
                    Assert.That(local.GetComponent<Drive424DriverLabel>(), Is.Null);
                    renderer.GetPropertyBlock(properties, 0);
                    Assert.That(Vector4.Distance(properties.GetColor("_Color"), new Drive424AppearanceData { colourId = "coral" }.Paint), Is.LessThan(.00001f));
                } finally { UnityEngine.Object.DestroyImmediate(remote); }
            }
            Assert.That(material.color, Is.EqualTo(Color.white));
        } finally { UnityEngine.Object.DestroyImmediate(local); UnityEngine.Object.DestroyImmediate(material); }
    }
    [Test] public void ForwardedWireSnapshotPreservesPhysicsAndRequiresRecipientKeyAndRemoteSlot()
    {
        var key = Enumerable.Repeat((byte)7, 32).ToArray();
        var state = new Drive424PairProtocol.State { sequence = 12, slot = 1, sourceTime = 2.5, sentAt = 3,
            steer = -1234, throttle = 6543, gear = 2, position = new Vector3(1, 2, 3), rotation = Quaternion.Euler(4, 20, 3),
            velocity = new Vector3(5, 6, 7), angularVelocity = new Vector3(.1f, .2f, .3f) };
        var input = Drive424PairProtocol.Encode(state, new byte[128], key);
        var forwarded = new byte[128]; Array.Copy(input, forwarded, 96);
        forwarded[4] = 1; forwarded[5] = forwarded[6] = 0; Drive424PairProtocol.Sign(forwarded, key);
        Assert.That(Drive424PairProtocol.Decode(forwarded, key, 0, out var result), Is.True);
        Assert.That(result.position, Is.EqualTo(state.position)); Assert.That(result.velocity, Is.EqualTo(state.velocity));
        Assert.That(result.angularVelocity, Is.EqualTo(state.angularVelocity)); Assert.That(result.sourceTime, Is.EqualTo(2.5));
        Assert.That(result.steer, Is.EqualTo(-1234)); Assert.That(result.throttle, Is.EqualTo(6543));
        Assert.That(Drive424PairProtocol.Decode(forwarded, new byte[32], 0, out result), Is.False);
        Assert.That(Drive424PairProtocol.Decode(forwarded, key, 1, out result), Is.False);
        forwarded[72] ^= 1; Assert.That(Drive424PairProtocol.Decode(forwarded, key, 0, out result), Is.False);
    }
    [Test] public void RelaunchContinuesSequenceInsteadOfReplayingTheOldPlayer()
    {
        uint old = Drive424PairClient.NextSequence(0, 1000000, 1000050);
        old = Drive424PairClient.NextSequence(old, 1000000, 1000100);
        uint reopened = Drive424PairClient.NextSequence(0, 1000000, 1001000);
        Assert.That(reopened, Is.GreaterThan(old));
        Assert.That(Drive424PairClient.NextSequence(reopened, 1000000, 1001000), Is.GreaterThan(reopened));
    }
    [Test] public void EstablishedPlayerRecreatesRemoteCarAndKeepsItsConnectionAcrossLocalReset()
    {
        const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
        var staging = new GameObject("Inactive paired source"); staging.SetActive(false);
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        var spawn = new Vector3(60, 1, 60);
        ground.transform.position = new Vector3(spawn.x, 0, spawn.z);
        var key = new byte[32];
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4P1", slot = 0,
            accountUid = "driver", sessionId = new string('a', 32), trackId = "nordschleife",
            host = "34.153.161.55", port = 42486, issuedAt = now, expiresAt = now + Drive424PairAdmission.Lifetime,
            key = Convert.ToBase64String(key), ticket = Convert.ToBase64String(new byte[128]) };
        bool previousBackground = Application.runInBackground;
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            Drive424PairRuntime.Attach(source.GetComponent<Perrinn424CarController>(), admission);
            var runtime = source.GetComponent<Drive424PairRuntime>();
            using var client = runtime.Client;
            var update = typeof(Drive424PairRuntime).GetMethod("Update", instanceFields);
            var lastReceive = typeof(Drive424PairClient).GetField("lastReceive", instanceFields);
            var socketField = typeof(Drive424PairClient).GetField("socket", instanceFields);
            using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                ((UdpClient)socketField.GetValue(client)).Dispose();
                socketField.SetValue(client, socket);
                socket.Connect((IPEndPoint)relay.Client.LocalEndPoint);
                var destination = (IPEndPoint)socket.Client.LocalEndPoint;
                void Deliver(uint sequence, double sourceTime) {
                    var state = new Drive424PairProtocol.State { slot = 1, sequence = sequence, sourceTime = sourceTime,
                        sentAt = sourceTime, rotation = Quaternion.identity, position = spawn, timed = true, simulationRate = 1 };
                    var packet = Drive424PairProtocol.Encode(state, Array.Empty<byte>(), key, 1);
                    relay.Send(packet, packet.Length, destination);
                    Assert.That(System.Threading.SpinWait.SpinUntil(() => socket.Available > 0, 1000), Is.True);
                    update.Invoke(runtime, null);
                }

                Physics.SyncTransforms();
                Deliver(7, 50);
                var first = runtime.Clone;
                Assert.That(first, Is.Not.Null);

                lastReceive.SetValue(client, Drive424PairClient.Now - 6);
                typeof(Drive424PairClient).GetField("nextSend", instanceFields).SetValue(client, 0d);
                int sentBefore = client.SentCount;
                update.Invoke(runtime, null);
                Assert.That(runtime.Running, Is.True);
                Assert.That(runtime.Clone, Is.Null);
                Assert.That(first.Root, Is.Null);
                Assert.That(client.Tracking.HasReference, Is.False);
                Assert.That(client.SentCount, Is.EqualTo(sentBefore + 1));

                lastReceive.SetValue(client, Drive424PairClient.Now - 121);
                typeof(Drive424PairRuntime).GetField("nextSpawnCheck", instanceFields).SetValue(runtime, 0d);
                Deliver(7, 50);
                Assert.That(runtime.Running, Is.True);
                Assert.That(runtime.Clone, Is.Null, "A replay cannot recreate the remote car");

                Deliver(8, 1);
                Assert.That(runtime.Clone, Is.Not.Null);
                Assert.That(runtime.Clone, Is.Not.SameAs(first));
                Assert.That(runtime.Clone.Root.GetComponent<Rigidbody>().position, Is.EqualTo(spawn));
                Assert.That(client.TrackingState.sourceTime, Is.EqualTo(1));
                Assert.That(runtime.Clone.Root.GetComponent<Drive424PairCollisions>().IsColliding, Is.False);

                int sentBeforeReset = client.SentCount;
                var detached = (Drive424PairClient)typeof(Drive424PairRuntime)
                    .GetMethod("DetachForReset", instanceFields).Invoke(runtime, null);
                Assert.That(runtime.Running, Is.False);
                Assert.That(runtime.Clone, Is.Null);
                Assert.That(detached, Is.SameAs(client));
                UnityEngine.Object.DestroyImmediate(source);
                Assert.That(client.Running, Is.True);

                source = UnityEngine.Object.Instantiate(prefab, staging.transform);
                typeof(Drive424PairRuntime).GetMethod("AttachAfterReset", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { source.GetComponent<Perrinn424CarController>(), admission, detached });
                runtime = source.GetComponent<Drive424PairRuntime>();
                Assert.That(runtime.Running, Is.True);
                Assert.That(runtime.Client, Is.SameAs(client));
                Assert.That(client.SentCount, Is.EqualTo(sentBeforeReset));
                Deliver(9, 1.05);
                Assert.That(runtime.Clone, Is.Not.Null);

                admission.expiresAt = now - 1;
                update.Invoke(runtime, null);
                Assert.That(runtime.Running, Is.False);
                Assert.That(runtime.Clone, Is.Null);
            }
        } finally {
            UnityEngine.Object.DestroyImmediate(staging);
            UnityEngine.Object.DestroyImmediate(ground);
            Application.runInBackground = previousBackground;
        }
    }
    [Test] public void EightHourAndLegacyAdmissionsPreserveTheirSequenceOriginsAndPacketBudgets()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4P1", slot = 0,
            accountUid = "driver", sessionId = new string('a', 32), trackId = "le-mans",
            host = "34.153.161.55", port = 42486, issuedAt = now, expiresAt = now + 28800000 };
        Assert.That(admission.Valid, Is.True);
        Assert.That(admission.SequenceOrigin, Is.EqualTo(now));
        Assert.That(admission.PacketBudget, Is.EqualTo(576000));
        uint before = Drive424PairClient.NextSequence(0, admission.SequenceOrigin, now + 14400000);
        uint reopened = Drive424PairClient.NextSequence(0, admission.SequenceOrigin, now + 14400100);
        Assert.That(reopened, Is.GreaterThan(before));
        admission.expiresAt = now + 3600000;
        Assert.That(admission.Valid, Is.True);
        Assert.That(admission.PacketBudget, Is.EqualTo(72000));
        admission.issuedAt = 0;
        Assert.That(admission.Valid, Is.False, "An hour-long handoff must include its issue time");
        admission.expiresAt = now + 600000;
        Assert.That(admission.Valid, Is.True);
        Assert.That(admission.SequenceOrigin, Is.EqualTo(now));
        Assert.That(admission.PacketBudget, Is.EqualTo(12000));
        admission.issuedAt = now; admission.expiresAt = now + 28800001;
        Assert.That(admission.Valid, Is.False);
        admission.expiresAt = now - 1;
        Assert.That(admission.Valid, Is.False);
    }
    [Test] public void RemoteCommandsAreProcessedOnceAndStaleControlsBrakeWithoutChangingPose()
    {
        var root = new GameObject("Inactive paired input"); root.SetActive(false);
        try {
            var body = root.AddComponent<Rigidbody>(); var car = root.AddComponent<Perrinn424CarController>();
            car.steering.steeringWheelRange = 360; Vector3 initial = body.position;
            var state = new Drive424PairProtocol.State { steer = 1000, throttle = 6200, gear = 2, lift = true };
            Drive424PairInput.Apply(car, true, state);
            var custom = car.data.Get(Channel.Custom); var input = car.data.Get(Channel.Input);
            Assert.That(custom[Perrinn424Data.InputSteerAngle], Is.EqualTo(180000));
            Assert.That(custom[Perrinn424Data.InputThrottlePosition], Is.EqualTo(6200));
            Assert.That(input[InputData.AutomaticGear], Is.EqualTo((int)Gearbox.AutomaticGear.D));
            Drive424PairInput.Apply(car, false, state);
            Assert.That(input[InputData.Brake], Is.EqualTo(10000)); Assert.That(input[InputData.Throttle], Is.Zero);
            Assert.That(input[InputData.AutomaticGear], Is.EqualTo((int)Gearbox.AutomaticGear.N)); Assert.That(body.position, Is.EqualTo(initial));
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }
    static Drive424PairClient Reference(Vector3 position)
    {
        var client = (Drive424PairClient)FormatterServices.GetUninitializedObject(typeof(Drive424PairClient));
        typeof(Drive424PairClient).GetField("<Latest>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client,
            new Drive424PairProtocol.State { position = position, rotation = Quaternion.identity });
        return client;
    }
    [Test] public void CloneStripsLocalDevicesAndStartsWithCrossCarCollisionDisabled()
    {
        var staging = new GameObject("Inactive paired source"); staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            new GameObject("Relative traffic", typeof(RectTransform), typeof(Canvas)).transform.SetParent(source.transform);
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                Assert.That(clone.Root.transform.Find("Relative traffic"), Is.Null);
                Assert.That(clone.Car.GetComponent<Perrinn424CollisionPenalty>().bodyCollider.hasModifiableContacts, Is.True);
                Assert.That(source.GetComponent<Perrinn424CollisionPenalty>().bodyCollider.hasModifiableContacts, Is.False);
                Assert.That(clone.Root.GetComponentsInChildren<MonoBehaviour>(true).Any(script => script != null
                    && !Drive424PairClone.Keeps(script.GetType()) && !(script is Drive424PairInput) && !(script is Drive424PairLapProgress)
                    && !(script is Drive424DamperStepCorrection) && !(script is Drive424PairCollisions)
                    && !(script is Drive424PairAudio)), Is.False);
                foreach (var own in source.GetComponentsInChildren<Collider>(true))
                    foreach (var remote in clone.Root.GetComponentsInChildren<Collider>(true))
                        if (!own.isTrigger && !remote.isTrigger) Assert.That(Physics.GetIgnoreCollision(own, remote), Is.True);
                Assert.That(clone.Root.GetComponent<Rigidbody>().position, Is.EqualTo(new Vector3(0, 2, 12)));



            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test] public void CloneCreatedFromGridHeldDriverStartsWithDynamicChassis()
    {
        var staging = new GameObject("Inactive grid-held source"); staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            var sourceBody = source.GetComponent<Rigidbody>();
            sourceBody.isKinematic = true;
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                Assert.That(clone.Root.GetComponent<Rigidbody>().isKinematic, Is.False,
                    "Remote chassis must not inherit the local race-grid hold");
                Assert.That(sourceBody.isKinematic, Is.True, "Creating a clone must preserve the local grid hold");
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [UnityTest, Timeout(30000)]
    public IEnumerator ReplayClonesKeepAuthoredSteeringNeutralAcrossRepeatedLoads()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
            UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();
        var staging = new GameObject("Inactive steering source"); staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var seed = UnityEngine.Object.Instantiate(prefab, staging.transform);
            var neutral = Quaternion.Euler(17, 23, 31);
            seed.GetComponentInChildren<VPVisualEffects>(true).steeringWheel.localRotation = neutral;
            using (var driving = new Drive424PairClone(seed.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                driving.Root.transform.SetParent(null, true);
                yield return null;
                Assert.That(driving.Car.initialized, Is.True);
                driving.Car.paused = true;
                var sourceWheel = driving.Root.GetComponentInChildren<VPVisualEffects>(true).steeringWheel;
                foreach (float previousAngle in new[] { 125f, -85f, 40f }) {
                    var turned = neutral * Quaternion.AngleAxis(previousAngle, Vector3.forward);
                    sourceWheel.localRotation = turned;
                    using (var hold = new Drive424ReplaySourceHold(driving.Car))
                    using (var replay = hold.Create(Reference(new Vector3(0, 2, 24)))) {
                        var wheel = replay.Root.GetComponentInChildren<VPVisualEffects>(true).steeringWheel;
                        Assert.That(Quaternion.Angle(wheel.localRotation, neutral), Is.LessThan(.01f),
                            "Replay creation must remove the previous driving angle while preserving authored tilt");
                        Assert.That(Quaternion.Angle(sourceWheel.localRotation, turned), Is.LessThan(.01f),
                            "Creating or seeking replay must not move the source wheel");
                        replay.Root.transform.SetParent(null, true);
                        float initializedAt = Time.fixedTime + Time.fixedDeltaTime;
                        while (Time.fixedTime < initializedAt) yield return null;
                        Assert.That(replay.Car.initialized, Is.True);
                        replay.Car.paused = true;
                        var visuals = replay.Root.GetComponentInChildren<VPVisualEffects>(true);
                        foreach (int steer in new[] { 0, 5000, -5000 }) {
                            replay.Car.data.Get(Channel.Vehicle)[VehicleData.AidedSteer] = steer;
                            visuals.FixedUpdateVehicle(); visuals.FixedUpdateVehicle(); visuals.UpdateVehicle();
                            var expected = neutral * Quaternion.AngleAxis(-.5f * replay.Car.steering.steeringWheelRange * steer / 10000f,
                                EdyCommonTools.MathUtility.Vector(visuals.localRotationAxis));
                            Assert.That(Quaternion.Angle(wheel.localRotation, expected), Is.LessThan(.05f),
                                "Playback steering must animate around the original neutral pose");
                        }
                        using (var next = new Drive424PairClone(replay.Car, Reference(new Vector3(0, 2, 36))))
                            Assert.That(Quaternion.Angle(next.Root.GetComponentInChildren<VPVisualEffects>(true).steeringWheel.localRotation, neutral),
                                Is.LessThan(.01f), "A clone of a turned replay car must retain the same neutral pose");
                    }
                }
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
        yield return new ExitPlayMode();
    }
    [Test] public void CloneHidesCockpitDisplaysAndKeepsTheSteeringWheel()
    {
        var staging = new GameObject("Inactive cockpit source");
        staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                foreach (var part in new[] { "Onshape HUD", "424 Mini Dashboard" }) {
                    var localMeshes = source.GetComponentsInChildren<Transform>(true).Single(child => child.name == part)
                        .GetComponentsInChildren<MeshRenderer>(true);
                    var remoteMeshes = clone.Root.GetComponentsInChildren<Transform>(true).Single(child => child.name == part)
                        .GetComponentsInChildren<MeshRenderer>(true);
                    Assert.That(localMeshes.Any(renderer => renderer.enabled), Is.True, part);
                    Assert.That(remoteMeshes.Length, Is.EqualTo(localMeshes.Length), part);
                    Assert.That(remoteMeshes.Any(renderer => renderer.enabled), Is.False, part);
                }

                var steeringWheel = clone.Root.GetComponentInChildren<VPVisualEffects>(true).steeringWheel;
                Assert.That(steeringWheel, Is.Not.Null);
                Assert.That(steeringWheel.GetComponentsInChildren<MeshRenderer>(true).Any(renderer => renderer.enabled), Is.True);
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [TestCase(0)] [TestCase(.1f)] [TestCase(.3f)] [TestCase(1)] [TestCase(2)] [TestCase(5)] [TestCase(10)]
    public void ReplayAudioUsesNormalSpeedRulesAndCanRestoreAnInitiallyInactiveAudioHierarchy(float speed)
    {
        float previous=Time.timeScale;
        var staging=new GameObject("Inactive replay audio fixture");staging.SetActive(false);
        try {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source=UnityEngine.Object.Instantiate(prefab,staging.transform);
            var ownerMotor=source.GetComponentInChildren<MGUAudioUpdater>(true);
            ownerMotor.gameObject.SetActive(false); // The ordinary slow-motion callback does this.
            using(var clone=new Drive424PairClone(source.GetComponent<Perrinn424CarController>(),Reference(new Vector3(0,2,12)))) {
                var motor=clone.Root.GetComponentInChildren<MGUAudioUpdater>(true);
                var tire=clone.Root.GetComponentInChildren<VPTireAudio>(true);
                var gate=clone.Root.GetComponent<Drive424PairAudio>();
                Assert.That(motor.gameObject.activeSelf,Is.True,"The clone must be able to restore audio independently of its paused source");
                Time.timeScale=speed;gate.SetFreshness(true);
                Assert.That(motor.enabled,Is.EqualTo(speed==1));Assert.That(tire.enabled,Is.EqualTo(speed==1));
                Time.timeScale=1;gate.SetFreshness(true);
                Assert.That(motor.enabled,Is.True);Assert.That(tire.enabled,Is.True);
                Assert.That(ownerMotor.gameObject.activeSelf,Is.False,"Replay cannot change the owner's audio state");
                Time.timeScale=0;gate.SetFreshness(true);
                Assert.That(motor.enabled,Is.False);Assert.That(tire.enabled,Is.False,"Replay pause silences tyres even with a fresh recorded pose");
            }
        } finally {UnityEngine.Object.DestroyImmediate(staging);Time.timeScale=previous;}
    }

    [Test] public void RemoteAudioUsesOnlyItsOwnMotorsAndTiresAndStopsWhenStale()
    {
        var staging = new GameObject("Inactive audio source car"); staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            var ownMotor = source.GetComponentInChildren<MGUAudioUpdater>(true);
            bool ownEnabled = ownMotor.enabled;
            var ownTire = source.GetComponentInChildren<VPTireAudio>(true);
            Assert.That(ownTire.enabled, Is.True);
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                var motor = clone.Root.GetComponentInChildren<MGUAudioUpdater>(true);
                var tire = clone.Root.GetComponentInChildren<VPTireAudio>(true);
                var gate = clone.Root.GetComponent<Drive424PairAudio>();
                Assert.That(motor, Is.Not.Null); Assert.That(gate, Is.Not.Null);
                Assert.That(motor.enabled, Is.False, "No remote audio before a fresh snapshot");
                Assert.That(tire.enabled, Is.False);
                Assert.That(tire.tireSkidAudioClip, Is.SameAs(ownTire.tireSkidAudioClip));
                Assert.That(clone.Root.GetComponentInChildren<VPAudio>(true), Is.Null);
                foreach (var audio in clone.Root.GetComponentsInChildren<AudioSource>(true)) {
                    bool axle = audio == motor.frontMGU.audioSource || audio == motor.rearMGU.audioSource;
                    Assert.That(audio.enabled, Is.EqualTo(axle));
                    Assert.That(audio.playOnAwake, Is.False);
                    if (axle) {
                        Assert.That(audio.transform.IsChildOf(clone.Root.transform), Is.True);
                        Assert.That(audio.spatialBlend, Is.EqualTo(1));
                        var filter = audio.GetComponent<AudioLowPassFilter>();
                        Assert.That(filter == null || !filter.enabled, Is.True, "Do not clone the owner's cockpit filter");
                    }
                }
                foreach (var listener in clone.Root.GetComponentsInChildren<AudioListener>(true)) Assert.That(listener.enabled, Is.False);
                gate.SetFreshness(true);
                Assert.That(motor.enabled, Is.True);
                Assert.That(tire.enabled, Is.True);
                gate.SetEditorMotorMuted(true); gate.SetFreshness(true);
                Assert.That(motor.enabled, Is.False, "Graphics motor replaces only the remote motor");
                Assert.That(tire.enabled, Is.True, "Physical tyre sound remains independent");
                gate.SetEditorMotorMuted(false); gate.SetFreshness(true);
                Assert.That(motor.enabled, Is.True, "Physics mode restores its own motor");
                float normalVolume = tire.skidMaxVolume;
                var remote = clone.Input.Client.Latest;
                remote.replayBot = remote.botBlending = true;
                var latest = typeof(Drive424PairClient).GetField("<Latest>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                latest.SetValue(clone.Input.Client, remote);
                gate.AdvanceTireFade(.15f);
                Assert.That(tire.skidMaxVolume, Is.EqualTo(normalVolume * .5f).Within(.00001f));
                Assert.That(motor.enabled, Is.True, "Blending affects only tyre audio");
                gate.AdvanceTireFade(.15f);
                Assert.That(tire.skidMaxVolume, Is.Zero);
                remote.botBlending = false; latest.SetValue(clone.Input.Client, remote);
                gate.AdvanceTireFade(.5f);
                Assert.That(tire.skidMaxVolume, Is.EqualTo(normalVolume * .5f).Within(.00001f));
                gate.AdvanceTireFade(.5f);
                Assert.That(tire.skidMaxVolume, Is.EqualTo(normalVolume));
                Assert.That(ownTire.skidMaxVolume, Is.EqualTo(normalVolume), "Owner tyre audio stays untouched");
                remote.botBlending = true; latest.SetValue(clone.Input.Client, remote);
                gate.SetFreshness(false); gate.SetFreshness(true);
                Assert.That(tire.skidMaxVolume, Is.Zero, "A recreated blending bot must not squeal before fading");
                remote.replayBot = false; latest.SetValue(clone.Input.Client, remote);
                gate.AdvanceTireFade(1);
                Assert.That(tire.skidMaxVolume, Is.EqualTo(normalVolume), "A human is never muted by a bot-only flag");
                gate.SetFreshness(false);
                Assert.That(motor.enabled, Is.False);
                Assert.That(tire.enabled, Is.False);
                Assert.That(ownTire.enabled, Is.True);
                foreach (var audio in clone.Root.GetComponentsInChildren<AudioSource>(true)) Assert.That(audio.isPlaying, Is.False);
                Assert.That(ownMotor.enabled, Is.EqualTo(ownEnabled));
                Assert.That(motor.frontMGU.audioSource, Is.Not.EqualTo(ownMotor.frontMGU.audioSource));
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [UnityTest, Timeout(30000)]
    public IEnumerator RemoteTireEmittersFollowWheelSlipAndFadeWithDistance()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
            UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();

        var staging = new GameObject("Inactive tire audio source car");
        staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform);
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                var gate = clone.Root.GetComponent<Drive424PairAudio>();
                gate.enabled = false;
                clone.Root.transform.SetParent(null, true);
                float initializedAt = Time.fixedTime + Time.fixedDeltaTime;
                while (Time.fixedTime < initializedAt) yield return null;

                var tire = clone.Root.GetComponentInChildren<VPTireAudio>();
                gate.SetFreshness(true);
                Assert.That(clone.Car.wheelCount, Is.EqualTo(4));
                for (int i = 0; i < clone.Car.wheelCount; i++) {
                    var emitter = tire.GetAudioSource(i);
                    Assert.That(emitter.transform.parent, Is.EqualTo(clone.Car.wheelState[i].wheelCol.transform));
                    Assert.That(emitter.spatialBlend, Is.EqualTo(1));
                    Assert.That(emitter.rolloffMode, Is.EqualTo(AudioRolloffMode.Custom));
                    var curve = emitter.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                    Assert.That(curve.Evaluate(.2f), Is.LessThan(curve.Evaluate(.02f)));
                    Assert.That(curve.Evaluate(1f), Is.Zero.Within(.0001f));
                }

                var wheel = clone.Car.wheelState[0];
                wheel.normalizedSlip = 5;
                wheel.tireSlip = Vector2.right;
                wheel.suspensionState.normalizedLoad = 1;
                tire.FixedUpdateVehicle();
                tire.FixedUpdateVehicle();
                tire.UpdateVehicle();
                var first = tire.GetAudioSource(0);
                Assert.That(first.volume, Is.GreaterThan(0));
                Assert.That(tire.GetAudioSource(1).volume, Is.Zero);

                float previousScale=Time.timeScale;Time.timeScale=.1f;
                gate.SetFreshness(true);yield return null;
                Assert.That(first==null,Is.True,"Slow motion removes active wheel emitters like normal driving");
                Time.timeScale=previousScale;gate.SetFreshness(true);
                first=tire.GetAudioSource(0);Assert.That(first!=null,Is.True,"Normal speed restores the wheel emitters");
                gate.SetFreshness(false);
                yield return null;
                Assert.That(first == null, Is.True, "A stale snapshot removes the wheel emitter");
                gate.SetFreshness(true);
                Assert.That(tire.GetAudioSource(0) != null, Is.True, "A fresh snapshot restores the wheel emitter");
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
        yield return new ExitPlayMode();
    }

    [TestCase("blue")]
    [TestCase("white")]
    [TestCase("graphite")]
    [TestCase("burnt-copper")]
    public void ActualPairedCarHasIndependentPaintAndPhysicalNames(string colour)
    {
        var staging = new GameObject("Inactive appearance source"); staging.SetActive(false);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            Assert.That(Drive424CarPaint.Apply(source, "coral"), Is.GreaterThan(0));
            source.AddComponent<Drive424DriverLabel>().Initialize(source.transform,
                new Drive424AppearanceData { displayName = "Local Driver", colourId = "coral" });
            using (var clone = new Drive424PairClone(source.GetComponent<Perrinn424CarController>(), Reference(new Vector3(0, 2, 12)))) {
                Assert.That(clone.Root.transform.Find("Driver names"), Is.Null, "Local lettering must be removed during cloning");
                Drive424CarPaint.ApplyRemote(clone.Root, new Drive424TrafficDriver { displayName = "Alex Driver", colourId = colour });
                int painted = 0;
                foreach (var renderer in clone.Root.GetComponentsInChildren<Renderer>(true)) {
                    var materials = renderer.sharedMaterials;
                    for (int slot = 0; slot < materials.Length; slot++) {
                        var material = materials[slot];
                        if (!material || material.name != "CAD White" || !material.HasProperty("_Color")) continue;
                        var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties, slot);
                        var actual = properties.isEmpty ? material.GetColor("_Color") : properties.GetColor("_Color");
                        var expected = colour == "white" ? material.GetColor("_Color") : new Drive424AppearanceData { colourId = colour }.Paint;
                        Assert.That(Vector4.Distance(actual, expected), Is.LessThan(.00001f)); painted++;
                    }
                }
                Assert.That(painted, Is.GreaterThan(0), "The actual 424 paint material must be found");
                var labels = clone.Root.GetComponents<Drive424DriverLabel>();
                Assert.That(labels.Length, Is.EqualTo(1));
                Assert.That(labels[0].NameRenderers.Length, Is.EqualTo(3));
                foreach (var renderer in labels[0].NameRenderers) {
                    Assert.That(renderer.GetComponent<TextMesh>().text, Is.EqualTo("Alex Driver"));
                    bool whiteInk = renderer.name == "Rear left" || new Drive424AppearanceData { colourId = colour }.DarkPaint;
                    Assert.That(renderer.GetComponent<TextMesh>().color, Is.EqualTo(whiteInk ? Color.white : Color.black));
                    Assert.That(renderer.enabled && renderer.gameObject.activeSelf, Is.True);
                }
                foreach (var renderer in source.GetComponent<Drive424DriverLabel>().NameRenderers)
                    Assert.That(renderer.GetComponent<TextMesh>().text, Is.EqualTo("Local Driver"));
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test] public void CrossCarCollisionsNeedFreshAccuratePredictionAndClearBodiesWithoutASpeedRequirement()
    {
        Assert.That(Drive424PairCollisions.ShouldEnable(true, false, 0), Is.True);
        Assert.That(Drive424PairCollisions.ShouldEnable(false, false, 0), Is.False);
        Assert.That(Drive424PairCollisions.ShouldEnable(true, true, 0), Is.False);
    }
    [Test] public void CollisionGateMeasuresTheLargestChassisProbeError()
    {
        Assert.That(Drive424PairCollisions.ShouldEnable(true, false, .4f), Is.True);
        Assert.That(Drive424PairCollisions.ShouldEnable(true, false, .4001f), Is.False);
        Assert.That(Drive424PairCollisions.ShouldEnable(true, false, float.NaN), Is.False);
        Assert.That(Drive424PairCollisions.ShouldEnable(true, false, float.PositiveInfinity), Is.False);
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero, Quaternion.identity, 0, Vector3.one,
            new Vector3(.26f, 4, 0), Quaternion.identity), Is.EqualTo(.26f).Within(.0001));
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero, Quaternion.identity, 0, Vector3.one,
            new Vector3(0, 4, 0), Quaternion.identity), Is.Zero.Within(.0001));
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero, Quaternion.identity, 0, Vector3.one,
            Vector3.zero, Quaternion.Euler(0, 10, 0)), Is.GreaterThan(.4f), "Rear-point yaw error must also disable collisions");
    }
    [TestCase(false, CollisionDetectionMode.Discrete)]
    [TestCase(true, CollisionDetectionMode.ContinuousDynamic)]
    public void CrossCarImpactSharesMomentumWhenContactIsEnabled(bool rearImpact, CollisionDetectionMode detection)
    {
        bool automatic = Physics.autoSimulation;
        Physics.autoSimulation = false;
        var staging = new GameObject("Inactive collision source");
        staging.SetActive(false);
        try {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
            var source = UnityEngine.Object.Instantiate(prefab, staging.transform).GetComponent<Perrinn424CarController>();
            Vector3 centre = Vector3.up * 100;
            Vector3 direction = rearImpact ? Vector3.forward : Vector3.right;
            Vector3 playerStart = centre - direction * (rearImpact ? 4.5f : 3f);
            Vector3 remoteStart = centre + direction * (rearImpact ? 4.5f : 3f);
            using (var player = new Drive424PairClone(source, Reference(playerStart)))
            using (var remote = new Drive424PairClone(source, Reference(remoteStart))) {
                player.Root.transform.SetParent(null, true);
                remote.Root.transform.SetParent(null, true);
                var playerBody = player.Root.GetComponent<Rigidbody>();
                var remoteBody = remote.Root.GetComponent<Rigidbody>();
                playerBody.useGravity = remoteBody.useGravity = false;
                playerBody.collisionDetectionMode = remoteBody.collisionDetectionMode = detection;
                playerBody.velocity = remoteBody.velocity = Vector3.zero;
                var gate = remote.Root.GetComponent<Drive424PairCollisions>();
                gate.Configure(player.Car, remote.Car, null);
                // The two fixture clones share a template hull, so their contact
                // uses the same response as two remote cars on a live client.
                Physics.SyncTransforms();
                for (int step = 0; step <= 30; step++) gate.Evaluate(true, step * .01, 0);
                Assert.That(gate.IsColliding, Is.True);

                gate.Evaluate(true, .31, .4001f); Assert.That(gate.IsColliding, Is.True);
                gate.Evaluate(true, .37, .4001f); Assert.That(gate.IsColliding, Is.False);
                gate.Evaluate(true, .38, .4f); Assert.That(gate.IsColliding, Is.False);
                gate.Evaluate(true, .50, .4f); Assert.That(gate.IsColliding, Is.True);
                playerBody.velocity = direction * 20;
                for (int step = 0; step < 100; step++) Physics.Simulate(.004f);
                    float playerSpeed = Vector3.Dot(playerBody.velocity, direction);
                float remoteSpeed = Vector3.Dot(remoteBody.velocity, direction);
                Assert.That(playerSpeed, Is.InRange(6f, 12f));
                Assert.That(remoteSpeed, Is.InRange(8f, 14f));
                Assert.That(playerBody.mass * playerSpeed + remoteBody.mass * remoteSpeed,
                    Is.EqualTo(playerBody.mass * 20f).Within(playerBody.mass * .5f),
                    "The contact should conserve momentum along the impact direction.");
            }
        } finally {
            UnityEngine.Object.DestroyImmediate(staging);
            Physics.autoSimulation = automatic;
        }
    }
}
