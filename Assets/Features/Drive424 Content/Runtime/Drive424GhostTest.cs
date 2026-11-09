using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    [DisallowMultipleComponent]
    public sealed class Drive424GhostTest : MonoBehaviour
    {
        public static Drive424GhostTest Active { get; private set; }
        public enum GhostMode { Raw, Predicted, SmoothedPredicted, PhysicsConstrainedPredicted }
        public GhostMode Mode { get; private set; }
        public bool Predicted => Mode != GhostMode.Raw;
        public string ModeLabel => Mode == GhostMode.Raw ? "Raw" : Mode == GhostMode.Predicted ? "Predicted" : Mode == GhostMode.SmoothedPredicted ? "Smoothed predicted" : "Constrained predicted";
        [Header("Experimental physics constraints")]
        public Drive424GhostConstraintSettings ConstraintLimits = new Drive424GhostConstraintSettings();
        readonly Drive424GhostConstraints constraints = new Drive424GhostConstraints();
        public string ConstraintMetrics => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "Limited {0} · Rejected {1:F2} m / {2:F1}°", constraints.LimitedSnapshots, constraints.RejectedPosition, constraints.RejectedRotation);
        readonly Drive424GhostSmoothing smoothing = new Drive424GhostSmoothing();
        public bool Running => client != null && client.Running;
        public bool Available => admission != null && admission.Valid;
        public string Metrics { get; private set; } = "Off";
        public string Status => client == null ? "Unavailable" : client.Status;
        Drive424EchoAdmission admission;
        Drive424EchoClient client;
        Drive424GhostVisual ghost;
        Rigidbody body;
        double nextMetrics;
        public void Initialize(Drive424EchoAdmission data)
        {
            if (Active != null || data == null || !data.Valid) throw new InvalidOperationException("Ghost test admission unavailable.");
            body = GetComponent<Rigidbody>();
            if (body == null) throw new InvalidOperationException("Ghost test requires the driving car.");
            admission = data; client = new Drive424EchoClient(data); Active = this;
        }
        public void Toggle()
        {
            if (Running) { Stop(); return; }
            if (!Available || client == null || !client.Start()) return;
            try { ResetPrediction(); ghost = new Drive424GhostVisual(gameObject); }
            catch { Stop(); Metrics = "Car graphics unavailable"; }
        }
        public void TogglePrediction() { SetMode((GhostMode)(((int)Mode + 1) % 4)); }
        public void SetMode(GhostMode mode) {
            if ((int)mode < 0 || (int)mode > 3) throw new ArgumentOutOfRangeException(nameof(mode));
            Mode = mode; ResetPrediction();
        }
        public void ResetPrediction() { ResetFilters(); nextMetrics = 0; }
        void ResetFilters() { smoothing.Reset(); constraints.Reset(); }
        void LateUpdate()
        {
            if (client == null) return;
            bool paused = Time.timeScale == 0;
            client.Step(transform, body, paused);
            double now = Drive424EchoClient.Now;
            float age = client.HasSnapshot ? Mathf.Max(0, (float)(now - client.Latest.sentAt)) : 0;
            Vector3 position = transform.position; Quaternion rotation = transform.rotation;
            bool fresh = Running && client.HasSnapshot && age <= .25f && !paused;
            if (ghost != null) {
                if (!Running) { ghost.Dispose(); ghost = null; }
                else if (!fresh) { ghost.Hide(); ResetFilters(); }
                else {
                    var state = client.Latest;
                    position = state.position; rotation = state.rotation;
                    if (Mode == GhostMode.PhysicsConstrainedPredicted)
                        constraints.Pose(state, now, ConstraintLimits, out position, out rotation);
                    else if (Mode == GhostMode.SmoothedPredicted)
                        smoothing.Pose(state, now, Time.unscaledDeltaTime, out position, out rotation);
                    else if (Predicted) Drive424EchoProtocol.Predict(state, age, out position, out rotation);
                    ghost.Pose(position, rotation);
                }
            }
            if (now < nextMetrics) return;
            nextMetrics = now + .25;
            if (!Running) { Metrics = client.Status; return; }
            var delta = Quaternion.Inverse(transform.rotation) * (position - transform.position);
            string errors = fresh ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Gap {0:F2} m   Ahead {1:+0.00;-0.00;0.00} m\nSide {2:+0.00;-0.00;0.00} m   Angle {3:F1}°",
                delta.magnitude, delta.z, delta.x, Quaternion.Angle(rotation, transform.rotation)) : paused ? "Paused" : "Waiting for a fresh echo…";
            Metrics = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "RTT {0:F0} ms   p95 {1:F0} ms\nAge {2:F0} ms   Jitter {3:F0} ms\n{4}\nLoss {5:F1}%   {6:F0} Hz\n↑ {7:F1} kB/s   ↓ {8:F1} kB/s\nWire {9:F3} m{10}\nBody only · static articulation",
                client.Rtt, client.P95, age * 1000, client.Jitter, errors, client.Loss, client.ReceiveHz,
                client.Upload, client.Download, client.WireError, Predicted && age > .1f ? "   Prediction capped" : "");

        }
        public void Stop()
        {
            ResetPrediction(); client?.Stop(); ghost?.Dispose(); ghost = null; Metrics = "Off";
        }
        void OnDisable() { Stop(); }
        void OnDestroy() { Stop(); client?.Dispose(); if (Active == this) Active = null; }
        void OnApplicationPause(bool paused) { if (paused) Stop(); }
    }
}
