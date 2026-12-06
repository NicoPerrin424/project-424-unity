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
            EditorGUILayout.HelpBox("RACE Insight finds this session by itself (pairing file). For client-web /424-telemetry, connect and paste this session's token. Both front springs are changed together. Values are restored when this component stops.", MessageType.Info);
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
    /// "PERRINN 424 > Live Link > Enable on driven car" (checked by default): every scene adds one 424
    /// Telemetry to the driven car at run time (LiveLinkBootstrap), so RACE Insight connects with no setup.
    /// Unchecking turns that off for this machine.
    /// </summary>
    static class LiveLinkAutoEnableMenu
    {
        const string Menu = "PERRINN 424/Live Link/Enable on driven car";

        [MenuItem(Menu, priority = 31)]
        static void Toggle() => LiveLinkBootstrap.AutoEnabled = !LiveLinkBootstrap.AutoEnabled;

        [MenuItem(Menu, true)]
        static bool ToggleValidate()
        {
            UnityEditor.Menu.SetChecked(Menu, LiveLinkBootstrap.AutoEnabled);
            return true;
        }
    }
}
