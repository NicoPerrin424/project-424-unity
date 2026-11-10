using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Fail closed on uncertain/stale prediction and while bodies overlap.
    public sealed class Drive424PairCollisions : MonoBehaviour
    {
        public const float MaximumPredictionError = .25f;
        Collider[] owned, remote;
        Rigidbody ownedBody, remoteBody;
        Drive424PairInput input;
        bool configured;
        double clearSince = -1, nextBoundsCheck;
        public bool IsColliding { get; private set; }
        public enum GateReason { Unconfigured, Stale, PredictionInvalid, TrackingError, Settling, Overlap, BoundsUnavailable, Enabled }
        public GateReason Reason { get; private set; }
        public static bool ShouldEnable(bool fresh, bool overlapping, float predictionError) =>
            fresh && !overlapping && predictionError >= 0 && predictionError <= MaximumPredictionError;
        public void Configure(Perrinn424CarController owner, Perrinn424CarController other, Drive424PairInput controls)
        {
            if (configured) SetCollisions(true);
            owned = owner.GetComponentsInChildren<Collider>(true); remote = other.GetComponentsInChildren<Collider>(true);
            if (owned.Length > 128 || remote.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
            ownedBody = owner.GetComponent<Rigidbody>(); remoteBody = other.GetComponent<Rigidbody>(); input = controls;
            configured = true; Reason = GateReason.Stale; IsColliding = true; clearSince = -1; SetCollisions(false);
        }
        void FixedUpdate() { Evaluate(input != null && input.Fresh, Drive424PairClient.Now, input == null ? float.PositiveInfinity : input.PredictionError); }
        public void Evaluate(bool fresh, double now, float predictionError)
        {
            if (!configured || ownedBody == null || remoteBody == null) return;
            bool confident = ShouldEnable(fresh, false, predictionError);
            if (!confident) { Reason = !fresh ? GateReason.Stale : float.IsInfinity(predictionError) || float.IsNaN(predictionError) ? GateReason.PredictionInvalid : GateReason.TrackingError; clearSince = -1; SetCollisions(false); return; }
            if (IsColliding) { Reason = GateReason.Enabled; return; }
            if (clearSince < 0) { clearSince = now; Reason = GateReason.Settling; }
            if (now - clearSince < .25 || now < nextBoundsCheck) return;
            nextBoundsCheck = now + .05; // At most 20 bounded AABB checks/second while waiting.
            if (Bounds(owned, out var a) && Bounds(remote, out var b)) {
                a.Expand(.2f); b.Expand(.2f);
                Reason = a.Intersects(b) ? GateReason.Overlap : GateReason.Enabled;
                if (Reason == GateReason.Enabled) SetCollisions(true);
            } else Reason = GateReason.BoundsUnavailable;
        }
        static bool Bounds(Collider[] colliders, out UnityEngine.Bounds bounds)
        {
            bounds = default; bool found = false;
            foreach (var collider in colliders) {
                if (collider == null || collider.isTrigger || !collider.enabled || !collider.gameObject.activeInHierarchy) continue;
                if (!found) { bounds = collider.bounds; found = true; } else bounds.Encapsulate(collider.bounds);
            }
            return found;
        }
        void SetCollisions(bool enabled)
        {
            if (enabled == IsColliding) return;
            foreach (var a in owned) foreach (var b in remote)
                if (a != null && b != null && !a.isTrigger && !b.isTrigger) Physics.IgnoreCollision(a, b, !enabled);
            IsColliding = enabled;
        }
    }
}
