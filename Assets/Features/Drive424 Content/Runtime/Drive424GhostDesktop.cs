using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // The diagnostic desktop menu exists only on a car with an admitted admin session.
    public sealed class Drive424GhostDesktop : MonoBehaviour
    {
        bool menu;
        GUIStyle metrics;
        void OnGUI()
        {
            var test = GetComponent<Drive424GhostTest>();
            if (test == null || (!test.Available && !test.Running) || VRCamera.IsVRActive()) return;
            if (metrics == null) metrics = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = false };
            var previous = GUI.matrix;
            float scale = Mathf.Clamp(Screen.height / 900f, .8f, 2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float x = Screen.width / scale - 348;
            if (GUI.Button(new Rect(x + 216, 16, 116, 44), "Menu")) menu = !menu;
            if (menu) {
                GUI.Box(new Rect(x, 68, 332, 62), GUIContent.none);
                if (GUI.Button(new Rect(x + 12, 77, 308, 44), test.Running ? "Ghost test: On" : "Ghost test: Off")) test.Toggle();
            }
            if (test.Running) {
                float y = menu ? 140 : 68;
                GUI.Box(new Rect(x, y, 332, 258), GUIContent.none);
                if (GUI.Button(new Rect(x + 12, y + 10, 308, 44), test.Predicted ? "Predicted" : "Raw")) test.TogglePrediction();
                GUI.Label(new Rect(x + 16, y + 64, 300, 184), test.Metrics, metrics);
            } else if (test.Status != "Off" && test.Status != "Unavailable")
                GUI.Label(new Rect(x, menu ? 140 : 68, 332, 48), test.Status, metrics);
            GUI.matrix = previous;
        }
    }
}
