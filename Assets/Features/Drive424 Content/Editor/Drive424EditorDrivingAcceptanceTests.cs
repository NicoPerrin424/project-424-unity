#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using System.Linq;
using UnityEngine.UI;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;
using Perrinn424;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;

public class Drive424EditorDrivingAcceptanceTests
{
    const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
    Drive424EditorLinkStore.IVault previousVault;
    [SetUp] public void BeforeEditorLinkTest() {
        previousVault = Drive424EditorLinkStore.Vault;
        Drive424EditorLinkStore.Vault = new Drive424EditorLinkTests.MemoryVault();
    }
    [TearDown] public void AfterEditorLinkTest() {
        Drive424EditorDrivingConnection.Disconnect();
        Drive424EditorDrivingConnection.Transport = null;
        Drive424EditorLinkStore.Vault = previousVault ?? new Drive424EditorLinkStore.SystemVault();
    }
    static string openedBrowserUrl;
    static void CaptureBrowserUrl(string url) => openedBrowserUrl = url;
    [Serializable] sealed class BrowserHandoff
    {
        public int version = 1, port = 42486, slot;
        public string protocol = "D4S1", accountUid = "editor-test", trackId = "silverstone", host = "34.153.161.55";
        public string sessionId = new string('a', 32), leaseId = new string('b', 32);
        public string key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[40]);
        public long issuedAt, expiresAt, serverTime;
        public Drive424RecoveryPermission recovery;
        public Drive424AppearanceData driverAppearance;
        public Drive424RecordingAccess replayAccess;
    }
    static BrowserHandoff Handoff()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), expiry = now + 28800000;
        return new BrowserHandoff {
            issuedAt = now, expiresAt = expiry, serverTime = now,
            recovery = new Drive424RecoveryPermission { version = 1, id = new string('c', 32), token = new string('s', 80), expiresAt = expiry },
            driverAppearance = new Drive424AppearanceData {
                version = 1, accountUid = "editor-test", displayName = "424 Driver", colourId = "white",
                carSetup = new Drive424UserSetupData { schemaVersion = 1, modelRevision = 1, flap = 0, brake = 50,
                    drive = 50, regen = 50, throttle = 1, pedal = 1, overrunTorque = 0, overrunBalance = 50, hydraulicGain = 100,
                    defaults = new Drive424DefaultSetupData { revision = new string('a', 64), colourId = "white",
                        overrideIds = new string[0], values = Array.ConvertAll(Drive424DefaultCatalogue.All, d => d.Default) } }
            },
            replayAccess = new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, accountUid = "editor-test", trackId = "silverstone",
                token = "scoped.test", expiresAt = expiry,
                indexUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
                chunkUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk" }
        };
    }
    [Serializable] sealed class DefaultsUpdate { public string accountUid; public Drive424DefaultSetupData defaults; }
    static async Task<string> Post(Drive424GhostEditorBridge bridge, string route, string body)
    {
        using (var client = new System.Net.Sockets.TcpClient()) {
            await client.ConnectAsync("127.0.0.1", bridge.BoundPort);
            var stream = client.GetStream();
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            byte[] header = Encoding.ASCII.GetBytes("POST " + route + " HTTP/1.1\r\nHost: 127.0.0.1:" + bridge.BoundPort
                + "\r\nOrigin: " + bridge.Origin + "\r\nAuthorization: Bearer " + bridge.Nonce
                + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\n\r\n");
            await stream.WriteAsync(header, 0, header.Length); await stream.WriteAsync(bytes, 0, bytes.Length);
            byte[] reply = new byte[1024]; int count = await stream.ReadAsync(reply, 0, reply.Length);
            return Encoding.ASCII.GetString(reply, 0, count);
        }
    }
    static IEnumerator Wait(Task task)
    {
        double until = UnityEditor.EditorApplication.timeSinceStartup + 7;
        while (!task.IsCompleted && UnityEditor.EditorApplication.timeSinceStartup < until) yield return null;
        Assert.That(task.IsCompleted, Is.True, "Loopback delivery must complete within seven seconds");
        if (task.IsFaulted) throw task.Exception;
    }
    [UnityTest]
    public IEnumerator MovingCarCanOpenPairingAndReceiveLiveBrowserDefaults()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (var camera in UnityEngine.Object.FindObjectsOfType<VRCamera>()) {
            camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false;
        }
        foreach (var behaviour in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in UnityEngine.Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        Drive424EditorLinkStore.Vault = new Drive424EditorLinkTests.MemoryVault();
        yield return null;
        var car = UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        var type = typeof(Drive424EditorDrivingConnection);
        body.velocity = car.transform.forward * 20; body.angularVelocity = Vector3.up * .25f;
        var position = body.position; var rotation = body.rotation;
        var velocity = body.velocity; var angularVelocity = body.angularVelocity;
        openedBrowserUrl = null;
        try {
            type.GetMethod("Connect", Hidden).Invoke(null, new object[] { (Action<string>)CaptureBrowserUrl });
            Assert.That(openedBrowserUrl, Does.StartWith("https://perrinn.com/drive-424#editorPair="));
            Assert.That(Drive424EditorConnection.Failed, Is.False);
            Assert.That(Drive424EditorConnection.Label, Does.StartWith("Connecting to PERRINN"));
            Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
            Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
            int directCalls = 0; TaskCompletionSource<string> remote = null;
            Drive424EditorDrivingConnection.Transport = (token, request, cancel) => {
                directCalls++; var pending = new TaskCompletionSource<string>(); remote = pending;
                cancel.Register(() => pending.TrySetCanceled());
                Assert.That(request, Does.Contain("\"action\":\"connect\""));
                return pending.Task;
            };
            var linking = (Drive424GhostEditorBridge)type.GetField("bridge", Hidden).GetValue(null);
            Assert.That(linking.EditorLink, Is.EqualTo(Drive424EditorLinkStore.Load().Id));
            var confirmation = Post(linking, "/admission", "{\"version\":1,\"id\":\"" + linking.EditorLink + "\",\"accountUid\":\"editor-test\"}");
            yield return Wait(confirmation); yield return null;
            Assert.That(confirmation.Result, Does.Contain("204"));
            Assert.That(Drive424EditorLinkStore.Load().accountUid, Is.EqualTo("editor-test"));
            Assert.That(directCalls, Is.EqualTo(1));
            Drive424EditorDrivingConnection.Disconnect();
            Assert.That(Drive424EditorLinkStore.Load(), Is.Not.Null, "Stopping Play keeps the account link");
            openedBrowserUrl = null;
            position = body.position; rotation = body.rotation; velocity = body.velocity; angularVelocity = body.angularVelocity;
            type.GetMethod("Connect", Hidden).Invoke(null, new object[] { (Action<string>)CaptureBrowserUrl });
            Assert.That(openedBrowserUrl, Is.Null, "A remembered editor never opens the browser");
            Assert.That(directCalls, Is.EqualTo(2));
            remote.SetResult(JsonUtility.ToJson(Handoff()));
            var responseTask = (Task<string>)type.GetField("directPending", Hidden).GetValue(null);
            Assert.That(System.Threading.SpinWait.SpinUntil(() => responseTask.IsCompleted, 2000), Is.True);
            type.GetMethod("Tick", Hidden).Invoke(null, null);
            Assert.That(Drive424EditorConnection.Failed, Is.False, Drive424EditorConnection.Label);
            Assert.That(car.GetComponent<Drive424LiveRuntime>(), Is.Not.Null, Drive424EditorConnection.Label);
            Assert.That(car.GetComponent<Drive424LiveRuntime>().Running, Is.True);
            Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
            Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
            var live = car.GetComponent<Drive424LiveRuntime>();
            var recovery = (Drive424RecoveryClient)typeof(Drive424LiveConnection).GetField("recoveryClient", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(live.Connection);
            typeof(Drive424RecoveryClient).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(recovery,
                (Func<string,string,string,Task<Drive424RecoveryClient.Reply>>)((action,id,token) => Task.FromResult<Drive424RecoveryClient.Reply>(null)));
            // Cleanup in the same frame: no live UDP packets or cloud recovery calls.
        } finally { Drive424EditorDrivingConnection.Disconnect(); Drive424EditorDrivingConnection.Transport = null; openedBrowserUrl = null; }
        var model = new Drive424CarSetupModel(); Assert.That(model.Load(car), Is.True, model.Error);
        var data = model.Data(); data.brake = 63;
        data.defaults = new Drive424DefaultSetupData { revision = new string('a', 64), colourId = "white",
            overrideIds = new[] { "brake" }, values = Array.ConvertAll(Drive424DefaultCatalogue.All, d => d.Default) };
        var originalMap = car.torqueMap;
        var owned = Drive424UserSetup.Apply(car.gameObject, data);
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "silverstone", 0, paired: true, replay: true, defaults: true)) {
            try {
                // Admit only the local transport fixture; no live UDP session or production account calls.
                var admission = Post(bridge, "/admission", "{}"); byte[] bytes = null;
                double until = UnityEditor.EditorApplication.timeSinceStartup + 3;
                while (!bridge.TryTake(out bytes) && UnityEditor.EditorApplication.timeSinceStartup < until) yield return null;
                Assert.That(bytes, Is.Not.Null); bridge.Complete(true); yield return Wait(admission);
                Assert.That(admission.Result, Does.Contain("204"));
                type.GetField("car", Hidden).SetValue(null, car);
                type.GetField("scene", Hidden).SetValue(null, car.gameObject.scene.path);
                type.GetField("bridge", Hidden).SetValue(null, bridge);
                type.GetField("accountUid", Hidden).SetValue(null, "editor-test");
                Assert.That(model.Load(car), Is.True); model.Values["throttle"] = 1.9f;
                var reader = new Drive424SetupReader(car);
                for (int i = 0; i < 2; i++) {
                    var next = JsonUtility.FromJson<Drive424DefaultSetupData>(JsonUtility.ToJson(data.defaults));
                    next.revision = new string((char)('b' + i), 64);
                    next.values[Drive424DefaultCatalogue.Index("packPower")] = 825 + 25 * i;
                    next.values[Drive424DefaultCatalogue.Index("drive")] = 55 + 5 * i;
                    next.values[Drive424DefaultCatalogue.Index("brake")] = 60;
                    var delivery = Post(bridge, "/defaults", JsonUtility.ToJson(new DefaultsUpdate { accountUid = "editor-test", defaults = next }));
                    yield return Wait(delivery); Assert.That(delivery.Result, Does.Contain("204"));
                    Assert.That(reader.Capture(), Is.True, reader.Error);
                    Assert.That(reader.Map.packPowerMax, Is.EqualTo(825 + 25 * i));
                    Assert.That(reader.Map.powerBalanceDrive, Is.EqualTo((55 + 5 * i) / 100f).Within(.0001));
                    Assert.That(reader.Map.hydraulicBrakeBalance, Is.EqualTo(.63f).Within(.0001), "Personal brake override survives");
                    Assert.That(model.RefreshRunning(), Is.True); Assert.That(model.Values["throttle"], Is.EqualTo(1.9f), "Open setup draft survives");
                    Assert.That(car.GetComponent<Drive424DefaultSetup>().Data.revision, Is.EqualTo(next.revision));
                }
                var wrongOwner = Post(bridge, "/defaults", JsonUtility.ToJson(new DefaultsUpdate { accountUid = "other", defaults = data.defaults }));
                yield return Wait(wrongOwner); Assert.That(wrongOwner.Result, Does.Contain("400"));
                Assert.That(car.GetComponent<Drive424DefaultSetup>().Data.revision, Is.EqualTo(new string('c', 64)));
            } finally { Drive424EditorDrivingConnection.Disconnect(); if (owned) owned.Dispose(); }
        }
        Assert.That(car.torqueMap, Is.SameAs(originalMap));
        yield return new ExitPlayMode();
    }
    [Test]
    public void MissingRecoveryPermissionCannotStartAReplayCapableConnection()
    {
        // Matches a browser handoff without recoveryProtocol: 1. Unity supplies an empty nested object.
        var value = Handoff();
        string json = JsonUtility.ToJson(value).Replace("\"recovery\":" + JsonUtility.ToJson(value.recovery) + ",", "");
        Assert.That(json, Does.Not.Contain("\"recovery\""));
        var admission = JsonUtility.FromJson<Drive424PairAdmission>(json);
        Assert.That(admission.Valid, Is.True);
        Assert.That(admission.recovery, Is.Not.Null);
        Assert.Throws<InvalidOperationException>(() => new Drive424RecoveryClient(admission));
    }
    static IEnumerator ResetOwnedSession(Drive424LiveRuntime live, Drive424RecordingAccess replayPermission)
    {
        var retained = live.Connection;
        // The socket and recovery transport stay local during all resumed frames.
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        ((System.Net.Sockets.UdpClient)typeof(Drive424LiveConnection).GetField("socket", fields).GetValue(retained))?.Close();
        using var receiver = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var socket = new System.Net.Sockets.UdpClient();
        socket.Connect(System.Net.IPAddress.Loopback, ((System.Net.IPEndPoint)receiver.Client.LocalEndPoint).Port);
        typeof(Drive424LiveConnection).GetField("socket", fields).SetValue(retained, socket);
        // Existing setup teardown logs this independently of session/replay ownership.
        LogAssert.Expect(LogType.Error, "Destroying object multiple times. Don't use DestroyImmediate on the same object in OnDisable or OnDestroy.");
        Assert.That(Drive424SimulationRestart.Request(), Is.True);
        double until = Drive424PairClient.Now + 20;
        while (Drive424SimulationRestart.InProgress && Drive424PairClient.Now < until) yield return null;
        Assert.That(Drive424SimulationRestart.InProgress, Is.False);
        var car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
        var replacementLive = car.GetComponent<Drive424LiveRuntime>();
        typeof(Drive424EditorDrivingConnection).GetMethod("Tick", Hidden).Invoke(null, null);
        Assert.That(replacementLive.Connection, Is.SameAs(retained));
        Assert.That(Drive424RecordingAccess.Current, Is.SameAs(replayPermission), "Scene reset must retain replay with the transferred session");
    }
    static readonly int[] ResetChoices = { 0, 1, 2 };
    [UnityTest, Timeout(60000)]
    public IEnumerator MovingSilverstoneCarAcceptsNonzeroSlotWithoutRepositioningAndCanLeaveForReplay([ValueSource(nameof(ResetChoices))] int reset)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (var camera in UnityEngine.Object.FindObjectsOfType<VRCamera>()) {
            camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false;
        }
        foreach (var behaviour in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in UnityEngine.Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        Drive424EditorLinkStore.Vault = new Drive424EditorLinkTests.MemoryVault();
        yield return null;
        var car = UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        body.velocity = car.transform.forward * 20; body.angularVelocity = Vector3.up * .25f;
        var position = body.position; var rotation = body.rotation;
        var velocity = body.velocity; var angularVelocity = body.angularVelocity;
        var type = typeof(Drive424EditorDrivingConnection);
        var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "silverstone", 0, paired: true, replay: true, defaults: true);
        bool background = Application.runInBackground;
        type.GetField("car", Hidden).SetValue(null, car);
        type.GetField("scene", Hidden).SetValue(null, car.gameObject.scene.path);
        type.GetField("bridge", Hidden).SetValue(null, bridge);
        type.GetField("ownsBackground", Hidden).SetValue(null, true);
        type.GetField("previousBackground", Hidden).SetValue(null, background);
        Application.runInBackground = true;
        try {
            var handoff = Handoff(); handoff.slot = 1;
            try { type.GetMethod("AcceptTimed", Hidden).Invoke(null, new object[] { Encoding.UTF8.GetBytes(JsonUtility.ToJson(handoff)), Drive424PairClient.Now }); }
            catch (TargetInvocationException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            var live = car.GetComponent<Drive424LiveRuntime>();
            var recovery = (Drive424RecoveryClient)typeof(Drive424LiveConnection).GetField("recoveryClient", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(live.Connection);
            // Recovery/close uses this local stub. Resets below also route resumed UDP frames to loopback.
            typeof(Drive424RecoveryClient).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(recovery,
                (Func<string, string, string, Task<Drive424RecoveryClient.Reply>>)((action, id, token) => Task.FromResult<Drive424RecoveryClient.Reply>(null)));
            Assert.That(live.Running, Is.True);
            Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
            Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
            var launcher = UnityEngine.Object.FindObjectsOfType<Button>().Single(button => button.name == "Menu");
            var menu = launcher.transform.parent.Find("Desktop driving menu");
            var buttons = menu.GetComponentsInChildren<Button>(true);
            var connect = buttons.Single(button => button.name == "Connect to PERRINN");
            var exit = buttons.Single(button => button.name == "Exit driving");
            Assert.That(connect.transform.parent.name, Is.EqualTo("Session choices"),
                "The Editor connection belongs with session and replay actions");
            // Shared menu navigation/style has its own suite; this fixture verifies handoff and replay.
            Assert.That(car.GetComponent<Drive424LiveFeedback>(), Is.Null, "Normal menu connections must not attach diagnostic controls");
            Assert.That(live.Connection.CanManageSession, Is.True);
            Assert.That(Drive424RecordingAccess.Current?.Valid, Is.True);
            Assert.That(car.GetComponent<Drive424DriverLabel>().DisplayName, Is.EqualTo("424 Driver"));
            Assert.That(car.GetComponent<Drive424UserSetup>(), Is.Not.Null);
            var replayPermission = Drive424RecordingAccess.Current;
            if (reset == 2) {
                yield return ResetOwnedSession(live, replayPermission);
                car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                live = car.GetComponent<Drive424LiveRuntime>();
                buttons = UnityEngine.Object.FindObjectsOfType<Button>(true);
            }
            Assert.That(live.LeaveSession(), Is.True, "Replay must be able to suspend the admitted live session");
            Assert.That(live.Connection.Suspended, Is.True);
            if (reset == 1) {
                yield return ResetOwnedSession(live, replayPermission);
                car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                live = car.GetComponent<Drive424LiveRuntime>();
                buttons = UnityEngine.Object.FindObjectsOfType<Button>(true);
            }
            var autopilot = car.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>();
            Assert.That(autopilot.CanActivate, Is.True);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn, Is.True);
            Assert.That(Drive424RecordingAccess.Current, Is.SameAs(replayPermission));
            Assert.That(live.JoinSession(), Is.True);
            Assert.That(autopilot.IsOn, Is.False);
            var renewed = JsonUtility.FromJson<Drive424PairAdmission>(JsonUtility.ToJson(handoff));
            renewed.AnchorTime(handoff.serverTime, Drive424PairClient.Now);
            typeof(Drive424RecoveryClient).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(recovery,
                (Func<string, string, string, Task<Drive424RecoveryClient.Reply>>)((action, id, token) => Task.FromResult(new Drive424RecoveryClient.Reply {status="ready", admission=renewed})));
            recovery.Poll(Drive424PairClient.Now, out _);
            Assert.That(recovery.Poll(Drive424PairClient.Now, out var rejoined), Is.True);
            typeof(Drive424LiveConnection).GetMethod("OpenAdmission", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(live.Connection,new object[]{rejoined});
            Assert.That(live.Running, Is.True);
            Assert.That(Drive424RecordingAccess.Current, Is.SameAs(replayPermission));
            Assert.That(replayPermission.Valid, Is.True, "Leave → autopilot → rejoin retains replay permission");
            typeof(Drive424RecordingAccess).GetField("indexReads",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(replayPermission,64);
            var replayButton=buttons.Single(button=>button.name=="Enter replay mode");
            replayButton.onClick.Invoke();
            Assert.That(UnityEngine.Object.FindObjectOfType<Drive424ReplayRuntime>(), Is.Not.Null,"The actual replay action opens after rejoining");
            UnityEngine.Object.FindObjectOfType<Drive424ReplayRuntime>().Close();
        } finally { Drive424EditorDrivingConnection.Disconnect(); }
        Assert.That(Drive424RecordingAccess.Current, Is.Null);
        Assert.That(car.GetComponent<Drive424LiveRuntime>(), Is.Null);
        Assert.That(Application.runInBackground, Is.EqualTo(background));
        yield return new ExitPlayMode();
    }
}
#endif
