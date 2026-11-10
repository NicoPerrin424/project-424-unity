#if UNITY_EDITOR
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // Constant work/storage: one accepted pose, one candidate and one preceding motion interval.
    public sealed class Drive424ReferenceFilter
    {
        public Drive424InputProtocol.State Reference { get; private set; }
        public double SimulationTime { get; private set; }
        public Vector3 Velocity { get; private set; }
        public float YawRate { get; private set; }
        public const float MaximumAcceleration = 100f;
        public const float MaximumYawAcceleration = 720f;
        public const float MaximumMotionInterval = .15f;
        public Vector3 Acceleration { get; private set; }
        public float YawAcceleration { get; private set; }
        public bool HasAcceleration { get; private set; }
        float previousInterval;
        Vector3 previousIntervalVelocity;
        public bool HasReference { get; private set; }
        public bool HasVelocity { get; private set; }
        Drive424InputProtocol.State candidate;
        double candidateTime;
        uint observed;
        bool hasCandidate;
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Valid(Drive424InputProtocol.State value) => Finite(value.position.x)
            && Finite(value.position.y) && Finite(value.position.z) && Finite(value.heading)
            && (!value.hasHorizontalVelocity || Drive424InputProtocol.ValidHorizontalVelocity(value.horizontalVelocity));
        static bool Plausible(Drive424InputProtocol.State value, double time,
            Drive424InputProtocol.State previous, double previousTime, Vector3 velocity, float yawRate, bool hasVelocity)
        {
            float dt = (float)(time - previousTime);
            if (dt <= 0) return false;
            // Generous physical envelopes: 540 km/h, 100 m/s² and heading slack.
            float positionTolerance = hasVelocity ? .5f + 50 * dt * dt : .5f + 150 * dt;
            float headingTolerance = hasVelocity ? 10 + 360 * dt * dt : 10 + 360 * dt;
            Vector3 expected = previous.position + (hasVelocity ? velocity * dt : Vector3.zero);
            float heading = previous.heading + (hasVelocity ? yawRate * dt : 0);
            return Vector3.Distance(value.position, expected) <= positionTolerance
                && Mathf.Abs(Mathf.DeltaAngle(heading, value.heading)) <= headingTolerance;
        }
        public bool Push(Drive424InputProtocol.State value, double time)
        {
            if (!Valid(value) || double.IsNaN(time) || double.IsInfinity(time) || value.sequence <= observed) return false;
            if (HasReference && time < SimulationTime) Reset();
            observed = value.sequence;
            if (!HasReference) { Accept(value, time, default, 0, false); return true; }
            if (time <= SimulationTime) return false;
            if (Plausible(value, time, Reference, SimulationTime, Velocity, YawRate, HasVelocity)) {
                Accept(value, time, Reference, SimulationTime, true); return true;
            }
            // A real source respawn is accepted once the following sample confirms
            // a plausible new trajectory. Never derive velocity across the jump.
            if (hasCandidate && Plausible(value, time, candidate, candidateTime, Vector3.zero, 0, false)) {
                Accept(value, time, candidate, candidateTime, true, false); return true;
            }
            candidate = value; candidateTime = time; hasCandidate = true;
            return false;
        }
        void Accept(Drive424InputProtocol.State value, double time, Drive424InputProtocol.State previous,
            double previousTime, bool velocityKnown, bool continuous = true)
        {
            float interval = velocityKnown ? (float)(time - previousTime) : 0;
            Vector3 intervalVelocity = velocityKnown ? (value.position - previous.position) / interval : Vector3.zero;
            Vector3 velocity = intervalVelocity;
            if (value.hasHorizontalVelocity) { velocity.x = value.horizontalVelocity.x; velocity.z = value.horizontalVelocity.y; }
            float yawRate = velocityKnown ? Mathf.DeltaAngle(previous.heading, value.heading) / interval : 0;
            bool usableInterval = interval >= .01f && interval <= MaximumMotionInterval;
            bool deriveAcceleration = continuous && HasVelocity && usableInterval
                && previousInterval >= .01f && previousInterval <= MaximumMotionInterval;
            if (deriveAcceleration) {
                // Unequal sample intervals have different midpoint timestamps.
                float midpointInterval = .5f * (previousInterval + interval);
                Vector3 acceleration = Vector3.ClampMagnitude((intervalVelocity - previousIntervalVelocity) / midpointInterval, MaximumAcceleration);
                float yawAcceleration = Mathf.Clamp((yawRate - YawRate) / midpointInterval,
                    -MaximumYawAcceleration, MaximumYawAcceleration);
                Acceleration = acceleration;
                YawAcceleration = yawAcceleration;
            }
            else { Acceleration = Vector3.zero; YawAcceleration = 0; }
            bool deriveHorizontal = continuous && velocityKnown && usableInterval
                && value.hasHorizontalVelocity && previous.hasHorizontalVelocity;
            if (deriveHorizontal) {
                Vector2 measured = (value.horizontalVelocity - previous.horizontalVelocity) / interval;
                float horizontalLimit = Mathf.Sqrt(Mathf.Max(0, MaximumAcceleration * MaximumAcceleration - Acceleration.y * Acceleration.y));
                measured = Vector2.ClampMagnitude(measured, horizontalLimit);
                Acceleration = new Vector3(measured.x, Acceleration.y, measured.y);
            }
            HasAcceleration = deriveAcceleration || deriveHorizontal;
            HasVelocity = velocityKnown;
            Velocity = velocity; YawRate = yawRate;
            previousIntervalVelocity = intervalVelocity;
            previousInterval = usableInterval ? interval : 0;
            Reference = value; SimulationTime = time; HasReference = true; hasCandidate = false;
        }

        public void PredictMotion(float seconds, out Vector3 position, out Vector3 velocity,
            out float heading, out float yawRate)
        {
            seconds = float.IsNaN(seconds) ? 0 : Mathf.Clamp(seconds, 0, Drive424CloneInput.MaxPredictionTime);
            // Interval velocity belongs at its midpoint. Move it to the latest
            // pose before extrapolating, so P and D refer to the same instant.
            Vector3 endVelocity = Vector3.ClampMagnitude(Velocity + Acceleration * (.5f * previousInterval), 150);
            if (Reference.hasHorizontalVelocity) {
                // Supplied X/Z velocity is already at the reference instant.
                endVelocity.x = Velocity.x; endVelocity.z = Velocity.z;
                endVelocity = Vector3.ClampMagnitude(endVelocity, 150);
            }
            float endYawRate = Mathf.Clamp(YawRate + YawAcceleration * (.5f * previousInterval), -360, 360);
            position = Reference.position + endVelocity * seconds + .5f * Acceleration * seconds * seconds;
            velocity = Vector3.ClampMagnitude(endVelocity + Acceleration * seconds, 150);
            heading = Mathf.DeltaAngle(0, Reference.heading + endYawRate * seconds + .5f * YawAcceleration * seconds * seconds);
            yawRate = Mathf.Clamp(endYawRate + YawAcceleration * seconds, -360, 360);
        }

        public void Reset()
        {
            Reference = candidate = default; SimulationTime = candidateTime = 0; observed = 0;
            previousIntervalVelocity = Vector3.zero;
            Velocity = Acceleration = Vector3.zero; YawRate = YawAcceleration = previousInterval = 0;
            HasReference = HasVelocity = HasAcceleration = hasCandidate = false;
        }
    }
    public sealed class Drive424RecoveryGate
    {
        int count;
        double firstTime, lastTime;
        public bool ShouldReset(bool fresh, bool newReference, double simulationTime, float error)
        {
            if (!fresh || float.IsNaN(error) || float.IsInfinity(error) || error <= Drive424CloneInput.PositionResetDistance) {
                Reset(); return false;
            }
            if (!newReference) return false;
            if (count > 0 && simulationTime <= lastTime) Reset();
            if (count == 0) firstTime = simulationTime;
            lastTime = simulationTime; count++;
            if (count < 3 || simulationTime - firstTime < .1 - .000001) return false;
            Reset(); return true;
        }
        public void Reset() { count = 0; firstTime = lastTime = 0; }
    }
}
#endif
