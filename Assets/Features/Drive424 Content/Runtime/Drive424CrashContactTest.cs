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
        BoxCollider hull;
        bool originalModifiable;
        volatile int hullId;
        volatile bool shared;
        volatile float stepSeconds;
        float pendingImpulse, lastContactTime;
        bool capturing;

        public void Attach(BoxCollider collider, bool useShared)
        {
            hull = collider;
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
                if (hullFirst || hullSecond) ApplyCurve(pair, dt);
            }
        }

        static void ApplyCurve(ModifiableContactPair pair, float dt)
        {
            int count = 0;
            float deepest = 0;
            for (int i = 0; i < pair.contactCount; i++) {
                if (Math.Abs(pair.GetNormal(i).y) > MaximumVerticalNormal) continue;
                count++;
                deepest = Math.Max(deepest, -pair.GetSeparation(i));
            }
            if (count == 0) return;
            const float onsetTravel = .05f;
            const float onsetForce = 126230f;
            const float crushSlope = 106819f;
            float force = deepest <= onsetTravel ? onsetForce * deepest / onsetTravel
                : onsetForce + crushSlope * (deepest - onsetTravel);
            float impulse = force * dt / count;
            for (int i = 0; i < pair.contactCount; i++) {
                if (Math.Abs(pair.GetNormal(i).y) > MaximumVerticalNormal) continue;
                float separation = pair.GetSeparation(i);
                // Keep the actual contact normal and friction. Allow overlap before the rigid stop.
                pair.SetSeparation(i, Math.Min(0, separation + TrialTravel));
                if (deepest < TrialTravel) {
                    pair.SetBounciness(i, 0);
                    pair.SetMaxImpulse(i, Math.Min(pair.GetMaxImpulse(i), impulse));
                }
            }
        }
    }
}
#endif
