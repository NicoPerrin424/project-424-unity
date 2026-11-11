#if UNITY_EDITOR
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424PairDiagnosticsWindow : EditorWindow
    {
        [SerializeField] bool localWebsite;
        [SerializeField] Drive424PairTrackingMode trackingMode = Drive424PairTrackingMode.CloneTracking;
        Perrinn424CarController car;
        Drive424GhostEditorBridge bridge;
        Drive424PairRuntime session;
        Drive424LiveRuntime liveSession;
        bool Connected => session != null || liveSession != null;
        Drive424PairRecorder recorder;
        Drive424LiveTimingRecorder liveRecorder;
        Drive424EditorPairAppearance appearance;
        string scene, status = "Press Play in the session circuit, then connect your account.", lastPath;
        bool ownsBackground, previousBackground;
        double nextDetect, nextPaint;
        static readonly string[] Tracks = { "nordschleife", "silverstone", "le-mans" };
        static string OutputDirectory => Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/Drive424PairDiagnostics"));
        [MenuItem("PERRINN 424/Simulation/Multiplayer diagnostics", priority = 11)]
        public static void Open() => GetWindow<Drive424PairDiagnosticsWindow>("Multiplayer diagnostics");
        void OnEnable() { EditorApplication.update += Tick; EditorApplication.playModeStateChanged += PlayState; AssemblyReloadEvents.beforeAssemblyReload += Disconnect; }
        void OnDisable() { EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= PlayState; AssemblyReloadEvents.beforeAssemblyReload -= Disconnect; Disconnect(); }
        void PlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Disconnect(); }
        void OnGUI()
        {
            using (new EditorGUI.DisabledScope(bridge != null || Connected)) {
                car = (Perrinn424CarController)EditorGUILayout.ObjectField("Driving car", car, typeof(Perrinn424CarController), true);
                localWebsite = EditorGUILayout.Toggle("Local website (port 4200)", localWebsite);

            }
            if (session != null && session.Running) trackingMode = session.TrackingMode;
            using (new EditorGUI.DisabledScope(bridge != null || liveSession != null)) {
                var mode = (Drive424PairTrackingMode)EditorGUILayout.EnumPopup("Tracking", trackingMode);
                if (mode != trackingMode) { trackingMode = mode; if (session != null) session.SetTrackingOptions(mode, session.ClockMode); }
                if (session != null && session.Running) {
                    var clock = (Drive424PairClockMode)EditorGUILayout.EnumPopup("Clock", session.ClockMode);
                    if (clock != session.ClockMode) session.SetTrackingOptions(session.TrackingMode, clock);
                    var rate = (Drive424PairControlRate)EditorGUILayout.EnumPopup("Control rate", session.ControlRate);
                    if (rate != session.ControlRate) session.SetControlRate(rate);
                }
            }
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || EditorApplication.isPaused || car == null
                || bridge != null || Connected || liveRecorder != null))
                if (GUILayout.Button("Connect account")) Connect();
            if (bridge != null || Connected) if (GUILayout.Button("Disconnect")) Disconnect();
            if (session != null && session.Running) {
                if (recorder != null && recorder.Recording) {
                    if (GUILayout.Button("Mark incident")) recorder.Mark("user-marker");
                    if (GUILayout.Button("Stop and save capture")) { recorder.Stop(); RememberCapture(); }
                    EditorGUILayout.LabelField("Capture", recorder.SampleCount + " / 12000 samples · 10 minute maximum");
                } else if (GUILayout.Button("Start capture")) StartCapture();
                if (recorder != null && recorder.SampleCount > 0) {
                    var sample = recorder.Latest;
                    EditorGUILayout.LabelField("Network", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "RTT {0:F0} ms · received age {1:F0} ms", sample.rttMs, sample.receiveAgeMs));
                    EditorGUILayout.LabelField("Frame / tracking", string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0:F0} ms · {1}", sample.maxFrameMs, sample.trackingError < 0 ? "unavailable" : (Mathf.Round(sample.trackingError / .05f) * .05f).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m"));
                    EditorGUILayout.LabelField("Cross-car collisions", sample.collisionGate ?? "NoClone");
                }
                if (GUILayout.Button("Select remote car") && session.Clone?.Root != null) Selection.activeGameObject = session.Clone.Root;
            }
            if (liveRecorder?.Recording == true) {
                EditorGUILayout.LabelField("Receiver timing", liveRecorder.Count + " / " + Drive424LiveTimingRecorder.MaximumSnapshots + " snapshots");
                if (GUILayout.Button("Stop and save timing")) liveRecorder.Stop("user-stopped");
            }
            EditorGUILayout.HelpBox(status, MessageType.Info);
            if (EditorApplication.isPaused && Connected) EditorGUILayout.HelpBox("Editor pause interrupts networking. Resume or disconnect before testing.", MessageType.Warning);
            if (recorder != null && !string.IsNullOrEmpty(recorder.Error)) EditorGUILayout.HelpBox(recorder.Error, MessageType.Error);
            if (recorder != null && recorder.Recording) EditorGUILayout.SelectableLabel(recorder.CapturePath, EditorStyles.wordWrappedLabel, GUILayout.Height(48));
            if (!string.IsNullOrEmpty(lastPath)) {
                EditorGUILayout.SelectableLabel(lastPath, EditorStyles.wordWrappedLabel, GUILayout.Height(48));
                if (GUILayout.Button("Show saved capture")) EditorUtility.RevealInFinder(lastPath);
            }
        }
        void Connect()
        {
            try {
                if (!EditorApplication.isPlaying || car == null || !car.isActiveAndEnabled) throw new InvalidOperationException();
                if (HasDrivingSession()) { status = "Disconnect the existing driving session first."; return; }
                if (car.GetComponent<Rigidbody>().velocity.magnitude > .1f || car.GetComponent<Rigidbody>().angularVelocity.magnitude > .1f) {
                    status = "Stop the driving car before connecting."; return;
                }
                int track = Drive424InputCloneWindow.DetectTrack(car.gameObject.scene.path);
                if (track < 0) { status = "Open the session's Nordschleife, Silverstone or Le Mans scene."; return; }
                scene = car.gameObject.scene.path;
                if (!ownsBackground) { previousBackground = Application.runInBackground; ownsBackground = true; }
                Application.runInBackground = true;
                bridge = new Drive424GhostEditorBridge(localWebsite ? "http://localhost:4200" : "https://perrinn.com", Tracks[track], paired: true);
                Application.OpenURL(bridge.Origin + "/drive-424#editorPair=" + bridge.Nonce + "&track=" + bridge.Track);
                status = "Open a live Drive 424 session in the browser, then click Connect Unity Editor.";
            } catch { Disconnect(); status = "Could not open the connection. Check Play Mode and loopback port 42487."; }
        }
        bool HasDrivingSession() => car.GetComponent<Drive424PairRuntime>() != null || car.GetComponent<Drive424LiveRuntime>() != null;
        void Tick()
        {
            if ((bridge != null || Connected) && (!EditorApplication.isPlaying || car == null || car.gameObject.scene.path != scene
                || SceneManager.GetActiveScene().path != scene)) { Disconnect(); status = "Car or circuit changed. Connect again."; }
            if (car == null && EditorApplication.isPlaying && bridge == null && !Connected && EditorApplication.timeSinceStartup >= nextDetect) {
                nextDetect = EditorApplication.timeSinceStartup + 1;
                var body = Drive424GhostCarDetection.Find(); car = body == null ? null : body.GetComponent<Perrinn424CarController>();
            }
            if (bridge != null && bridge.TryTake(out var bytes)) {
                bool accepted = false, attaching = false;
                try {
                    var admission = JsonUtility.FromJson<Drive424PairAdmission>(Encoding.UTF8.GetString(bytes));
                    if (!EditorApplication.isPlaying || EditorApplication.isPaused || car == null || !car.isActiveAndEnabled || admission == null || !admission.Valid
                        || admission.trackId != bridge.Track || car.gameObject.scene.path != scene || HasDrivingSession()
                        || car.GetComponent<Rigidbody>().velocity.magnitude > .1f || car.GetComponent<Rigidbody>().angularVelocity.magnitude > .1f)
                        throw new InvalidOperationException();
                    var presentation = JsonUtility.FromJson<Drive424EditorPairAppearance.Handoff>(Encoding.UTF8.GetString(bytes));
                    appearance = new Drive424EditorPairAppearance(car.gameObject, presentation?.driverAppearance, admission.accountUid);
                    if (admission.LiveSession) {
                        var driver = presentation.driverAppearance;
                        liveSession = Drive424LiveRuntime.Attach(car, admission, driver.displayName, driver.colourId, null);
                        if (!liveSession.Running) throw new InvalidOperationException();
                        accepted = true;
                        liveRecorder = new Drive424LiveTimingRecorder(liveSession.Connection, OutputDirectory, Drive424PairClient.Now);
                        lastPath = null;
                        status = "Recording Live Session receiver timing.";
                    } else {
                        attaching = true;
                        Drive424PairRuntime.Attach(car, admission, trackingMode);
                        session = car.GetComponent<Drive424PairRuntime>();
                        accepted = true;
                        StartCapture();
                    }
                } catch {
                    if (attaching && session == null && car != null) session = car.GetComponent<Drive424PairRuntime>();
                    if (session != null) { DestroyImmediate(session); session = null; }
                    if (liveSession != null) { DestroyImmediate(liveSession); liveSession = null; }
                    appearance?.Dispose(); appearance = null;
                    status = "Session was not accepted. Keep the car stopped and check that the browser session matches this circuit.";
                } finally { Array.Clear(bytes, 0, bytes.Length); bridge.Complete(accepted); }
            }
            if (bridge != null && !bridge.Waiting) {
                bridge.Dispose(); bridge = null;
                if (!Connected) { Disconnect(); status = "Editor invitation ended. Connect again."; }
            }
            if (session != null && !session.Running) { RememberCapture(); Disconnect(); status = "Paired driving ended. Reconnect for another run."; }
            if (liveSession != null && !liveSession.Running) Disconnect();
            liveRecorder?.CheckTime(Drive424PairClient.Now);
            RememberLiveCapture();
            RememberCapture();
            if (EditorApplication.timeSinceStartup >= nextPaint) { nextPaint = EditorApplication.timeSinceStartup + .25; Repaint(); }
        }
        void StartCapture()
        {
            if (session == null || !session.Running) return;
            try {
                if (recorder == null) recorder = car.gameObject.AddComponent<Drive424PairRecorder>();
                recorder.Begin(session, OutputDirectory, SourceFingerprint(), PidHash());
                var feedback = car.GetComponent<Drive424PairFeedback>();
                if (feedback == null) feedback = car.gameObject.AddComponent<Drive424PairFeedback>();
                feedback.Session = session; feedback.Recorder = recorder;
                status = "Recording local diagnostics.";
            } catch { status = "Could not start capture. The paired session remains connected."; }
        }
        static string PidHash()
        {
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings/Drive424ClonePid.json"));
            if (!File.Exists(path)) return "authored-defaults";
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }
        static string SourceFingerprint()
        {
            // Hash the actual shared runtime sources, including local edits; no git processes during driving.
            string root = Path.Combine(Application.dataPath, "Features/Drive424 Content/Runtime");
            using (var sha = SHA256.Create()) {
                var files = Directory.GetFiles(root, "*.cs"); Array.Sort(files, StringComparer.Ordinal);
                foreach (string path in files) {
                    byte[] bytes = Encoding.UTF8.GetBytes(Path.GetFileName(path) + "\n" + File.ReadAllText(path));
                    sha.TransformBlock(bytes, 0, bytes.Length, bytes, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }
        void RememberCapture()
        {
            if (recorder != null && !string.IsNullOrEmpty(recorder.SavedPath)) {
                lastPath = recorder.SavedPath;
                if (!recorder.Recording) status = "Capture saved (" + recorder.StopReason + "). Paired driving can continue.";
            }
        }
        void RememberLiveCapture()
        {
            if (liveRecorder?.Finished != true) return;
            lastPath = liveRecorder.SavedPath;
            status = lastPath == null ? "Could not save Live Session receiver timing." : "Live Session receiver timing saved.";
            liveRecorder = null;
        }
        void Disconnect()
        {
            if (liveRecorder != null) {
                liveRecorder.Stop("editor-disconnected");
                liveRecorder.WaitForSave();
                RememberLiveCapture();
            }
            if (recorder != null) { recorder.Stop("editor-disconnected"); RememberCapture(); DestroyImmediate(recorder); recorder = null; }
            if (session != null) { DestroyImmediate(session); session = null; }
            if (liveSession != null) { DestroyImmediate(liveSession); liveSession = null; }
            appearance?.Dispose(); appearance = null;
            bridge?.Dispose(); bridge = null;
            if (ownsBackground) { Application.runInBackground = previousBackground; ownsBackground = false; }
        }
    }
}
#endif
