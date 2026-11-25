#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424LocalReplayWindow : EditorWindow
    {
        Perrinn424CarController car;
        Drive424LocalReplayCapture capture;
        Drive424LocalReplayPlayer player;
        Drive424LocalReplayData loaded;
        string path, status = "Record a live session, disconnect, then play the local recording.";
        double nextPaint;
        [MenuItem("PERRINN 424/Simulation/Local multiplayer replay proof", priority = 15)]
        public static void Open() => GetWindow<Drive424LocalReplayWindow>("Local replay proof");
        void OnEnable() { EditorApplication.update += Tick; EditorApplication.playModeStateChanged += PlayState; }
        void OnDisable() { EditorApplication.update -= Tick; EditorApplication.playModeStateChanged -= PlayState; Stop(); }
        void PlayState(PlayModeStateChange state) { if (state == PlayModeStateChange.ExitingPlayMode) Stop(); }
        void OnGUI()
        {
            using (new EditorGUI.DisabledScope(capture != null || player != null)) {
                car = (Perrinn424CarController)EditorGUILayout.ObjectField("Source car", car, typeof(Perrinn424CarController), true);
                if (GUILayout.Button("Detect driving car")) {
                    var body = Drive424GhostCarDetection.Find(); car = body ? body.GetComponent<Perrinn424CarController>() : null;
                }
            }
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || !car || capture != null || player != null))
                if (GUILayout.Button("Record 60 seconds")) Run(StartCapture);
            if (capture != null) {
                EditorGUILayout.LabelField($"{capture.Elapsed:F1} s · {capture.Count} samples");
                if (GUILayout.Button("Stop and save")) Run(FinishCapture);
            }
            using (new EditorGUI.DisabledScope(capture != null || player != null)) {
                if (GUILayout.Button("Open recording…")) Run(() => {
                    string selected = EditorUtility.OpenFilePanel("Open local replay", "", "json");
                    if (string.IsNullOrEmpty(selected)) return;
                    var data = Drive424LocalReplayData.Load(selected); loaded = data; path = selected;
                    status = "Loaded local replay. Disconnect multiplayer before playback.";
                });
            }
            if (!string.IsNullOrEmpty(path)) EditorGUILayout.SelectableLabel(path, EditorStyles.wordWrappedMiniLabel, GUILayout.Height(35));
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || !car || loaded == null || capture != null || player != null))
                if (GUILayout.Button("Play")) Run(() => { player = new Drive424LocalReplayPlayer(car, loaded); status = "Playing recorded snapshots through physics clones."; });
            if (player != null) {
                player.Followed = GUILayout.Toolbar(player.Followed, new[] { "Your car", "Other car" });
                EditorGUILayout.LabelField($"{player.Elapsed:F1} / {loaded.duration:F1} s");
                if (GUILayout.Button("Stop replay")) Stop();
            }
            EditorGUILayout.HelpBox(status, MessageType.Info);
        }
        void StartCapture()
        {
            if (Time.timeScale != 1) throw new InvalidOperationException("Use normal simulation speed while recording.");
            var connection = car.GetComponent<Drive424LiveRuntime>()?.Connection;
            Drive424PairClient peer = null;
            if (connection != null && !connection.IsEditorEcho)
                for (int i = 0; i < Drive424LiveConnection.Capacity; i++)
                    if (connection.Peer(i)?.HasFreshSnapshot == true) { peer = connection.Peer(i); break; }
            if (peer == null) throw new InvalidOperationException("Join a live session with another car first.");
            capture = new Drive424LocalReplayCapture(connection, peer, car.gameObject.scene.path);
            status = "Recording your sent snapshots and the first available peer; stops after 60 seconds.";
        }
        void FinishCapture()
        {
            var recording = capture; capture = null;
            if (recording == null) return;
            loaded = recording.Finish();
            string directory = Path.Combine(Application.persistentDataPath, "LocalMultiplayerReplays");
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
            loaded.Save(path);
            status = "Saved locally. Disconnect multiplayer and stop your car, then press Play. Recording uses anonymous car numbers.";
        }
        void Tick()
        {
            Run(() => {
                if (capture != null && (!EditorApplication.isPlaying || !car || capture.Complete || Time.timeScale != 1)) FinishCapture();
                if (player != null) {
                    player.Step();
                    if (player.Complete) { player.Dispose(); player = null; status = "Replay finished; camera restored."; }
                }
            });
            if (EditorApplication.timeSinceStartup < nextPaint) return;
            nextPaint = EditorApplication.timeSinceStartup + .2; Repaint();
        }
        void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { Stop(); status = error.Message; }
        }
        void Stop()
        {
            capture?.Dispose(); capture = null; player?.Dispose(); player = null;
        }
    }
}
#endif
