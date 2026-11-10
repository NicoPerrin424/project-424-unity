#if UNITY_EDITOR
using System.Globalization;
using UnityEngine;
using Perrinn424.AutopilotSystem;

namespace Perrinn.Drive424.Editor
{
    // Live tuning, with explicit saving of shared car-two defaults.
    public sealed class Drive424CloneFeedback : MonoBehaviour
    {
        public Drive424CloneError Feedback { get; set; }
        public Drive424CloneInput CloneInput { get; set; }
        public Rigidbody CarOneBody { get; set; }
        Rect panel;
        bool placed;
        GUIStyle text, window, axis, frontLegend, rearLegend;
        readonly Drive424PidTrace traces = new Drive424PidTrace();
        readonly Drive424PidTrace errorTraces = new Drive424PidTrace(.05f);
        Vector2 scroll;
        double nextSample;
        public const float MaximumGain = Drive424ClonePidSettings.MaximumValue;
        PositionCorrector originalController;
        Vector3 originalGains;
        string saveStatus = "";
        void CaptureOriginal(PositionCorrector corrector)
        {
            if (originalController == corrector) return;
            originalController = corrector;
            saveStatus = "";
            originalGains = new Vector3(corrector.kp, corrector.ki, corrector.kd);
            traces.Dispose(); errorTraces.Dispose(); nextSample = 0;
        }
        public bool SavePidSettings()
        {
            var corrector = CloneInput == null ? null : CloneInput.positionCorrector;
            if (corrector == null) return false;
            try {
                Drive424ClonePidSettings.Capture(corrector).Save();
                originalGains = new Vector3(corrector.kp, corrector.ki, corrector.kd);
                originalController = corrector;
                saveStatus = "Saved project defaults";
                return true;
            } catch (System.Exception exception) {
                saveStatus = "Save failed · see Console";
                Debug.LogException(exception);
                return false;
            }
        }
        public static void ResetTerm(PositionCorrector corrector, int channel, float gain)
        {
            if (channel == 0) corrector.kp = gain;
            else if (channel == 1) {
                corrector.ki = gain; corrector.ClearPlanarIntegral();
            }
            else if (channel == 2) corrector.kd = gain;
        }

        public static float StepGain(float gain, bool increase)
        {
            if (float.IsNaN(gain) || float.IsInfinity(gain) || gain < 0) gain = 0;
            if (gain == 0) return increase ? 1 : 0;
            return (float)System.Math.Min(MaximumGain, (double)gain * (increase ? 1.5 : .5));
        }
        void Update()
        {
            double now = Drive424InputClient.Now;
            if (UnityEditor.EditorApplication.isPaused || Time.timeScale == 0) { nextSample = now; return; }
            if (CloneInput == null || CloneInput.positionCorrector == null) return;
            var corrector = CloneInput.positionCorrector;
            CaptureOriginal(corrector);
            if (now < nextSample) return;
            nextSample = now + .05; // One sample only; never catch up after a stall.
            bool valid = Feedback != null && Feedback.Fresh(now);
            Vector4 forces = corrector.enabled ? corrector.PlanarSignedForces : Vector4.zero;
            bool estimated = valid && CloneInput.HasEstimatedReference && !CloneInput.PredictionCapped;
            float? prediction = estimated ? FrontPredictionError(CloneInput.EstimatedReferenceFrontPoint, CarOneBody) : (float?)null;
            errorTraces.Add(now, new Vector4(CloneInput.EstimatedPositionError, 0, 0, 0),
                new Vector4(prediction ?? 0, 0, 0, 0), estimated, prediction.HasValue);
            traces.Add(now, forces, CloneInput.RearCorrector.enabled ? CloneInput.RearCorrector.PlanarSignedForces : Vector4.zero, valid);
        }
        void OnDisable() { traces.Dispose(); errorTraces.Dispose(); }

        public static string Readout(Drive424CloneError feedback, double now, bool paused,
            Drive424CloneInput input = null, Rigidbody carOne = null)
        {
            string state = paused ? "Paused" : feedback == null || feedback.Sequence == 0
                ? "Waiting for server…" : !feedback.Fresh(now) ? "Stale · car two braking" : "";
            bool fresh = state.Length == 0;
            bool estimated = fresh && input != null && input.HasEstimatedReference;
            if (fresh && input != null && input.PredictionCapped) state = "Prediction stale · correction paused";
            float? predictionError = estimated && !input.PredictionCapped && carOne != null
                ? FrontPredictionError(input.EstimatedReferenceFrontPoint, carOne) : (float?)null;
            var culture = CultureInfo.InvariantCulture;
            return "Returned error  " + (fresh ? FormatMetres(feedback.PositionError) + " m" : "—")
                + "\nEstimated current error  " + (estimated ? FormatMetres(input.EstimatedPositionError)
                    + " m" + (input.PredictionCapped ? " (capped)" : "") : "—")
                + "\nPrediction error  " + (predictionError.HasValue ? FormatMetres(predictionError.Value) + " m" : "—")
                + "\nHeading error  " + (fresh ? feedback.HeadingError.ToString("+0;-0;0", culture) + "°" : "—")
                + "\nReference age  " + (fresh ? ((now - feedback.SentAt) * 1000).ToString("F0", culture) + " ms" : "—")
                + "\n" + state;
        }

