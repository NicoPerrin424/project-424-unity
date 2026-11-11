using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Fail closed on uncertain/stale prediction and while bodies overlap.
    public sealed class Drive424PairCollisions : MonoBehaviour
    {
        public const float MaximumPredictionError = .4f;
        Collider[] owned, remote;
        Rigidbody ownedBody, remoteBody;
        Drive424PairInput input;
        bool configured;
        Action<PhysicsScene, NativeArray<ModifiableContactPair>> modifyContacts;
        readonly List<Collider> enabledContactModification = new List<Collider>();
        Drive424PairVisibility visibility;
        readonly Drive424CollisionConfidence confidence = new Drive424CollisionConfidence();
        double nextBoundsCheck;
        public float Confidence => confidence.Fraction;
        public bool InErrorGrace => IsColliding && confidence.InErrorGrace;
        public bool InAgeGrace => confidence.InAgeGrace;
        public bool IsColliding { get; private set; }
        public bool VisuallySolid { get; private set; }
        public static bool RetainSolidAppearance(bool wasSolid, bool colliding, float confidence) =>
            colliding || (wasSolid && confidence >= 1 - .000001f);
        public float LastPredictionError { get; private set; }
        public enum GateReason { Unconfigured, Stale, PredictionInvalid, TrackingError, Settling, Overlap, BoundsUnavailable, Enabled }
        public GateReason Reason { get; private set; }
        public enum Blocker { NoClone, Enabled, Stale, InvalidPrediction, TrackingError,
            Confidence, BoundsCheckPending, Overlap, BoundsUnavailable, PositionRecovery, ControllerReset }
        public Blocker CurrentBlocker { get; private set; }
        public Drive424PairPredictionFailure GatePredictionFailure { get; private set; }
        public event Action<Blocker, Drive424PairPredictionFailure> ContactDisabled;
        public static bool ShouldEnable(bool fresh, bool overlapping, float predictionError) =>
            fresh && !overlapping && predictionError >= 0 && predictionError <= MaximumPredictionError;
        public void Configure(Perrinn424CarController owner, Perrinn424CarController other, Drive424PairInput controls)
        {
            StopModifyingContacts();
            if (configured) SetCollisions(true);
            visibility?.Dispose(); visibility = new Drive424PairVisibility(other.gameObject);
            owned = owner.GetComponentsInChildren<Collider>(true); remote = other.GetComponentsInChildren<Collider>(true);
            if (owned.Length > 128 || remote.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
            ownedBody = owner.GetComponent<Rigidbody>(); remoteBody = other.GetComponent<Rigidbody>(); input = controls;
            if (controls != null) controls.Collisions = this;
            configured = true; SetGate(GateReason.Stale, Blocker.Stale); IsColliding = true; confidence.Reset(); SetCollisions(false, initializing: true); VisuallySolid = false; visibility.SetSolid(false);
            StartModifyingContacts();
        }
        void OnEnable() { StartModifyingContacts(); }
        void OnDisable() { StopModifyingContacts(); }
        void StartModifyingContacts()
        {
            if (!configured || !isActiveAndEnabled || modifyContacts != null) return;
            var ownedIds = new HashSet<int>();
            var remoteIds = new HashSet<int>();
            foreach (var collider in owned)
                if (collider != null && !collider.isTrigger) ownedIds.Add(collider.GetInstanceID());
            foreach (var collider in remote) {
                if (collider == null || collider.isTrigger) continue;
                remoteIds.Add(collider.GetInstanceID());
                if (collider.hasModifiableContacts) continue;
                collider.hasModifiableContacts = true;
                enabledContactModification.Add(collider);
            }
            // Unity can call this from physics workers. Capture only read-only collider IDs.
            modifyContacts = (_, pairs) => {
                for (int i = 0; i < pairs.Length; i++) {
                    var pair = pairs[i];
                    bool remoteFirst = remoteIds.Contains(pair.colliderInstanceID) && ownedIds.Contains(pair.otherColliderInstanceID);
                    bool remoteSecond = remoteIds.Contains(pair.otherColliderInstanceID) && ownedIds.Contains(pair.colliderInstanceID);
                    if (!remoteFirst && !remoteSecond) continue;

                    // The clone participates in contact, but only the player receives the impulse.
                    var mass = pair.massProperties;
                    if (remoteFirst) {
                        mass.inverseMassScale = 0;
                        mass.inverseInertiaScale = 0;
                    } else {
                        mass.otherInverseMassScale = 0;
                        mass.otherInverseInertiaScale = 0;
                    }
                    pair.massProperties = mass;
                }
            };
            Physics.ContactModifyEvent += modifyContacts;
            Physics.ContactModifyEventCCD += modifyContacts;
        }
        void StopModifyingContacts()
        {
            if (modifyContacts == null) return;
            Physics.ContactModifyEvent -= modifyContacts;
            Physics.ContactModifyEventCCD -= modifyContacts;
            modifyContacts = null;
            foreach (var collider in enabledContactModification)
                if (collider != null) collider.hasModifiableContacts = false;
            enabledContactModification.Clear();
        }
        void LateUpdate()
        {
            VisuallySolid = RetainSolidAppearance(VisuallySolid, IsColliding, Confidence);
            visibility?.SetSolid(VisuallySolid);
        }
        void OnDestroy() { visibility?.Dispose(); visibility = null; }
        void FixedUpdate()
        {
            // Paired controls evaluate the gate on their selected control tick.
            // Freshness failure remains immediate even between those ticks.
            if (input == null || !input.Fresh) Evaluate(false, Drive424PairClient.Now, float.PositiveInfinity);
        }
        public void SuspendForRecovery(Blocker blocker = Blocker.PositionRecovery,
            Drive424PairPredictionFailure failure = Drive424PairPredictionFailure.None)
        {
            confidence.Reset(); nextBoundsCheck = 0;
            SetGate(GateReason.Settling, blocker, failure);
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
            if (!configured || ownedBody == null || remoteBody == null) return;
            LastPredictionError = predictionError;
            if (input != null && input.RecoveryPending) { SuspendForRecovery(); return; }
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
                if (a != null && b != null && !a.isTrigger && !b.isTrigger) Physics.IgnoreCollision(a, b, !enabled);
            IsColliding = enabled;
            if (!enabled && !initializing) ContactDisabled?.Invoke(CurrentBlocker, GatePredictionFailure);
        }
    }
}
