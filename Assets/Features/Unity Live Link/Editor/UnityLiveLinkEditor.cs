using UnityEditor;
using UnityEngine;

namespace Perrinn424.LiveLink
{
    [CustomEditor(typeof(UnityLiveLink))]
    public sealed class UnityLiveLinkEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var bridge = (UnityLiveLink)target;
            EditorGUILayout.LabelField("Connection", bridge.Status);
            if (Application.isPlaying && !string.IsNullOrEmpty(bridge.pairingToken))
            {
                EditorGUILayout.LabelField("Session pairing token");
                EditorGUILayout.SelectableLabel(bridge.pairingToken, GUILayout.Height(20));
                if (GUILayout.Button("Copy pairing token")) EditorGUIUtility.systemCopyBuffer = bridge.pairingToken;
            }
            if (!string.IsNullOrEmpty(bridge.RecordingPath)) EditorGUILayout.SelectableLabel("Recording: " + bridge.RecordingPath, GUILayout.Height(40));
            if (!string.IsNullOrEmpty(bridge.NetworkError)) EditorGUILayout.HelpBox(bridge.NetworkError, MessageType.Warning);
            EditorGUILayout.HelpBox("Open client-web /424-telemetry, connect and paste this session's token. Both front springs are changed together. Values are restored when this component stops.", MessageType.Info);
            if (Application.isPlaying) Repaint();
        }

        [MenuItem("PERRINN 424/Telemetry/Enable in Play Mode", priority = 30)]
        static void EnableInPlayMode()
        {
            if (!Application.isPlaying) { Debug.LogWarning("Start Play Mode first, then enable 424 Telemetry."); return; }
            var car = UnityLiveLink.FindDrivenCar(Selection.activeGameObject);
            if (car == null) { Debug.LogWarning("No driven car found: 424 Telemetry needs an active Perrinn424CarController with a non-kinematic Rigidbody."); return; }
            var bridge = car.GetComponent<UnityLiveLink>();
            if (bridge == null) bridge = car.gameObject.AddComponent<UnityLiveLink>();
            bridge.enabled = true;
            Selection.activeGameObject = car.gameObject;
        }
    }

    /// <summary>
    /// "PERRINN 424 > Live Link > Enable on driven car": when checked, every Play adds one 424 Telemetry
    /// to the driven car, so local apps (RACE Insight) can connect without the user picking an object.
    /// </summary>
    [InitializeOnLoad]
    static class LiveLinkAutoEnable
    {
        const string Menu = "PERRINN 424/Live Link/Enable on driven car";
        const string PrefKey = "Perrinn424.LiveLink.EnableOnDrivenCar";
        const double SearchSeconds = 10;
        static double searchUntil;

        static LiveLinkAutoEnable() { EditorApplication.playModeStateChanged += OnPlayModeChanged; }

        [MenuItem(Menu, priority = 31)]
        static void Toggle()
        {
            bool on = !EditorPrefs.GetBool(PrefKey, false);
            EditorPrefs.SetBool(PrefKey, on);
            if (on && Application.isPlaying) StartSearch();
        }

        [MenuItem(Menu, true)]
        static bool ToggleValidate()
        {
            UnityEditor.Menu.SetChecked(Menu, EditorPrefs.GetBool(PrefKey, false));
            return true;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && EditorPrefs.GetBool(PrefKey, false)) StartSearch();
            if (state == PlayModeStateChange.ExitingPlayMode) EditorApplication.update -= Search;
        }

        static void StartSearch()
        {
            searchUntil = EditorApplication.timeSinceStartup + SearchSeconds;
            EditorApplication.update -= Search;
            EditorApplication.update += Search;
        }

        // The car can be spawned after the first frame, so look for a few seconds.
        static void Search()
        {
            if (!Application.isPlaying || EditorApplication.timeSinceStartup > searchUntil)
            {
                EditorApplication.update -= Search;
                if (Application.isPlaying && Object.FindObjectOfType<UnityLiveLink>() == null)
                    Debug.LogWarning("Live Link: no driven car found within " + SearchSeconds + " s; 424 Telemetry was not enabled.");
                return;
            }
            var car = UnityLiveLink.FindDrivenCar();
            if (car == null) return;
            EditorApplication.update -= Search;
            if (Object.FindObjectOfType<UnityLiveLink>() != null) return;
            car.gameObject.AddComponent<UnityLiveLink>();
            Debug.Log("Live Link: 424 Telemetry enabled on " + car.name + ".", car);
        }
    }
}
