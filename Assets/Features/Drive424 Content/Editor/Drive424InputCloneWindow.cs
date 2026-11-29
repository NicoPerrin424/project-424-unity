#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424InputCloneWindow : EditorWindow
    {
        static readonly string[] Tracks = { "nordschleife", "silverstone", "le-mans", "spa-francorchamps" };
        static readonly string[] Names = { "Nordschleife", "Silverstone", "Le Mans", "Spa-Francorchamps" };
        static readonly string[] ManualNames = { "Choose track…", "Nordschleife", "Silverstone", "Le Mans", "Spa-Francorchamps" };
        [SerializeField] Perrinn424CarController car;
        [SerializeField] int manualTrack = -1;
        [SerializeField] string manualScenePath;
        [SerializeField] bool localWebsite;
        Drive424GhostEditorBridge bridge;
        Drive424EchoAdmission admission;
        Drive424InputClient client;
        Drive424LiveRuntime clone;
        Drive424LiveFeedback feedback;
        Drive424LiveConnection echo;
        bool ownsBackground, previousBackground;
        uint lastMotion;
        string status = "Press Play, select car one, then connect your admin account.";
        double nextPaint, nextDetection;
        Vector2 scroll;
        string connectedScenePath;
        string ScenePath => car == null ? SceneManager.GetActiveScene().path : car.gameObject.scene.path;
        int CurrentTrack { get { int detected = DetectTrack(ScenePath); return detected >= 0 ? detected : manualScenePath == ScenePath ? manualTrack : -1; } }
        public static int DetectTrack(string scenePath)
        {
            switch (scenePath) {
                case "Assets/Scenes/424 Nordschleife Scene.unity": return 0;
                case "Assets/Scenes/424 Silverstone Scene.unity": return 1;
                case "Assets/Scenes/424 Le Mans Scene.unity": return 2;
                case "Assets/Scenes/424 Spa Scene.unity": return 3;
                default: return -1;
            }
        }
        [MenuItem("PERRINN 424/Simulation/Input clone test", priority = 10)]
        public static void Open() => GetWindow<Drive424InputCloneWindow>("Input clone test");
        void OnEnable() { EditorApplication.update += Tick; EditorApplication.playModeStateChanged += PlayState; }
        void OnDisable() { EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= PlayState; Disconnect(); }
        void PlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Disconnect(); }
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new EditorGUI.DisabledScope(bridge != null || admission != null)) {
                car = (Perrinn424CarController)EditorGUILayout.ObjectField("Car one", car, typeof(Perrinn424CarController), true);
                if (GUILayout.Button("Detect driving car")) {
                    var body = Drive424GhostCarDetection.Find(); car = body == null ? null : body.GetComponent<Perrinn424CarController>();
                }
                int detected = DetectTrack(ScenePath);
                if (detected >= 0) EditorGUILayout.LabelField("Track", Names[detected]);
                else {
                    if (manualScenePath != ScenePath) { manualTrack = -1; manualScenePath = ScenePath; }
                    manualTrack = EditorGUILayout.Popup("Track", manualTrack + 1, ManualNames) - 1;
                }
                localWebsite = EditorGUILayout.Toggle("Local website (port 4200)", localWebsite);
            }
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || car == null || CurrentTrack < 0 || bridge != null || admission != null))
                if (GUILayout.Button("Connect admin account")) Connect();
            using (new EditorGUI.DisabledScope(admission == null || !admission.Valid || clone != null))
                if (GUILayout.Button("Create car two")) CreateClone();
            if (clone != null && GUILayout.Button("Remove car two")) StopClone("Car two removed. Stop car one before creating another clone.");
            if ((bridge != null || admission != null) && GUILayout.Button("Disconnect")) Disconnect();
            EditorGUILayout.HelpBox(status, MessageType.Info);
            if (client != null && client.Running) {
                float age = client.HasSnapshot ? (float)(Drive424InputClient.Now - client.Latest.sentAt) * 1000 : 0;
                EditorGUILayout.LabelField(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "RTT {0:F0} ms · p95 {1:F0} ms · age {2:F0} ms", client.Rtt, client.P95, age));
                EditorGUILayout.LabelField(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Received {0:F1} Hz · loss {1:F1}% · jitter {2:F0} ms", client.ReceiveHz, client.Loss, client.Jitter));
                EditorGUILayout.LabelField(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "↑ {0:F1} kB/s · ↓ {1:F1} kB/s", client.Upload, client.Download));
                var shown = clone ? clone.EditorViewCar(1) : null;
                using (new EditorGUI.DisabledScope(!shown))
                    if (GUILayout.Button("Select car two")) Selection.activeGameObject = shown;
            }
            EditorGUILayout.EndScrollView();
        }
        void Connect()
        {
            try {
                if (!EditorApplication.isPlaying || car == null || !car.gameObject.scene.IsValid()) throw new InvalidOperationException();
                if (CurrentTrack < 0) { status = "Choose a track for this custom scene."; return; }
                KeepEditorRunning();
                bridge = new Drive424GhostEditorBridge(localWebsite ? "http://localhost:4200" : "https://perrinn.com", Tracks[CurrentTrack]);
                connectedScenePath = ScenePath;
                Application.OpenURL(bridge.Origin + "/drive-424#editorGhost=" + bridge.Nonce + "&track=" + bridge.Track);
                status = "In your signed-in admin browser, click Connect Unity Editor, then return here.";
            } catch { Disconnect(); status = "Could not connect. Check Play Mode, car one and loopback port 42487."; }
        }
        void CreateClone()
        {
            try {
                if (car == null || !car.isActiveAndEnabled || car.GetComponent<Rigidbody>().velocity.magnitude > .1f
                    || car.GetComponent<Rigidbody>().angularVelocity.magnitude > .1f) {
                    status = "Stop car one before creating car two."; return;
                }
                if (Time.timeScale <= 0 || Time.timeScale > 2) { status = "Use simulation speed above zero and at most 2×."; return; }
                client = client ?? new Drive424InputClient(admission);
                if (!client.Start()) { status = client.Status; return; }
                echo = Drive424LiveConnection.CreateEditorEcho();
                clone = Drive424LiveRuntime.AttachEditorEcho(car, echo);
                if (!clone.Running) throw new InvalidOperationException("Clone runtime did not start.");
                feedback = car.gameObject.AddComponent<Drive424LiveFeedback>(); feedback.Session = clone;
                lastMotion = 0;
                status = "Waiting for the London echo. Drive car one or enable its autopilot; use Test gap in the Game-view panel to exercise detail levels.";
            } catch (Exception exception) { StopClone("Could not create car two: " + exception.Message); }
        }
        void Tick()
        {
            if ((bridge != null || admission != null) && (car == null || ScenePath != connectedScenePath)) {
                Disconnect(); status = "Car or circuit changed. Connect again.";
            }
            if (car == null && EditorApplication.isPlaying && bridge == null && admission == null
                && EditorApplication.timeSinceStartup >= nextDetection) {
                nextDetection = EditorApplication.timeSinceStartup + 1;
                var body = Drive424GhostCarDetection.Find(); car = body == null ? null : body.GetComponent<Perrinn424CarController>();
            }
            if (bridge != null && bridge.TryTake(out var bytes)) {
                bool accepted = false;
                try {
                    if (!EditorApplication.isPlaying || car == null) throw new InvalidOperationException();
                    var value = JsonUtility.FromJson<Drive424EchoAdmission>(System.Text.Encoding.UTF8.GetString(bytes));
                    value = Drive424EchoAdmission.Parse(bytes, value.accountUid, bridge.Track);
                    if (value.host != "34.153.161.55") throw new InvalidOperationException();
                    accepted = bridge.Complete(true);
                    if (accepted) { admission = value; status = "Connected. With car one stationary, create car two."; }
                } catch { bridge.Complete(false); }
                if (!accepted) { Disconnect(); status = "Session rejected. Connect again from your signed-in admin browser."; }
            }
            if (bridge != null && !bridge.Waiting) { bridge.Dispose(); bridge = null; if (admission == null) Disconnect(); }
            if (admission != null && !admission.Valid) { Disconnect(); status = "Admission expired. Connect again."; }
            if (clone != null) {
                if (!EditorApplication.isPlaying || car == null || !car.isActiveAndEnabled || !clone.Running || Time.timeScale > 2) {
                    StopClone("Car context ended or simulation speed exceeded 2×.");
                } else {
                    bool paused = EditorApplication.isPaused || Time.timeScale == 0;
                    var motion = Drive424PairClient.Capture(car);
                    client.Step(Drive424InputMotion.Controls(motion), paused, motion);
                    if (!client.Running) StopClone(client.Status);
                    else if (!paused && client.HasReturnedMotion && client.LatestMotion.sequence != lastMotion) {
                        if (echo.AcceptEditorEcho(client.LatestMotion, Drive424InputClient.Now)) {
                            lastMotion = client.LatestMotion.sequence;
                            status = "Car two is using returned snapshots. One production clone uses distance-based detail levels.";
                        }
                    }
                }
            }
            if (EditorApplication.timeSinceStartup >= nextPaint) { nextPaint = EditorApplication.timeSinceStartup + .25; Repaint(); }
        }
        void KeepEditorRunning()
        {
            previousBackground = Application.runInBackground;
            Application.runInBackground = true; ownsBackground = true;
        }
        void StopClone(string message)
        {
            if (feedback) DestroyImmediate(feedback); feedback = null;
            if (clone) DestroyImmediate(clone); clone = null;
            echo?.Dispose(); echo = null;
            client?.Stop(); lastMotion = 0; status = message;
        }
        void Disconnect()
        {
            bridge?.Dispose(); bridge = null; StopClone("Disconnected."); client?.Dispose(); client = null; admission = null; connectedScenePath = null;
            if (ownsBackground) { if (Application.runInBackground) Application.runInBackground = previousBackground; ownsBackground = false; }
        }
    }
}
#endif
