#if UNITY_EDITOR
using UnityEngine;
namespace Perrinn.Drive424.Editor
{
    // Editor wire adapter; filtering and prediction are shared with paired driving.
    public sealed class Drive424ReferenceFilter
    {
        readonly Drive424TrackingFilter filter = new Drive424TrackingFilter();
        public Drive424InputProtocol.State Reference { get; private set; }
        public double SimulationTime => filter.SimulationTime;
        public Vector3 Velocity => filter.Velocity;
        public float YawRate => filter.YawRate;
        public Vector3 Acceleration => filter.Acceleration;
        public float YawAcceleration => filter.YawAcceleration;
        public bool HasAcceleration => filter.HasAcceleration;
        public bool HasReference => filter.HasReference;
        public bool HasVelocity => filter.HasVelocity;
        public const float MaximumAcceleration = Drive424TrackingFilter.MaximumAcceleration;
        public const float MaximumYawAcceleration = Drive424TrackingFilter.MaximumYawAcceleration;
        public const float MaximumMotionInterval = Drive424TrackingFilter.MaximumMotionInterval;
        public bool Push(Drive424InputProtocol.State value, double time)
        {
            bool accepted = filter.Push(new Drive424TrackingReference { sequence = value.sequence, sentAt = value.sentAt,
                position = value.position, heading = value.heading, hasHorizontalVelocity = value.hasHorizontalVelocity,
                horizontalVelocity = value.horizontalVelocity }, time);
            if (accepted) Reference = value;
            return accepted;
        }
        public void PredictMotion(float seconds, out Vector3 position, out Vector3 velocity, out float heading, out float yawRate) =>
            filter.PredictMotion(seconds, out position, out velocity, out heading, out yawRate);
        public void Reset() { filter.Reset(); Reference = default; }
    }
    public sealed class Drive424RecoveryGate
    {
        readonly Drive424TrackingRecovery shared = new Drive424TrackingRecovery();
        public bool ShouldReset(bool fresh, bool newReference, double simulationTime, float error) =>
            shared.ShouldReset(fresh, newReference, simulationTime, error);
        public void Reset() => shared.Reset();
    }

}
#endif
