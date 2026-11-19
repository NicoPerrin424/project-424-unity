using UnityEngine;

namespace Perrinn.Drive424
{
    // Grounded chassis oscillations do not sustain their instantaneous angular rate.
    // Keep the shared yaw forecast; damp only pitch/roll extrapolation, without actors or history.
    public static class Drive424AttitudePrediction
    {
        public const float ResponseSeconds = .03f;
        public static bool TryPredict(Drive424PairProtocol.State latest, float seconds,
            Drive424TrackingTarget original, Vector3 angularAcceleration,
            out Drive424TrackingTarget target, out Vector3 acceleration, float response = ResponseSeconds)
        {
            target = original; acceleration = angularAcceleration;
            if (!Finite(seconds) || seconds < 0 || seconds > .3f || !Finite(response) || response <= 0
                || !Finite(latest.angularVelocity) || !Finite(original.angularVelocity) || !Finite(angularAcceleration)
                || !Valid(latest.rotation) || !Valid(original.rotation)
                || (latest.rotation.normalized * Vector3.up).y < .5f) return false;
            Vector3 originalForward = original.rotation * Vector3.forward;
            originalForward.y = 0;
            if (originalForward.sqrMagnitude < .000001f) return false;
            float decay = Mathf.Exp(-seconds / response);
            float horizon = response * (1 - decay);
            Vector3 rate = new Vector3(latest.angularVelocity.x, 0, latest.angularVelocity.z);
            Vector3 turn = rate * horizon;
            Quaternion rotation = (turn.sqrMagnitude < .00000001f ? Quaternion.identity
                : Quaternion.AngleAxis(turn.magnitude * Mathf.Rad2Deg, turn.normalized)) * latest.rotation.normalized;
            Vector3 forward = rotation * Vector3.forward; forward.y = 0;
            if (forward.sqrMagnitude < .000001f) return false;
            var heading = Quaternion.LookRotation(originalForward, Vector3.up);
            var headingCorrection = heading * Quaternion.Inverse(Quaternion.LookRotation(forward, Vector3.up));
            target.rotation = headingCorrection * rotation;
            rate = headingCorrection * rate;
            target.angularVelocity = rate * decay + Vector3.up * original.angularVelocity.y;
            acceleration = -rate * (decay / response) + Vector3.up * angularAcceleration.y;
            return true;
        }
        static bool Valid(Quaternion q) {
            float squared = q.x*q.x + q.y*q.y + q.z*q.z + q.w*q.w;
            return Finite(squared) && squared > .000001f;
        }
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
