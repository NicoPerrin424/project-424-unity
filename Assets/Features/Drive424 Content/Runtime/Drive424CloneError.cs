#if UNITY_EDITOR
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // Samples the simulated rigidbody at receipt of a new reference. The returned
    // pose is delayed; these diagnostics neither extrapolate nor modify the vehicle.
    public sealed class Drive424CloneError
    {
        public uint Sequence { get; private set; }
        public double SentAt { get; private set; }
        public float PositionError { get; private set; }
        public float HeadingError { get; private set; }
        public bool Fresh(double now) => Sequence > 0 && now >= SentAt && now - SentAt <= .25;
        public bool Sample(Drive424InputProtocol.State reference, Vector3 simulatedPosition, Quaternion simulatedRotation, double now)
        {
            if (reference.sequence <= Sequence || double.IsNaN(reference.sentAt) || double.IsInfinity(reference.sentAt)
                || double.IsNaN(now) || double.IsInfinity(now)
                || now < reference.sentAt || now - reference.sentAt > .25) return false;
            float distance = Vector3.Distance(reference.position, simulatedPosition);
            float heading = Mathf.DeltaAngle(reference.heading, simulatedRotation.eulerAngles.y);
            if (float.IsNaN(distance) || float.IsInfinity(distance) || float.IsNaN(heading) || float.IsInfinity(heading)) return false;
            Sequence = reference.sequence; SentAt = reference.sentAt; PositionError = distance; HeadingError = heading;
            return true;
        }
        public void Reset() { Sequence = 0; SentAt = 0; PositionError = HeadingError = 0; }
    }
}
#endif
