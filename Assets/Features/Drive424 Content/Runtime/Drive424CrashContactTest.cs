#if UNITY_EDITOR
using System;
using Unity.Collections;
using UnityEngine;

namespace Perrinn.Drive424
{
    [DefaultExecutionOrder(10000)]
    public sealed class Drive424CrashContactTest : MonoBehaviour
    {
        public const float TrialTravel = 1f;
        const float MaximumVerticalNormal = .45f;
        const float HullCentreClearance = .10f;
        const float QuietSeconds = .25f;
        const float MinimumForceKn = .5f;
        public sealed class Trace
        {
            readonly float[] forces = new float[1000];
            public int Count { get; private set; }
            public float PeakKn { get; private set; }
            public float StepSeconds { get; private set; }
            public int Revision { get; private set; }
            public bool Full => Count == forces.Length;
            public float ForceKn(int index) => forces[index];

            internal void Begin(float dt)
            {
                Count = 0;
                PeakKn = 0;
                StepSeconds = dt;
            }

            internal void Add(float force)
            {
                forces[Count++] = force;
                Revision++;
                PeakKn = Mathf.Max(PeakKn, force);
            }
        }

        public Trace Original { get; } = new Trace();
        public Trace Shared { get; } = new Trace();
        Collider hull;
        Vector3[] hullOffsets;
        bool originalModifiable;
        volatile int hullId;
        volatile bool shared;
        volatile float stepSeconds;
        float pendingImpulse, lastContactTime;
        bool capturing;

        public void Attach(Collider collider, Vector3[] hullVertices, Vector3 hullCenter, bool useShared)
        {
            hull = collider;
            Vector3 scale = hull.transform.lossyScale;
            for (int i = 0; i < hullVertices.Length; i++)
                hullVertices[i] = Vector3.Scale(hullVertices[i] - hullCenter, scale);
            hullOffsets = hullVertices;
            originalModifiable = hull.hasModifiableContacts;
            // Keep registration stable when changing the test model between runs.
            hull.hasModifiableContacts = true;
            hullId = hull.GetInstanceID();
            stepSeconds = Time.fixedDeltaTime;
            SetShared(useShared);
        }

        public void SetShared(bool value)
        {
            shared = value;
            pendingImpulse = 0;
            lastContactTime = float.NegativeInfinity;
            capturing = false;
        }

        void OnEnable()
        {
            Physics.ContactModifyEvent += Modify;
            Physics.ContactModifyEventCCD += Modify;
        }

        void OnDisable()
        {
            Physics.ContactModifyEvent -= Modify;
            Physics.ContactModifyEventCCD -= Modify;
            if (hull) hull.hasModifiableContacts = originalModifiable;
        }

        void FixedUpdate()
        {
            float dt = stepSeconds;
            Record(dt > 0 ? pendingImpulse / dt / 1000 : 0, dt);
            pendingImpulse = 0;
            stepSeconds = Time.fixedDeltaTime;
        }

        void Record(float force, float dt)
        {
            float now = Time.fixedTime;
            var trace = shared ? Shared : Original;
            if (force >= MinimumForceKn) {
                if (!capturing && now - lastContactTime >= QuietSeconds) {
                    trace.Begin(dt);
                    capturing = true;
                }
                lastContactTime = now;
            }
            if (!capturing) return;
            if (now - lastContactTime >= QuietSeconds || trace.Full || trace.StepSeconds != dt) {
                capturing = false;
                return;
            }
            trace.Add(force);
        }

        void OnCollisionEnter(Collision collision) => Measure(collision);
        void OnCollisionStay(Collision collision) => Measure(collision);

        void Measure(Collision collision)
        {
            if (collision.rigidbody || !hull) return;
            for (int i = 0; i < collision.contactCount; i++) {
                var contact = collision.GetContact(i);
                if (contact.thisCollider == hull && Math.Abs(contact.normal.y) <= MaximumVerticalNormal) {
                    pendingImpulse += Math.Abs(Vector3.Dot(collision.impulse, contact.normal));
                    return;
                }
            }
        }

        // Physics can call this on worker threads. Read only primitive snapshots and pair data.
        void Modify(PhysicsScene scene, NativeArray<ModifiableContactPair> pairs)
        {
            if (!shared) return;
            int colliderId = hullId;
            float dt = stepSeconds;
            for (int i = 0; i < pairs.Length; i++) {
                var pair = pairs[i];
                bool hullFirst = pair.colliderInstanceID == colliderId && pair.otherBodyInstanceID == 0;
                bool hullSecond = pair.otherColliderInstanceID == colliderId && pair.bodyInstanceID == 0;
                if (hullFirst || hullSecond)
                    ApplyCurve(pair, dt, Quaternion.Inverse(hullFirst ? pair.rotation : pair.otherRotation), hullOffsets);
            }
        }

        static void ApplyCurve(ModifiableContactPair pair, float dt, Quaternion hullInverse, Vector3[] offsets)
        {
            int count = 0;
            float deepest = 0;
            float travelLimit = TrialTravel;
            for (int i = 0; i < pair.contactCount; i++) {
                Vector3 normal = pair.GetNormal(i);
                if (Math.Abs(normal.y) > MaximumVerticalNormal) continue;
                count++;
                deepest = Math.Max(deepest, -pair.GetSeparation(i));
                // Keep the hull centre on the approach side of thin, one-sided barriers.
                Vector3 localNormal = hullInverse * normal;
                float forwardSupport = 0;
                float backwardSupport = 0;
                foreach (Vector3 offset in offsets) {
                    float projection = Vector3.Dot(localNormal, offset);
                    forwardSupport = Math.Max(forwardSupport, projection);
                    backwardSupport = Math.Max(backwardSupport, -projection);
                }
                float support = Math.Min(forwardSupport, backwardSupport);
                travelLimit = Math.Min(travelLimit, Math.Max(0, support - HullCentreClearance));
            }
            if (count == 0) return;
            const float onsetTravel = .05f;
            const float onsetForce = 126230f;
            const float crushSlope = 106819f;
            float force = deepest <= onsetTravel ? onsetForce * deepest / onsetTravel
                : onsetForce + crushSlope * (deepest - onsetTravel);
            // Add the same progressive resistance at the end of the shared curve in every direction.
            const float endRampStart = .50f;
            const float maximumAdditionalForce = 1000000f;
            float endTravel = Math.Max(0, Math.Min(TrialTravel, deepest) - endRampStart)
                / (TrialTravel - endRampStart);
            force += maximumAdditionalForce * endTravel * endTravel;
            float impulse = force * dt / count;
            for (int i = 0; i < pair.contactCount; i++) {
                if (Math.Abs(pair.GetNormal(i).y) > MaximumVerticalNormal) continue;
                float separation = pair.GetSeparation(i);
                // Keep the actual contact normal and friction. Allow overlap before the rigid stop.
                pair.SetSeparation(i, Math.Min(0, separation + travelLimit));
                pair.SetBounciness(i, 0);
                if (deepest < travelLimit)
                    pair.SetMaxImpulse(i, Math.Min(pair.GetMaxImpulse(i), impulse));
            }
        }
    }
}
#endif
