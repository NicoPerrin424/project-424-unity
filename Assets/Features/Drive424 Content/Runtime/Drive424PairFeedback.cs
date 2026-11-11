#if UNITY_EDITOR
using UnityEngine;
using System.Globalization;
namespace Perrinn.Drive424
{
    // Editor Game-view overlay. Ten seconds at 20 Hz, with no network or file work.
    [DefaultExecutionOrder(10001)]
    public sealed class Drive424PairFeedback : MonoBehaviour
    {
        public Drive424PairRuntime Session;
        public Drive424PairRecorder Recorder;
        readonly float[] errors = new float[200];
        readonly float[] minimums = new float[200], maximums = new float[200];
        readonly bool[] invalids = new bool[200];
        readonly Drive424PairErrorWindow errorWindow = new Drive424PairErrorWindow();
        Drive424PairCollisions sampledGate;
        GameObject sampledCar;
        void FixedUpdate()
        {
            var car = Session != null && Session.Running ? Session.Clone?.Root : null;
            if (car != sampledCar) { sampledCar = car; sampledGate = car == null ? null : car.GetComponent<Drive424PairCollisions>(); errorWindow.Reset(); }
            if (sampledGate != null) errorWindow.Observe(sampledGate.LastPredictionError,
                sampledGate.Reason == Drive424PairCollisions.GateReason.PredictionInvalid || sampledGate.Reason == Drive424PairCollisions.GateReason.Stale);
        }
        readonly double[] times = new double[200];
        readonly int[] options = new int[200];
        static readonly Drive424PairTrackingMode[] Modes = { Drive424PairTrackingMode.CloneTracking, Drive424PairTrackingMode.OriginalPredictionOnly,
            Drive424PairTrackingMode.FullAttitudeOnly, Drive424PairTrackingMode.OriginalMultiplayer };
        static readonly string[] ModeLabels = { "Clone tracking", "Original prediction", "Full attitude", "Original multiplayer" };
        static readonly string[] ClockLabels = { "Network time", "Physics-step time" };
        static readonly string[] RateLabels = { "Physics step", "100 Hz", "50 Hz", "25 Hz" };
        static readonly string[] ContactPauseLabels = { "Off", "On" };
        int next, count;
        double nextSample;
        GUIStyle text, small;
        const int GraphWidth = 305, GraphHeight = 100;
        readonly Color32[] pixels = new Color32[GraphWidth * GraphHeight];
        Texture2D graphTexture;
        double nextPaint;
        void OnDestroy() { if (graphTexture != null) Destroy(graphTexture); }
        void Update()
        {
            if (Session == null || !Session.Running) { count = next = 0; errorWindow.Reset(); return; }
            double now = Drive424PairClient.Now;
            if (now < nextSample) return;
            nextSample = now + .05;
            var sample = errorWindow.Take();
            float error = sample.observed ? sample.last : float.PositiveInfinity;
            minimums[next] = sample.finite ? sample.minimum : float.NaN;
            maximums[next] = sample.finite ? sample.maximum : float.NaN;
            invalids[next] = sample.observed && sample.invalid;
            options[next] = ((int)Session.TrackingMode * 2 + (int)Session.ClockMode) * 4 + (int)Session.ControlRate;
            errors[next] = error; times[next] = now; next = (next + 1) % errors.Length;
            count = Mathf.Min(count + 1, errors.Length);
        }
        void OnGUI()
        {
            if (Session == null || !Session.Running) return;
            if (text == null) {
                text = new GUIStyle(GUI.skin.label) { fontSize = 15 };
                text.normal.textColor = Color.white;
                small = new GUIStyle(text) { fontSize = 12 };
            }
            var matrix = GUI.matrix; var color = GUI.color; int depth = GUI.depth;
            try {
                float scale = Mathf.Min(Mathf.Clamp(Screen.height / 900f, .8f, 2), Screen.width / 390f);
                scale = Mathf.Min(scale, Screen.height / 412f);
                if (scale <= 0) return;
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1)); GUI.depth = -10000;
                float x = Screen.width / scale - 378, y = 48;
                GUI.color = new Color(.035f, .045f, .06f, .94f);
                GUI.DrawTexture(new Rect(x, y, 366, 356), Texture2D.whiteTexture); GUI.color = Color.white;
                var input = Session.Clone?.Input;
                var gate = Session.Clone?.Root?.GetComponent<Drive424PairCollisions>();
                float error = gate == null ? float.PositiveInfinity : gate.LastPredictionError;
                string value = float.IsNaN(error) || float.IsInfinity(error) ? "unavailable" : error.ToString("F2", CultureInfo.InvariantCulture) + " m";
                GUI.Label(new Rect(x + 12, y + 8, 340, 24), "Tracking  " + value, text);
                GUI.Label(new Rect(x + 12, y + 33, 340, 22), "Collisions  " + (gate == null ? "No car" : (gate.Reason == Drive424PairCollisions.GateReason.PredictionInvalid && input != null ? input.PredictionFailure.ToString() : gate.Reason.ToString()) + (gate.InErrorGrace ? " · grace" : gate.IsColliding ? "" : "  " + Mathf.RoundToInt(gate.Confidence * 100) + "%")), text);
                GUI.Label(new Rect(x + 12, y + 57, 340, 22), "Resets  " + (input?.PositionResetCount ?? 0) + "  ·  "
                    + (Recorder != null && Recorder.Recording ? "Recording" : "Capture stopped"), small);
                int selected = System.Array.IndexOf(Modes, Session.TrackingMode);
                int chosen = GUI.SelectionGrid(new Rect(x + 12, y + 82, 340, 48), selected, ModeLabels, 2);
                if (chosen != selected && chosen >= 0) Session.SetTrackingOptions(Modes[chosen], Session.ClockMode);
                int clock = GUI.SelectionGrid(new Rect(x + 12, y + 136, 340, 24), (int)Session.ClockMode, ClockLabels, 2);
                if (clock != (int)Session.ClockMode) Session.SetTrackingOptions(Session.TrackingMode, (Drive424PairClockMode)clock);
                int rate = GUI.SelectionGrid(new Rect(x + 12, y + 166, 340, 24), (int)Session.ControlRate, RateLabels, 4);
                if (rate != (int)Session.ControlRate) Session.SetControlRate((Drive424PairControlRate)rate);
                GUI.Label(new Rect(x + 12, y + 196, 215, 24), "Contact correction pause (350 ms)", small);
                int pause = Session.ContactPauseEnabled ? 1 : 0;
                int chosenPause = GUI.SelectionGrid(new Rect(x + 232, y + 196, 120, 24), pause, ContactPauseLabels, 2);
                if (chosenPause != pause) Session.SetContactPauseEnabled(chosenPause == 1);
                Rect graph = new Rect(x + 45, y + 232, 305, 100);
                double now = Drive424PairClient.Now;
                if (graphTexture == null) {
                    graphTexture = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                }
                if (Event.current.type == EventType.Repaint && now >= nextPaint) { PaintGraph(now); nextPaint = now + .05; }
                GUI.color = Color.white; GUI.DrawTexture(graph, graphTexture);
                GUI.Label(new Rect(x + 7, graph.y - 8, 40, 20), "0.50", small);
                GUI.Label(new Rect(x + 7, graph.y + (1 - Drive424PairCollisions.MaximumPredictionError / .5f) * graph.height - 8, 40, 20), Drive424PairCollisions.MaximumPredictionError.ToString("F2", CultureInfo.InvariantCulture), small);
                GUI.Label(new Rect(x + 7, graph.y + 88, 40, 20), "0", small);
                GUI.color = Color.white;
                GUI.Label(new Rect(x + 45, y + 332, 305, 20), "10 s · orange: range · red: invalid", small);
            } finally { GUI.matrix = matrix; GUI.color = color; GUI.depth = depth; }
        }
        void PaintGraph(double now)
        {
            Color32 background = new Color32(25, 31, 39, 255), marker = new Color32(255, 166, 51, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = background;
            int markerRow = Mathf.RoundToInt(Drive424PairCollisions.MaximumPredictionError / .5f * (GraphHeight - 1));
            for (int x = 0; x < GraphWidth; x++) pixels[markerRow * GraphWidth + x] = marker;
            bool previous = false; int px = 0, py = 0; double previousTime = 0;
            for (int i = 0; i < count; i++) {
                int index = (next - count + i + errors.Length) % errors.Length;
                double age = now - times[index]; float error = errors[index];
                if (age < 0 || age > 10) { previous = false; continue; }
                int x = Mathf.Clamp(Mathf.RoundToInt((1 - (float)age / 10) * (GraphWidth - 1)), 0, GraphWidth - 1);
                int prior = (index + errors.Length - 1) % errors.Length;
                if (i > 0 && options[index] != options[prior]) {
                    for (int row = 0; row < GraphHeight; row++) pixels[row * GraphWidth + x] = new Color32(220, 220, 220, 255);
                    previous = false;
                }
                if (!float.IsNaN(maximums[index])) {
                    int low = Mathf.RoundToInt(Mathf.Clamp01(minimums[index] / .5f) * (GraphHeight - 1));
                    int high = Mathf.RoundToInt(Mathf.Clamp01(maximums[index] / .5f) * (GraphHeight - 1));
                    for (int row = low; row <= high; row++) pixels[row * GraphWidth + x] = new Color32(255, 166, 51, 255);
                }
                if (invalids[index]) {
                    for (int row = GraphHeight - 3; row < GraphHeight; row++) pixels[row * GraphWidth + x] = new Color32(255, 65, 65, 255);
                }
                if (float.IsNaN(error) || float.IsInfinity(error)) { previous = false; continue; }
                int y = Mathf.RoundToInt(Mathf.Clamp01(error / .5f) * (GraphHeight - 1));
                if (previous && times[index] - previousTime <= .2) PixelLine(px, py, x, y);
                else pixels[y * GraphWidth + x] = new Color32(0, 255, 255, 255);
                previous = true; px = x; py = y; previousTime = times[index];
            }
            graphTexture.SetPixels32(pixels); graphTexture.Apply(false);
        }
        void PixelLine(int x, int y, int endX, int endY)
        {
            int dx = Mathf.Abs(endX - x), dy = -Mathf.Abs(endY - y);
            int sx = x < endX ? 1 : -1, sy = y < endY ? 1 : -1, error = dx + dy;
            // Both endpoints are within the fixed texture; each segment is at most 305 steps.
            while (true) {
                pixels[y * GraphWidth + x] = new Color32(0, 255, 255, 255);
                if (x == endX && y == endY) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x += sx; }
                if (twice <= dx) { error += dx; y += sy; }
            }
        }
    }
}
#endif