        public static string FormatMetres(float metres)
        {
            // Quantize the display only, with half steps rounded upward.
            double steps = System.Math.Round(metres * 20f, System.MidpointRounding.AwayFromZero);
            return (steps / 20d).ToString("F2", CultureInfo.InvariantCulture);
        }

        // Read-only accuracy check against car one's current physics pose. This
        // comparison never supplies a reference or a force to the clone controller.
        public static float? FrontPredictionError(Vector3 estimatedFrontPoint, Rigidbody carOne)
        {
            if (carOne == null) return null;
            Vector3 localPoint = new Vector3(0, carOne.centerOfMass.y, 0);
            Vector3 actualPoint = carOne.position + carOne.rotation * Vector3.Scale(localPoint, carOne.transform.lossyScale);
            float distance = Vector3.Distance(estimatedFrontPoint, actualPoint);
            return float.IsNaN(distance) || float.IsInfinity(distance) ? (float?)null : distance;
        }

        public static Rect Fit(Rect rect, Vector2 viewport)
        {
            rect.width = Mathf.Min(rect.width, Mathf.Max(1, viewport.x - 16));
            rect.height = Mathf.Min(rect.height, Mathf.Max(1, viewport.y - 16));
            rect.x = Mathf.Clamp(rect.x, 8, Mathf.Max(8, viewport.x - rect.width - 8));
            rect.y = Mathf.Clamp(rect.y, 8, Mathf.Max(8, viewport.y - rect.height - 8));
            return rect;
        }

        void OnGUI()
        {
            if (!Application.isPlaying || Feedback == null) return;
            if (text == null) {
                text = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = false };
                text.normal.textColor = Color.white;
                axis = new GUIStyle(text) { fontSize = 11, alignment = TextAnchor.UpperRight };
                axis.normal.textColor = new Color(.75f, .78f, .82f);
                frontLegend = new GUIStyle(axis) { alignment = TextAnchor.UpperLeft };
                frontLegend.normal.textColor = Drive424PidTrace.FrontColor;
                rearLegend = new GUIStyle(frontLegend);
                rearLegend.normal.textColor = Drive424PidTrace.RearColor;
                window = new GUIStyle(GUI.skin.window) { fontSize = 14, fontStyle = FontStyle.Bold };
                window.normal.textColor = Color.white;
            }
            float scale = Mathf.Min(Mathf.Clamp(Screen.height / 900f, .8f, 2f),
                Screen.width / 552f);
            if (scale <= 0) return;
            var viewport = new Vector2(Screen.width / scale, Screen.height / scale);
            if (!placed) { panel = new Rect(viewport.x - 536, 48, 520, 756); placed = true; }
            panel = Fit(panel, viewport);
            var matrix = GUI.matrix;
            var background = GUI.backgroundColor;
            var color = GUI.color;
            try {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
                GUI.color = Color.white;
                GUI.backgroundColor = new Color(.12f, .14f, .17f, .96f);
                panel = GUI.Window(GetInstanceID(), panel, DrawPanel, "Car two", window);
                panel = Fit(panel, viewport);
            } finally {
                GUI.matrix = matrix; GUI.backgroundColor = background; GUI.color = color;
            }
        }

