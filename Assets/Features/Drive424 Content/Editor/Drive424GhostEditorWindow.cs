#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424GhostEditorWindow : EditorWindow
    {
        static readonly string[] Tracks = { "nordschleife", "silverstone", "le-mans" };
        static readonly string[] TrackNames = { "Nordschleife", "Silverstone", "Le Mans" };
        [SerializeField] Rigidbody car;
        [SerializeField] int track;
        [SerializeField] bool localWebsite;
        [SerializeField] Drive424GhostConstraintSettings limits = new Drive424GhostConstraintSettings();
        Drive424GhostEditorBridge bridge;
        Drive424GhostTest test;
        Drive424GhostDesktop desktop;
        bool ownsTest, ownsDesktop;
        string status = "Press Play, select the driving car, then connect your admin account.";
        Vector2 scroll;
        double nextPaint;
        [MenuItem("Tools/PERRINN/Ghost test")]
        public static void Open() { GetWindow<Drive424GhostEditorWindow>("Ghost test"); }
        void OnEnable() { EditorApplication.update += UpdateConnection; EditorApplication.playModeStateChanged += PlayState; }
        void OnDisable() { EditorApplication.update -= UpdateConnection; EditorApplication.playModeStateChanged -= PlayState; Disconnect(); }
        void PlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Disconnect(); }
        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new EditorGUI.DisabledScope(test != null || bridge != null)) {
                car = (Rigidbody)EditorGUILayout.ObjectField("Driving car", car, typeof(Rigidbody), true);
                if (GUILayout.Button("Use selected car")) car = Selection.activeGameObject == null ? null : Selection.activeGameObject.GetComponentInParent<Rigidbody>();
                track = EditorGUILayout.Popup("Track", track, TrackNames);
                localWebsite = EditorGUILayout.Toggle("Local website (port 4200)", localWebsite);
            }
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || car == null || bridge != null || test != null))
                if (GUILayout.Button("Connect admin account")) Connect();
            if (bridge != null || test != null) if (GUILayout.Button("Disconnect")) Disconnect();
            EditorGUILayout.HelpBox(status, MessageType.Info);
            if (test != null) {
                EditorGUILayout.Space();
                if (GUILayout.Button(test.Running ? "Ghost test: On" : "Ghost test: Off")) test.Toggle();
                if (GUILayout.Button(test.ModeLabel)) test.TogglePrediction();
                if (GUILayout.Button("Reset predictor to next returned snapshot")) test.ResetPrediction();
                var serialized = new SerializedObject(test);
                serialized.Update(); EditorGUILayout.PropertyField(serialized.FindProperty("ConstraintLimits"), true); serialized.ApplyModifiedProperties();
                limits = test.ConstraintLimits;
                EditorGUILayout.HelpBox("Experimental limits: calibrate against the car. All motion inputs come from echoed snapshots; local articulation stays fixed.", MessageType.Info);
                if (test.Mode == Drive424GhostTest.GhostMode.PhysicsConstrainedPredicted) EditorGUILayout.LabelField(test.ConstraintMetrics);
                EditorGUILayout.SelectableLabel(test.Metrics, GUILayout.MinHeight(210));
            }
            EditorGUILayout.EndScrollView();
        }
        void Connect()
        {
            try {
                if (!EditorApplication.isPlaying || car == null || !car.gameObject.scene.IsValid()) throw new InvalidOperationException("Select a live driving car in Play Mode.");
                if (Drive424GhostTest.Active != null) throw new InvalidOperationException("Disconnect the existing ghost session first.");
                bridge = new Drive424GhostEditorBridge(localWebsite ? "http://localhost:4200" : "https://www.perrinn.com", Tracks[track]);
                Application.OpenURL(bridge.Origin + "/drive-424#editorGhost=" + bridge.Nonce + "&track=" + bridge.Track);
                status = "In the browser, sign in as admin and click Connect Unity Editor. Invitation expires in five minutes.";
            } catch (Exception) { bridge?.Dispose(); bridge = null; status = "Could not open the Editor connection. Check Play Mode, the selected car and port 42487."; }
        }
        void UpdateConnection()
        {
            if (bridge != null && bridge.TryTake(out var bytes)) {
                try {
                    if (!EditorApplication.isPlaying || car == null || Drive424GhostTest.Active != null) throw new InvalidOperationException();
                    var value = JsonUtility.FromJson<Drive424EchoAdmission>(System.Text.Encoding.UTF8.GetString(bytes));
                    value = Drive424EchoAdmission.Parse(bytes, value.accountUid, bridge.Track);
                    if (value.host != "34.153.161.55") throw new InvalidOperationException();
                    test = car.gameObject.AddComponent<Drive424GhostTest>(); ownsTest = true;
                    test.ConstraintLimits = limits;
                    test.Initialize(value);
                    desktop = car.GetComponent<Drive424GhostDesktop>();
                    if (desktop == null) { desktop = car.gameObject.AddComponent<Drive424GhostDesktop>(); ownsDesktop = true; }
                    test.Toggle();
                    if (!test.Running) throw new InvalidOperationException();
                    bridge.Complete(true); status = "Connected. The ten-minute admission and automatic server shutdown work as in the player.";
                } catch (Exception) { bridge.Complete(false); CleanupTest(); status = "Session rejected. Reconnect from your signed-in admin browser."; }
            }
            if (bridge != null && !bridge.Waiting) { bridge.Dispose(); bridge = null; if (test == null) status = "Invitation closed. Connect again to retry."; }
            if (test != null && !test.Available && !test.Running) { CleanupTest(); status = "Admission expired. Connect your admin account again."; }
            if ((bridge != null || test != null) && EditorApplication.timeSinceStartup >= nextPaint) {
                nextPaint = EditorApplication.timeSinceStartup + .1; Repaint();
            }
        }
        void CleanupTest()
        {
            if (test != null && ownsTest) { limits = test.ConstraintLimits; test.Stop(); DestroyImmediate(test); }
            if (desktop != null && ownsDesktop) DestroyImmediate(desktop);
            test = null; desktop = null; ownsTest = ownsDesktop = false;
        }
        void Disconnect() { bridge?.Dispose(); bridge = null; CleanupTest(); status = "Disconnected. Connect again in Play Mode to obtain a new session."; }
    }
}
#endif
