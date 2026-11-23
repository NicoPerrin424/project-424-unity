using UnityEngine;

namespace Perrinn.Drive424
{
    // Supplied velocities are instantaneous, unlike pose-derived interval averages.
    public sealed class Drive424PairPrediction
    {
        Drive424PairProtocol.State latest;
        Vector3 acceleration, angularAcceleration;
        bool hasReference;
        public Vector3 Acceleration => acceleration;
        public Vector3 AngularAcceleration => angularAcceleration;
        public void Reset()
        {
            latest = default;
            acceleration = angularAcceleration = Vector3.zero;
            hasReference = false;
        }
        public void Push(Drive424PairProtocol.State state)
        {
            if (hasReference && state.sequence == latest.sequence) return;
            double interval = state.sourceTime - latest.sourceTime;
            acceleration = angularAcceleration = Vector3.zero;
            if (hasReference && Drive424MotionInterval.Usable(interval, state.simulationRate)) {
                float dt = (float)interval;
                Vector3 expected = latest.position + latest.velocity * dt;
                // Never derive acceleration across a relocation/discontinuous source.
                if (Vector3.Distance(expected, state.position) <= .5f + 50 * dt * dt) {
                    acceleration = Vector3.ClampMagnitude((state.velocity - latest.velocity) / dt, 100);
                    angularAcceleration = Vector3.ClampMagnitude((state.angularVelocity - latest.angularVelocity) / dt, 720 * Mathf.Deg2Rad);
                }
            }
            latest = state; hasReference = true;
        }
        public void Predict(float seconds, out Vector3 position, out Quaternion rotation, out Vector3 velocity, out Vector3 angularVelocity)
        {
            position = latest.position + latest.velocity * seconds + .5f * acceleration * seconds * seconds;
            velocity = Vector3.ClampMagnitude(latest.velocity + acceleration * seconds, 150);
            Vector3 turn = latest.angularVelocity * seconds + .5f * angularAcceleration * seconds * seconds;
            rotation = turn.sqrMagnitude > .00000001f
                ? Quaternion.AngleAxis(turn.magnitude * Mathf.Rad2Deg, turn.normalized) * latest.rotation : latest.rotation;
            angularVelocity = Vector3.ClampMagnitude(latest.angularVelocity + angularAcceleration * seconds, 30);
        }
    }
}