        void DrawTrace(int channel, float y, float width)
        {
            string maximum = FormatKilonewtons(traces.ScaleMaximum);
            GUI.Label(new Rect(14, y - 2, 56, 16), "+" + maximum, axis);
            GUI.Label(new Rect(14, y + 17, 56, 16), "0", axis);
            GUI.Label(new Rect(14, y + 38, 56, 16), "−" + maximum, axis);
            traces.Draw(new Rect(78, y, width - 92, 54), channel);
        }
        void DrawErrorTrace(float y, float width)
        {
            string maximum = errorTraces.ScaleMaximum.ToString("F2", CultureInfo.InvariantCulture);
            GUI.Label(new Rect(14, y - 2, 56, 16), "+" + maximum, axis);
            GUI.Label(new Rect(14, y + 17, 56, 16), "0", axis);
            GUI.Label(new Rect(14, y + 38, 56, 16), "−" + maximum, axis);
            errorTraces.Draw(new Rect(78, y, width - 92, 54), 0);
        }
        public static string FormatKilonewtons(float newtons)
        {
            return (newtons / 1000f).ToString("F0", CultureInfo.InvariantCulture);
        }
        string ForceValue(int channel)
        {
            var point = traces.Latest;
            return point.Valid ? FormatKilonewtons(point.Forces[channel]) + " / "
                + FormatKilonewtons(point.RearForces[channel]) + " kN" : "—";
        }
        bool DrawTerm(int channel, string name, ref float gain, float y, float width)
        {
            GUI.Label(new Rect(14, y, 128, 28), name + "  " + ForceValue(channel), text);
            GUI.Label(new Rect(150, y, 140, 28), "k" + name + "  " + gain.ToString("F0", CultureInfo.InvariantCulture), text);
            bool reset = GUI.Button(new Rect(298, y, 58, 28), new GUIContent("Reset", "Reset " + name + " gain"));
            if (reset) gain = originalGains[channel];
            DrawStepButtons(ref gain, y);
            DrawTrace(channel, y + 34, width);
            return reset;
        }
        void DrawStepButtons(ref float value, float y)
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && value > 0;
            if (GUI.Button(new Rect(364, y, 54, 28), "−50%")) value = StepGain(value, false);
            GUI.enabled = enabled && value < MaximumGain;
            if (GUI.Button(new Rect(426, y, 56, 28), "+50%")) value = StepGain(value, true);
            GUI.enabled = enabled;
        }
        void DrawPanel(int id)
        {
            bool paused = UnityEditor.EditorApplication.isPaused || Time.timeScale == 0;
            float width = panel.width - 20;
            scroll = GUI.BeginScrollView(new Rect(0, 26, panel.width, panel.height - 26), scroll, new Rect(0, 0, width, 730));
            try {
                GUI.Label(new Rect(14, 4, width - 28, 122),
                    Readout(Feedback, Drive424InputClient.Now, paused, CloneInput, CarOneBody), text);
                GUI.Label(new Rect(14, 126, width - 28, 20), "10 s · m", text);
                GUI.Label(new Rect(78, 148, 220, 20), "Estimated current — solid", frontLegend);
                GUI.Label(new Rect(300, 148, 190, 20), "Prediction · dashed", rearLegend);
                DrawErrorTrace(172, width);
                GUI.Label(new Rect(14, 230, width - 28, 20), "10 s · kN · + toward target / − away", text);
                var corrector = CloneInput == null ? null : CloneInput.positionCorrector;
                if (corrector != null) {
                    CaptureOriginal(corrector);
                    if (DrawTerm(0, "P", ref corrector.kp, 254, width))
                        ResetTerm(corrector, 0, originalGains.x);
                    if (DrawTerm(1, "I", ref corrector.ki, 342, width)) {
                        ResetTerm(corrector, 1, originalGains.y);
                        CloneInput.ClearAxleIntegrals();
                    }
                    if (DrawTerm(2, "D", ref corrector.kd, 430, width))
                        ResetTerm(corrector, 2, originalGains.z);
                }
                GUI.Label(new Rect(14, 518, 240, 28), "Total force  " + ForceValue(3), text);
                DrawTrace(3, 552, width);
                if (corrector != null && GUI.Button(new Rect(14, 622, width - 28, 32),
                    corrector.enabled ? "Position correction: On" : "Position correction: Off")) {
                    corrector.enabled = !corrector.enabled;
                    CloneInput.CorrectPosition(false, Vector3.zero);
                }
                if (corrector != null && originalGains != new Vector3(corrector.kp, corrector.ki, corrector.kd))
                    saveStatus = "";
                bool previousEnabled = GUI.enabled;
                GUI.enabled = previousEnabled && corrector != null;
                if (GUI.Button(new Rect(14, 662, 220, 32), "Save PID settings")) SavePidSettings();
                GUI.enabled = previousEnabled;
                GUI.Label(new Rect(244, 668, width - 258, 24), saveStatus, axis);
                GUI.Label(new Rect(14, 702, 154, 20), "Front axle — solid", frontLegend);
                GUI.Label(new Rect(184, 702, 180, 20), "Rear axle · dashed", rearLegend);
            } finally { GUI.EndScrollView(); }
            GUI.DragWindow(new Rect(0, 0, panel.width, 26));
        }
    }
}
#endif
