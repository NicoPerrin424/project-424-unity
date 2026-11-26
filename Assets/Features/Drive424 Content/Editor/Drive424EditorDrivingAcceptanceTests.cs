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
    [Serializable] sealed class BrowserHandoff
    {
        public int version = 1, port = 42486, slot;
        public string protocol = "D4S1", accountUid = "editor-test", trackId = "silverstone", host = "34.153.161.55";
        public string sessionId = new string('a', 32), leaseId = new string('b', 32);
        public string key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[40]);
        public long issuedAt, expiresAt;
        public Drive424RecoveryPermission recovery;
        public Drive424AppearanceData driverAppearance;
        public Drive424RecordingAccess replayAccess;
    }
    static BrowserHandoff Handoff()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), expiry = now + 28800000;
        return new BrowserHandoff {
            issuedAt = now, expiresAt = expiry,
            recovery = new Drive424RecoveryPermission { version = 1, id = new string('c', 32), token = new string('s', 80), expiresAt = expiry },
            driverAppearance = new Drive424AppearanceData {
                version = 1, accountUid = "editor-test", displayName = "424 Driver", colourId = "white",
                carSetup = new Drive424UserSetupData { schemaVersion = 1, modelRevision = 1, flap = 0, brake = 50,
                    drive = 50, regen = 50, throttle = 1, pedal = 1, overrunTorque = 0, overrunBalance = 50, hydraulicGain = 100 }
            },
            replayAccess = new Drive424RecordingAccess { version = 1, accountUid = "editor-test", trackId = "silverstone",
                token = "scoped.test", expiresAt = expiry,
                indexUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
                chunkUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk" }
        };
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
    [UnityTest]
    public IEnumerator SilverstoneAcceptsTheBrowserHandoffAndCanLeaveForReplay()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (var camera in UnityEngine.Object.FindObjectsOfType<VRCamera>()) {
            camera.autoInitializeVR = false; camera.forceDeviceTrackingMode = false;
        }
        foreach (var behaviour in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            if (behaviour.GetType().Name == "MotionSystemsPlatform" || behaviour.GetType().Name == "TelemetryLapWriter") behaviour.enabled = false;
        foreach (var provider in UnityEngine.Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var car = UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>(); body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
        var type = typeof(Drive424EditorDrivingConnection);
        var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "silverstone", 0, paired: true, replay: true);
        bool background = Application.runInBackground;
        type.GetField("car", Hidden).SetValue(null, car);
        type.GetField("scene", Hidden).SetValue(null, car.gameObject.scene.path);
        type.GetField("bridge", Hidden).SetValue(null, bridge);
        type.GetField("ownsBackground", Hidden).SetValue(null, true);
        type.GetField("previousBackground", Hidden).SetValue(null, background);
        Application.runInBackground = true;
        try {
            try { type.GetMethod("Accept", Hidden).Invoke(null, new object[] { Encoding.UTF8.GetBytes(JsonUtility.ToJson(Handoff())) }); }
            catch (TargetInvocationException error) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            var live = car.GetComponent<Drive424LiveRuntime>();
            var recovery = (Drive424RecoveryClient)typeof(Drive424LiveConnection).GetField("recoveryClient", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(live.Connection);
            // No frames elapse between attachment and cleanup. UDP sends never start, and close uses this local stub.
            typeof(Drive424RecoveryClient).GetField("transport", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(recovery,
                (Func<string, string, string, Task<Drive424RecoveryClient.Reply>>)((action, id, token) => Task.FromResult<Drive424RecoveryClient.Reply>(null)));
            Assert.That(live.Running, Is.True);
            var launcher = UnityEngine.Object.FindObjectsOfType<Button>().Single(button => button.name == "Menu");
            var menu = launcher.transform.parent.Find("Desktop driving menu");
            var buttons = menu.GetComponentsInChildren<Button>(true);
            var connect = buttons.Single(button => button.name == "Connect to PERRINN");
            var exit = buttons.Single(button => button.name == "Exit driving");
            Assert.That(buttons.Last(), Is.SameAs(connect), "The Editor action is the last menu action");
            Assert.That(((RectTransform)connect.transform).anchoredPosition.y,
                Is.LessThan(((RectTransform)exit.transform).anchoredPosition.y), "Connection sits below Exit driving");
            Assert.That(connect.GetComponentInChildren<Text>().fontStyle, Is.EqualTo(FontStyle.Normal));
            Assert.That(connect.targetGraphic.color, Is.Not.EqualTo(exit.targetGraphic.color));
            Assert.That(car.GetComponent<Drive424LiveFeedback>(), Is.Null, "Normal menu connections must not attach diagnostic controls");
            Assert.That(live.Connection.CanManageSession, Is.True);
            Assert.That(Drive424RecordingAccess.Current?.Valid, Is.True);
            Assert.That(car.GetComponent<Drive424DriverLabel>().DisplayName, Is.EqualTo("424 Driver"));
            Assert.That(car.GetComponent<Drive424UserSetup>(), Is.Not.Null);
            Assert.That(live.LeaveSession(), Is.True, "Replay must be able to suspend the admitted live session");
            Assert.That(live.Connection.Suspended, Is.True);
        } finally { Drive424EditorDrivingConnection.Disconnect(); }
        Assert.That(Drive424RecordingAccess.Current, Is.Null);
        Assert.That(car.GetComponent<Drive424LiveRuntime>(), Is.Null);
        Assert.That(Application.runInBackground, Is.EqualTo(background));
        yield return new ExitPlayMode();
    }
}
#endif
