#if UNITY_EDITOR
using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424.Editor
{
    // One menu-owned invitation/session. No diagnostic capture or official lap writer.
    [InitializeOnLoad]
    public static class Drive424EditorDrivingConnection
    {
        [Serializable] sealed class Handoff
        {
            public Drive424AppearanceData driverAppearance;
            public Drive424RecordingAccess replayAccess;
        }
        static Drive424GhostEditorBridge bridge;
        static Perrinn424CarController car;
        static Drive424LiveRuntime live;
        static Drive424EditorPairAppearance appearance;
        static Drive424RecordingAccess access;
        static string scene;
        static bool ownsBackground, previousBackground;
        static Drive424EditorDrivingConnection()
        {
            Drive424EditorConnection.Toggle = Toggle;
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += state => {
                if (state == PlayModeStateChange.ExitingPlayMode) Disconnect();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Disconnect;
        }
        static void Label(string value, bool failed = false)
        {
            Drive424EditorConnection.Label = value;
            Drive424EditorConnection.Failed = failed;
        }
        static bool Stopped(Perrinn424CarController target)
        {
            var body = target ? target.GetComponent<Rigidbody>() : null;
            return body && body.velocity.magnitude <= .1f && body.angularVelocity.magnitude <= .1f;
        }
        static void Toggle()
        {
            if (bridge != null || live != null || access != null) { Disconnect(); return; }
            try {
                car = Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;
                if (!EditorApplication.isPlaying || EditorApplication.isPaused || !car || !car.isActiveAndEnabled)
                    throw new InvalidOperationException();
                if (!Stopped(car)) { car = null; Label("Stop car to connect", true); return; }
                if (car.GetComponent<Drive424LiveRuntime>() || car.GetComponent<Drive424PairRuntime>()) {
                    car = null; Label("Session already connected", true); return;
                }
                int track = Drive424InputCloneWindow.DetectTrack(car.gameObject.scene.path);
                if (track < 0) { car = null; Label("Circuit unavailable", true); return; }
                scene = car.gameObject.scene.path;
                previousBackground = Application.runInBackground; ownsBackground = true;
                Application.runInBackground = true;
                bridge = new Drive424GhostEditorBridge("https://perrinn.com", Tracks[track], paired: true, replay: true);
                Application.OpenURL(bridge.Origin + "/drive-424#editorPair=" + bridge.Nonce + "&track=" + bridge.Track);
                Label("Connecting to PERRINN… (cancel)");
            } catch { Fail(); }
        }
        static readonly string[] Tracks = { "nordschleife", "silverstone", "le-mans", "spa-francorchamps" };
        static void Tick()
        {
            if (!car) { if (bridge != null || live != null || access != null) Disconnect(); return; }
            if (!EditorApplication.isPlaying || car.gameObject.scene.path != scene || SceneManager.GetActiveScene().path != scene) {
                Disconnect(); return;
            }
            if (access != null && !access.Valid) { Disconnect(); Label("PERRINN connection expired", true); return; }
            if (bridge == null) return;
            if (bridge.TryTake(out var bytes)) {
                bool accepted = false;
                try {
                    Accept(bytes);
                    accepted = true;
                    Label("Disconnect PERRINN");
                } catch { CleanupSession(); Label("PERRINN connection failed", true); }
                finally { Array.Clear(bytes, 0, bytes.Length); bridge.Complete(accepted); }
            }
            if (!bridge.Waiting) {
                bool accepted = bridge.Accepted;
                bridge.Dispose(); bridge = null;
                if (!accepted) Fail();
            }
        }
        static void Accept(byte[] bytes)
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || !car || !car.isActiveAndEnabled || !Stopped(car)
                || car.gameObject.scene.path != scene || SceneManager.GetActiveScene().path != scene
                || car.GetComponent<Drive424LiveRuntime>() || car.GetComponent<Drive424PairRuntime>())
                throw new InvalidOperationException();
            string json = Encoding.UTF8.GetString(bytes);
            var admission = JsonUtility.FromJson<Drive424PairAdmission>(json);
            var handoff = JsonUtility.FromJson<Handoff>(json);
            if (admission == null || !admission.Valid || !admission.LiveSession || admission.trackId != bridge.Track
                || handoff?.replayAccess == null || !handoff.replayAccess.Valid
                || handoff.replayAccess.accountUid != admission.accountUid || handoff.replayAccess.trackId != admission.trackId)
                throw new InvalidOperationException();
            appearance = new Drive424EditorPairAppearance(car.gameObject, handoff.driverAppearance, admission.accountUid);
            live = Drive424LiveRuntime.Attach(car, admission, handoff.driverAppearance.displayName, handoff.driverAppearance.colourId, null);
            if (!live.Running) throw new InvalidOperationException();
            access = handoff.replayAccess;
            Drive424RecordingAccess.SetEditorAccess(access, admission.accountUid, admission.trackId);
        }
        static void CleanupSession()
        {
            Drive424ReplayRuntime.CloseEditorPlayback(access);
            if (live) UnityEngine.Object.DestroyImmediate(live); live = null;
            Drive424RecordingAccess.ClearEditorAccess(access); access = null;
            appearance?.Dispose(); appearance = null;
        }
        static void Fail() { Disconnect(); Label("PERRINN connection failed", true); }
        public static void Disconnect()
        {
            bridge?.Dispose(); bridge = null;
            CleanupSession();
            car = null; scene = null;
            if (ownsBackground) Application.runInBackground = previousBackground;
            ownsBackground = false;
            Label("Connect to PERRINN");
        }
    }
}
#endif
