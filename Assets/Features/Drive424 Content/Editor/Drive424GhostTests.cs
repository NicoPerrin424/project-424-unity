#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public class Drive424GhostTests
{
    static readonly byte[] Key = Enumerable.Repeat((byte)7, 32).ToArray();
    static readonly byte[] Ticket = Enumerable.Repeat((byte)9, 100).ToArray();
    [Test]
    public void PredictionUsesReturnedVelocityAndCapsItsHorizon()
    {
        var state = new Drive424EchoProtocol.Snapshot { position = new Vector3(20, 0, 0), rotation = Quaternion.identity,
            velocity = new Vector3(0, 0, 100), angularVelocity = Vector3.up * Mathf.PI };
        Drive424EchoProtocol.Predict(state, .05f, out Vector3 position, out Quaternion rotation);
        Assert.That(position.z, Is.EqualTo(5).Within(.0001));
        Assert.That(Quaternion.Angle(Quaternion.identity, rotation), Is.EqualTo(9).Within(.001));
        Drive424EchoProtocol.Predict(state, 10, out position, out rotation);
        Assert.That(position.z, Is.EqualTo(10).Within(.0001));
        Drive424EchoProtocol.Predict(state, -1, out position, out rotation);
        Assert.That(position, Is.EqualTo(state.position));
    }
    [Test]
    public void RawPacketsRoundTripExactlyAndRejectTamperingOrReflection()
    {
        var state = new Drive424EchoProtocol.Snapshot { sequence = 37, sentAt = 100.25,
            position = new Vector3(1234.25f, -3.5f, 9999), rotation = Quaternion.Euler(1, 140, 2),
            velocity = new Vector3(0, 0, 100), angularVelocity = new Vector3(0, 1, 0) };
        var request = Drive424EchoProtocol.Encode(state, Ticket, Key);
        Assert.That(Drive424EchoProtocol.Decode(request, Ticket, Key, out var decoded), Is.False);
        var reply = Drive424EchoProtocol.Encode(state, Ticket, Key, 1);
        Assert.That(Drive424EchoProtocol.Decode(reply, Ticket, Key, out decoded), Is.True);
        Assert.That(decoded.position, Is.EqualTo(state.position)); Assert.That(decoded.rotation, Is.EqualTo(state.rotation));
        Assert.That(decoded.sentAt, Is.EqualTo(state.sentAt)); Assert.That(decoded.velocity, Is.EqualTo(state.velocity));
        reply[19] ^= 1;
        Assert.That(Drive424EchoProtocol.Decode(reply, Ticket, Key, out decoded), Is.False);
        Assert.That(Drive424EchoProtocol.Decode(new byte[1025], Ticket, Key, out decoded), Is.False);
    }
    [Test]
    public void VisualUsesTheExactMeshMaterialAndPropertyBlocksWithoutPhysicsOrScripts()
    {
        var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var material = new Material(Shader.Find("Standard"));
        try {
            car.AddComponent<Rigidbody>(); car.AddComponent<AudioSource>();
            car.AddComponent<Drive424GhostDesktop>();
            var label = new GameObject("Driver lettering").AddComponent<TextMesh>();
            label.transform.SetParent(car.transform); label.text = "Driver"; label.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            var source = car.GetComponent<MeshRenderer>(); source.sharedMaterial = material;
            var properties = new MaterialPropertyBlock(); properties.SetColor("_Color", Color.red); source.SetPropertyBlock(properties, 0);
            using (var visual = new Drive424GhostVisual(car)) {
                Assert.That(visual.Root.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
                Assert.That(visual.Root.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
                Assert.That(visual.Root.GetComponentsInChildren<Collider>(true), Is.Empty);
                Assert.That(visual.Root.GetComponentsInChildren<AudioSource>(true), Is.Empty);
                Assert.That(visual.Root.GetComponentInChildren<TextMesh>(true).text, Is.EqualTo("Driver"));
                Assert.That(visual.Root.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(car.GetComponent<MeshFilter>().sharedMesh));
                var copy = visual.Root.GetComponent<MeshRenderer>(); Assert.That(copy.sharedMaterial, Is.SameAs(material));
                copy.GetPropertyBlock(properties, 0); Assert.That(properties.GetColor("_Color"), Is.EqualTo(Color.red));
                visual.Pose(new Vector3(10, 2, 30), Quaternion.Euler(0, 90, 0));
                Assert.That(visual.Root.transform.position, Is.EqualTo(new Vector3(10, 2, 30)));
                Assert.That(car.transform.position, Is.EqualTo(Vector3.zero));
                visual.Hide(); Assert.That(visual.Root.activeSelf, Is.False);
                UnityEngine.Object.DestroyImmediate(visual.Root);
            }
        } finally { UnityEngine.Object.DestroyImmediate(car); UnityEngine.Object.DestroyImmediate(material); }
    }
    [Test]
    public void VrMenuHidesTheTestWithoutAdmissionAndIncludesThePredictionHitTargetForAnAdmin()
    {
        var cameraRoot = new GameObject("Diagnostic camera", typeof(Camera));
        var source = UnityEngine.Object.Instantiate(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab"));
        source.GetComponentInChildren<VehiclePhysics.UI.InputSetupDialog>(true).gameObject.SetActive(false);
        var car = new GameObject("Admitted car", typeof(Rigidbody));
        try {
            var type = typeof(VehiclePhysics.UI.VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRSettingsView");
            UnityEngine.Events.UnityAction noop = () => { };
            UnityEngine.Events.UnityAction<Perrinn424.CameraSystem.CameraController.Mode> cameraAction = mode => { };
            Func<object> build = () => Activator.CreateInstance(type, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                null, new object[] { cameraRoot.GetComponent<Camera>(), source.GetComponentInChildren<VehiclePhysics.UI.InputSetupDialog>(true),
                    noop, noop, noop, noop, noop, noop, noop, noop, cameraAction }, null);
            var ordinary = build();
            var anchor = (Transform)type.GetField("anchor").GetValue(ordinary);
            Assert.That(anchor.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == "Ghost test: Off").gameObject.activeSelf, Is.False);
            var test = car.AddComponent<Drive424GhostTest>();
            test.Initialize(new Drive424EchoAdmission { version = 1, accountUid = "admin", trackId = "le-mans", host = "34.89.1.2", port = 42486,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000, ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key) });
            var actionType = typeof(VehiclePhysics.UI.VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRDrivingActions");
            var actions = Activator.CreateInstance(actionType, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                null,new object[]{cameraRoot.GetComponent<Camera>()},null);
            type.GetMethod("RefreshActions").Invoke(ordinary,new object[]{actions,null});
            var lateSettings = anchor.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == "Settings");
            var lateGhost = anchor.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == "Ghost test: Off");
            Assert.That(lateGhost.gameObject.activeSelf, Is.True);
            var settingsRect = (RectTransform)lateSettings.transform; var ghostRect = (RectTransform)lateGhost.transform;
            Assert.That(settingsRect.anchoredPosition.x + settingsRect.rect.width, Is.LessThanOrEqualTo(ghostRect.anchoredPosition.x - 8));
            UnityEngine.Object.DestroyImmediate((UnityEngine.Object)type.GetField("material", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(ordinary));
            UnityEngine.Object.DestroyImmediate((UnityEngine.Object)type.GetField("white", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(ordinary));
            UnityEngine.Object.DestroyImmediate(anchor.gameObject);
            var admitted = build();
            anchor = (Transform)type.GetField("anchor").GetValue(admitted);
            Assert.That(anchor.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == "Ghost test: Off").gameObject.activeSelf, Is.True);
            var launcher = anchor.GetComponentsInChildren<Transform>(true).Single(item => item.name == "Launcher");
            var prediction = launcher.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == "Raw");
            Assert.That(((RectTransform)prediction.transform).rect.height, Is.GreaterThanOrEqualTo(44));
            prediction.onClick.Invoke(); Assert.That(test.Mode, Is.EqualTo(Drive424GhostTest.GhostMode.Predicted));
            prediction.onClick.Invoke(); Assert.That(test.ModeLabel, Is.EqualTo("Smoothed predicted"));
            prediction.onClick.Invoke(); Assert.That(test.ModeLabel, Is.EqualTo("Constrained predicted"));
            prediction.onClick.Invoke(); Assert.That(test.Mode, Is.EqualTo(Drive424GhostTest.GhostMode.Raw));
            var pages = (System.Collections.IDictionary)type.GetField("pages", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(admitted);
            Assert.That((UnityEngine.UI.Button[])pages[launcher], Does.Contain(prediction));
            UnityEngine.Object.DestroyImmediate((UnityEngine.Object)type.GetField("material", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(admitted));
            UnityEngine.Object.DestroyImmediate((UnityEngine.Object)type.GetField("white", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(admitted));
            UnityEngine.Object.DestroyImmediate(anchor.gameObject);
        } finally { UnityEngine.Object.DestroyImmediate(car); UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(cameraRoot); }
    }
    [Test]
    public void SmoothedPredictionAdvancesAt360KphWithoutFollowingTheLocalCar()
    {
        var smoother = new Drive424GhostSmoothing();
        var state = new Drive424EchoProtocol.Snapshot { sequence = 1, sentAt = 0,
            position = Vector3.zero, rotation = Quaternion.identity, velocity = Vector3.forward * 100 };
        smoother.Pose(state, .04, .01f, out var position, out var rotation);
        Assert.That(position.z, Is.EqualTo(4).Within(.0001));
        state.sequence = 2; state.sentAt = .02; state.position = new Vector3(.2f, 0, 2);
        smoother.Pose(state, .05, 0, out position, out rotation);
        Assert.That(position.x, Is.EqualTo(0).Within(.0001));
        Assert.That(position.z, Is.EqualTo(5).Within(.0001));
        smoother.Pose(state, .06, .06f, out position, out rotation);
        Assert.That(position.x, Is.EqualTo(.1).Within(.0001));
        Assert.That(position.z, Is.EqualTo(6).Within(.0001));
        smoother.Reset(); smoother.Pose(state, .06, 0, out position, out rotation);
        Assert.That(position.x, Is.EqualTo(.2).Within(.0001));
    }
    [Test]
    public void SmoothingIsFrameRateIndependentAndSnapsLargeDiscontinuities()
    {
        Vector3 Simulate(int frames) {
            var smoother = new Drive424GhostSmoothing();
            var state = new Drive424EchoProtocol.Snapshot { sequence = 1, rotation = Quaternion.identity };
            smoother.Pose(state, 0, 0, out var p, out var q);
            state.sequence = 2; state.position = Vector3.right;
            smoother.Pose(state, 0, 0, out p, out q);
            for (int i = 0; i < frames; i++) smoother.Pose(state, .06, .06f / frames, out p, out q);
            Assert.That(p.x, Is.EqualTo(.5).Within(.0001));
            state.sequence = 3; state.position = Vector3.right * 50;
            smoother.Pose(state, .06, .01f, out p, out q);
            Assert.That(p.x, Is.EqualTo(50).Within(.0001));
            return p;
        }
        Assert.That(Simulate(2), Is.EqualTo(Simulate(8)));
    }
    [Test]
    public void ArticulationNeverFollowsSubsequentLocalCarMovement()
    {
        var car = new GameObject("Car");
        var wheel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wheel.name = "Wheel and steering"; wheel.transform.SetParent(car.transform, false);
        try {
            using (var ghost = new Drive424GhostVisual(car)) {
                var copy = ghost.Root.transform.GetChild(0);
                wheel.transform.localPosition = Vector3.up;
                wheel.transform.localRotation = Quaternion.Euler(90, 30, 0);
                wheel.SetActive(false);
                ghost.Pose(Vector3.forward * 10, Quaternion.Euler(0, 90, 0));
                Assert.That(copy.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(copy.localRotation, Is.EqualTo(Quaternion.identity));
                Assert.That(copy.gameObject.activeSelf, Is.True);
                Assert.That(ghost.Root.transform.position.z, Is.EqualTo(10));
                UnityEngine.Object.DestroyImmediate(ghost.Root);
            }
        } finally { UnityEngine.Object.DestroyImmediate(car); }
    }
    [Test]
    public void AdmissionRequiresMatchingOwnerCircuitHashAndLiveExpiry()
    {
        string path = Path.GetTempFileName();
        try {
            var value = new Drive424EchoAdmission { version = 1, accountUid = "admin", trackId = "le-mans", host = "34.89.1.2", port = 42486,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000, ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key) };
            File.WriteAllText(path, JsonUtility.ToJson(value)); string hash;
            using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
            Assert.That(Drive424EchoAdmission.Read(path, hash, "admin", "le-mans").Valid, Is.True);
            Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Read(path, hash, "other", "le-mans"));
            Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Read(path, hash, "admin", "silverstone"));
            Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Read(path, new string('0', 64), "admin", "le-mans"));
            Assert.That(Drive424EchoAdmission.Read(null, null, null, null), Is.Null);
        } finally { File.Delete(path); }
    }
}
#endif
