using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424GhostConstraintSettings
    {
        // Provisional research settings, not a certified PERRINN physics envelope.
        [Range(1, 250), Tooltip("Provisional maximum longitudinal acceleration, m/s².")]
        public float LongitudinalAcceleration = 80;
        [Range(1, 250), Tooltip("Provisional maximum lateral acceleration, m/s².")]
        public float LateralAcceleration = 120;
        [Range(1, 500), Tooltip("Provisional maximum vertical acceleration, m/s².")]
        public float VerticalAcceleration = 200;
        [Range(1, 7200), Tooltip("Provisional maximum angular acceleration, degrees/s².")]
        public float AngularAccelerationDegrees = 1080;
        [Range(0, .5f), Tooltip("Per-snapshot positional tolerance, metres. Larger values allow more correction noise.")]
        public float PositionTolerance = .02f;
        [Range(0, 5), Tooltip("Per-snapshot orientation tolerance, degrees.")]
        public float RotationToleranceDegrees = .2f;
    }
    // Gate the incoming kinematic state, then use the unchanged baseline predictor.
    // No local-car target, exponential blending, delayed playback or second physics rig.
    public sealed class Drive424GhostConstraints
    {
        Drive424EchoProtocol.Snapshot accepted;
        uint sequence;
        bool initialized;
        public int LimitedSnapshots { get; private set; }
        public float RejectedPosition { get; private set; }
        public float RejectedRotation { get; private set; }
        public bool Limited { get; private set; }
        public void Reset() { initialized = false; LimitedSnapshots = 0; RejectedPosition = RejectedRotation = 0; Limited = false; }
        static float Safe(float value, float fallback, float min, float max) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);
        public void Pose(Drive424EchoProtocol.Snapshot state, double now, Drive424GhostConstraintSettings limits,
            out Vector3 position, out Quaternion rotation)
        {
            if (!initialized) { accepted = state; sequence = state.sequence; initialized = true; }
            else if (state.sequence != sequence) {
                double elapsed = state.sentAt - accepted.sentAt;
                if (elapsed <= 0 || elapsed > .25) { accepted = state; Limited = false; RejectedPosition = RejectedRotation = 0; }
                else Accept(state, (float)elapsed, limits ?? new Drive424GhostConstraintSettings());
                sequence = state.sequence;
            }
            Drive424EchoProtocol.Predict(accepted, (float)(now - accepted.sentAt), out position, out rotation);
        }
        void Accept(Drive424EchoProtocol.Snapshot state, float dt, Drive424GhostConstraintSettings limits)
        {
            float longitudinal = Safe(limits.LongitudinalAcceleration, 80, 1, 250);
            float lateral = Safe(limits.LateralAcceleration, 120, 1, 250);
            float vertical = Safe(limits.VerticalAcceleration, 200, 1, 500);
            float angular = Safe(limits.AngularAccelerationDegrees, 1080, 1, 7200);
            float tolerance = Safe(limits.PositionTolerance, .02f, 0, .5f);
            float rotationTolerance = Safe(limits.RotationToleranceDegrees, .2f, 0, 5);
            // Heading coordinates separate lateral/longitudinal corrections from world vertical.
            var forward = Vector3.ProjectOnPlane(accepted.rotation * Vector3.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < .5f) forward = Vector3.forward;
            var axes = Quaternion.LookRotation(forward, Vector3.up);
            var inverse = Quaternion.Inverse(axes);
            var change = inverse * (state.velocity - accepted.velocity);
            change = new Vector3(Mathf.Clamp(change.x, -lateral * dt, lateral * dt),
                Mathf.Clamp(change.y, -vertical * dt, vertical * dt), Mathf.Clamp(change.z, -longitudinal * dt, longitudinal * dt));
            var velocity = accepted.velocity + axes * change;
            var expected = accepted.position + accepted.velocity * dt;
            var residual = inverse * (state.position - expected);
            float halfTimeSquared = .5f * dt * dt;
            residual = new Vector3(Mathf.Clamp(residual.x, -lateral * halfTimeSquared - tolerance, lateral * halfTimeSquared + tolerance),
                Mathf.Clamp(residual.y, -vertical * halfTimeSquared - tolerance, vertical * halfTimeSquared + tolerance),
                Mathf.Clamp(residual.z, -longitudinal * halfTimeSquared - tolerance, longitudinal * halfTimeSquared + tolerance));
            var nextPosition = expected + axes * residual;
            float spin = accepted.angularVelocity.magnitude;
            var expectedRotation = spin < .00001f ? accepted.rotation
                : Quaternion.AngleAxis(spin * dt * Mathf.Rad2Deg, accepted.angularVelocity / spin) * accepted.rotation;
            var nextRotation = Quaternion.RotateTowards(expectedRotation, state.rotation, angular * halfTimeSquared + rotationTolerance);
            var nextAngularVelocity = Vector3.MoveTowards(accepted.angularVelocity, state.angularVelocity, angular * Mathf.Deg2Rad * dt);
            RejectedPosition = Vector3.Distance(nextPosition, state.position);
            RejectedRotation = Quaternion.Angle(nextRotation, state.rotation);
            Limited = RejectedPosition > .00001f || RejectedRotation > .001f || (velocity - state.velocity).sqrMagnitude > .000001f
                || (nextAngularVelocity - state.angularVelocity).sqrMagnitude > .000001f;
            if (Limited) LimitedSnapshots++;
            state.position = nextPosition; state.rotation = nextRotation; state.velocity = velocity; state.angularVelocity = nextAngularVelocity;
            accepted = state;
        }
    }
}
