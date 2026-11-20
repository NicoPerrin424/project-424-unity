using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Fail closed on uncertain/stale prediction and while bodies overlap.
    public sealed class Drive424PairCollisions : MonoBehaviour
    {
        public const float MaximumPredictionError = .4f;
        const double CollisionIndicatorHold = .3;
        Collider[] owned, remote;
        Rigidbody ownedBody, remoteBody;
        Drive424PairInput input;
        bool configured;
        readonly Drive424CollisionConfidence confidence = new Drive424CollisionConfidence();
        double nextBoundsCheck;
        double collisionIndicatorUntil;
        public float Confidence => confidence.Fraction;
        public bool InErrorGrace => IsColliding && confidence.InErrorGrace;
        public bool InAgeGrace => confidence.InAgeGrace;
        public bool IsColliding { get; private set; }
        // IsColliding remains the computed gate, used by indicators and pair checks.
        public bool ReplayBot { get; private set; }
        public bool PhysicalContactEnabled => IsColliding && !ReplayBot;
        public bool ShowCollisionDisabled(double now) =>
            configured && (!IsColliding || now < collisionIndicatorUntil);
        public float LastPredictionError { get; private set; }
        public enum GateReason { Unconfigured, Stale, PredictionInvalid, TrackingError, Settling, Overlap, BoundsUnavailable, Enabled }
        public GateReason Reason { get; private set; }
        public enum Blocker { NoClone, Enabled, Stale, InvalidPrediction, TrackingError,
            Confidence, BoundsCheckPending, Overlap, BoundsUnavailable, PositionRecovery, ControllerReset, DetailSuspended }
        public Blocker CurrentBlocker { get; private set; }
        public Drive424PairPredictionFailure GatePredictionFailure { get; private set; }
        public event Action<Blocker, Drive424PairPredictionFailure> ContactDisabled;
        public static bool ShouldEnable(bool fresh, bool overlapping, float predictionError) =>
            fresh && !overlapping && predictionError >= 0 && predictionError <= MaximumPredictionError;
        public void Configure(Perrinn424CarController owner, Perrinn424CarController other, Drive424PairInput controls, bool replayBot = false)
        {
            if (configured) SetCollisions(true);
            ReplayBot = replayBot;
            owned = owner.GetComponentsInChildren<Collider>(true); remote = other.GetComponentsInChildren<Collider>(true);
            if (owned.Length > 128 || remote.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
            ownedBody = owner.GetComponent<Rigidbody>(); remoteBody = other.GetComponent<Rigidbody>(); input = controls;
            if (controls != null) controls.Collisions = this;
            configured = true; SetGate(GateReason.Stale, Blocker.Stale); IsColliding = true; confidence.Reset(); SetCollisions(false, initializing: true);
        }
        void FixedUpdate()
        {
            if (input != null && !input.PhysicsActive) return;
            // Paired controls evaluate the gate on their selected control tick.
            // Freshness failure remains immediate even between those ticks.
            if (input == null || !input.Fresh) Evaluate(false, Drive424PairClient.Now, float.PositiveInfinity);
        }
        public void SuspendForRecovery(Blocker blocker = Blocker.PositionRecovery,
            Drive424PairPredictionFailure failure = Drive424PairPredictionFailure.None, bool forceCollisionUpdate = false)
        {
            confidence.Reset(); nextBoundsCheck = 0;
            SetGate(GateReason.Settling, blocker, failure);
            if (forceCollisionUpdate && configured) IsColliding = true;
            SetCollisions(false);
        }
        void SetGate(GateReason reason, Blocker blocker,
            Drive424PairPredictionFailure failure = Drive424PairPredictionFailure.None)
        {
            Reason = reason;
            CurrentBlocker = blocker;
            GatePredictionFailure = failure;
        }
        public void Evaluate(bool fresh, double now, float predictionError, Drive424PairPredictionFailure failure = Drive424PairPredictionFailure.None)
        {
            if (input != null && !input.PhysicsActive) {
                SuspendForRecovery(Blocker.DetailSuspended); return;
            }

            if (!configured || ownedBody == null || remoteBody == null) return;
            LastPredictionError = predictionError;
            if (failure == Drive424PairPredictionFailure.None && input != null) failure = input.PredictionFailure;
            bool ready = confidence.Observe(fresh, predictionError, now, failure == Drive424PairPredictionFailure.AgeTooOld);
            bool invalid = float.IsInfinity(predictionError) || float.IsNaN(predictionError) || predictionError < 0;
            if (!fresh || invalid) {
                SetGate(!fresh ? GateReason.Stale : GateReason.PredictionInvalid,
                    !fresh ? Blocker.Stale : Blocker.InvalidPrediction, failure);
                SetCollisions(false); return;
            }
            if (predictionError > MaximumPredictionError && (!IsColliding || !ready)) {
                SetGate(GateReason.TrackingError, Blocker.TrackingError); SetCollisions(false); return;
            }
            if (!ready) { SetGate(GateReason.Settling, Blocker.Confidence); SetCollisions(false); return; }
            if (IsColliding) { SetGate(GateReason.Enabled, Blocker.Enabled); return; }
            SetGate(GateReason.Settling, Blocker.BoundsCheckPending);
            if (now < nextBoundsCheck) return;
            nextBoundsCheck = now + .05; // At most 20 bounded AABB checks/second while waiting.
            if (Bounds(owned, out var a) && Bounds(remote, out var b)) {
                a.Expand(.2f); b.Expand(.2f);
                if (a.Intersects(b)) SetGate(GateReason.Overlap, Blocker.Overlap);
                else { SetGate(GateReason.Enabled, Blocker.Enabled); SetCollisions(true); }
            } else SetGate(GateReason.BoundsUnavailable, Blocker.BoundsUnavailable);
        }
        internal static bool Bounds(Collider[] colliders, out UnityEngine.Bounds bounds)
        {
            bounds = default; bool found = false;
            foreach (var collider in colliders) {
                if (collider == null || collider.isTrigger || !collider.enabled || !collider.gameObject.activeInHierarchy) continue;
                if (!found) { bounds = collider.bounds; found = true; } else bounds.Encapsulate(collider.bounds);
            }
            return found;
        }
        void SetCollisions(bool enabled, bool initializing = false)
        {
            if (enabled == IsColliding) return;
            foreach (var a in owned) foreach (var b in remote)
                if (a != null && b != null && !a.isTrigger && !b.isTrigger) Physics.IgnoreCollision(a, b, !enabled || ReplayBot);
            IsColliding = enabled;
            if (enabled) collisionIndicatorUntil = Time.unscaledTimeAsDouble + CollisionIndicatorHold;
            if (!enabled && !initializing) ContactDisabled?.Invoke(CurrentBlocker, GatePredictionFailure);
        }
    }
}
