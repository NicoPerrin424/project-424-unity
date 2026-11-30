using UnityEngine;

namespace Perrinn.Drive424
{
    public struct Drive424TrackingReference
    {
        public uint sequence;
        public double sentAt;
        public Vector3 position;
        public float heading;
        public bool hasHorizontalVelocity;
        public bool hasFullMotion;
        public Quaternion rotation;
        public Vector3 velocity, angularVelocity;
        public Vector2 horizontalVelocity;
        public static Drive424TrackingReference FromPair(Drive424PairProtocol.State state) => new Drive424TrackingReference {
            sequence = state.sequence, sentAt = state.sentAt, position = state.position,
            heading = Mathf.DeltaAngle(0, state.rotation.eulerAngles.y), hasHorizontalVelocity = true,
            hasFullMotion = true, rotation = state.rotation, velocity = state.velocity, angularVelocity = state.angularVelocity,
            horizontalVelocity = new Vector2(state.velocity.x, state.velocity.z)
        };
    }
    // Constant work/storage: one accepted pose, one candidate and one preceding motion interval.
    public sealed class Drive424TrackingFilter
    {
        public Drive424TrackingReference Reference { get; private set; }
        public double SimulationTime { get; private set; }
        public Vector3 Velocity { get; private set; }
        public float YawRate { get; private set; }
        public const float MaximumAcceleration = 100f;
        public const float MaximumYawAcceleration = 720f;
        public const float MaximumMotionInterval = Drive424MotionInterval.MaximumWallSeconds;
        public Vector3 Acceleration { get; private set; }
        public float YawAcceleration { get; private set; }
        public bool HasAcceleration { get; private set; }
        float previousInterval;
        Vector3 previousIntervalVelocity;
        public bool Relocated { get; private set; }
        public bool HasReference { get; private set; }
        public bool HasVelocity { get; private set; }
        Drive424TrackingReference candidate;
        double candidateTime;
        uint observed;
        bool hasCandidate;
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool ValidHorizontalVelocity(Vector2 velocity) => Finite(velocity.x) && Finite(velocity.y)
            && (double)velocity.x * velocity.x + (double)velocity.y * velocity.y <= 22500d;
        internal static bool Valid(Drive424TrackingReference value) => Finite(value.position.x)
            && Finite(value.position.y) && Finite(value.position.z) && Finite(value.heading)
            && (!value.hasHorizontalVelocity || ValidHorizontalVelocity(value.horizontalVelocity))
            && (!value.hasFullMotion || Finite(value.velocity.x) && Finite(value.velocity.y) && Finite(value.velocity.z)
                && value.velocity.sqrMagnitude<=22500 && Finite(value.angularVelocity.x) && Finite(value.angularVelocity.y)
                && Finite(value.angularVelocity.z) && value.angularVelocity.sqrMagnitude<=900
                && Finite(Quaternion.Dot(value.rotation,value.rotation)) && Mathf.Abs(Quaternion.Dot(value.rotation,value.rotation)-1)<=.01f);
        internal static bool Plausible(Drive424TrackingReference value, double time,
            Drive424TrackingReference previous, double previousTime, Vector3 velocity, float yawRate, bool hasVelocity)
        {
            float dt = (float)(time - previousTime);
            if (dt <= 0) return false;
            // Generous physical envelopes: 540 km/h, 100 m/s² and heading slack.
            float positionTolerance = hasVelocity ? .5f + 50 * dt * dt : .5f + 150 * dt;
            float headingTolerance = hasVelocity ? 10 + 360 * dt * dt : 10 + 360 * dt;
            Vector3 expected = previous.position + (hasVelocity ? velocity * dt : Vector3.zero);
            float heading = previous.heading + (hasVelocity ? yawRate * dt : 0);
            float positionError=Vector3.Distance(value.position,expected);
            if(previous.hasFullMotion && value.hasFullMotion) {
                // A contact impulse can change instantaneous velocity within the interval.
                // Keep the same spatial envelope, also testing its endpoint-velocity integral.
                var integrated=previous.position+(previous.velocity+value.velocity)*(.5f*dt);
                positionError=Mathf.Min(positionError,Vector3.Distance(value.position,integrated));
                var turn=(previous.angularVelocity+value.angularVelocity)*(.5f*dt);
                var rotation=turn.sqrMagnitude<1e-10f?previous.rotation
                    :Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn.normalized)*previous.rotation;
                // Endpoint angular rates bound a contact impulse without assuming its time within the interval.
                // Quaternion distance remains well-defined through a rollover's Euler-heading flips.
                float turnLimit=headingTolerance+Mathf.Max(previous.angularVelocity.magnitude,value.angularVelocity.magnitude)*dt*Mathf.Rad2Deg;
                return positionError<=positionTolerance && (Quaternion.Angle(rotation,value.rotation)<=headingTolerance
                    || Quaternion.Angle(previous.rotation,value.rotation)<=turnLimit);
            }
            return positionError <= positionTolerance && Mathf.Abs(Mathf.DeltaAngle(heading, value.heading)) <= headingTolerance;
        }
        public bool Push(Drive424TrackingReference value, double time, float simulationRate = 1)
        {
            if (!Valid(value) || double.IsNaN(time) || double.IsInfinity(time) || value.sequence <= observed) return false;
            if (HasReference && time < SimulationTime) Reset();
            observed = value.sequence;
            if (!HasReference) { Accept(value, time, default, 0, false, simulationRate: simulationRate); return true; }
            if (time <= SimulationTime) return false;
            if (Plausible(value, time, Reference, SimulationTime, Velocity, YawRate, HasVelocity)) {
                Accept(value, time, Reference, SimulationTime, true, simulationRate: simulationRate); return true;
            }
            // A real source respawn is accepted once the following sample confirms
            // a plausible new trajectory. Never derive velocity across the jump.
            if (hasCandidate && Plausible(value, time, candidate, candidateTime, Vector3.zero, 0, false)) {
                Accept(value, time, candidate, candidateTime, true, false, simulationRate); return true;
            }
            candidate = value; candidateTime = time; hasCandidate = true;
            return false;
        }
        void Accept(Drive424TrackingReference value, double time, Drive424TrackingReference previous,
            double previousTime, bool velocityKnown, bool continuous = true, float simulationRate = 1)
        {
            Relocated=!continuous;
            float interval = velocityKnown ? (float)(time - previousTime) : 0;
            Vector3 intervalVelocity = velocityKnown ? (value.position - previous.position) / interval : Vector3.zero;
            Vector3 velocity = intervalVelocity;
            if (value.hasHorizontalVelocity) { velocity.x = value.horizontalVelocity.x; velocity.z = value.horizontalVelocity.y; }
            if(value.hasFullMotion)velocity=value.velocity;
            float yawRate = value.hasFullMotion?value.angularVelocity.y
                :velocityKnown ? Mathf.DeltaAngle(previous.heading, value.heading) / interval : 0;
            bool usableInterval = Drive424MotionInterval.Usable(interval, simulationRate);
            bool deriveAcceleration = continuous && HasVelocity && usableInterval
                && previousInterval > 0;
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


        public void Reset()
        {
            Reference = candidate = default; SimulationTime = candidateTime = 0; observed = 0;
            previousIntervalVelocity = Vector3.zero;
            Velocity = Acceleration = Vector3.zero; YawRate = YawAcceleration = previousInterval = 0;
            Relocated=false;
            HasReference = HasVelocity = HasAcceleration = hasCandidate = false;
        }
    }
}
