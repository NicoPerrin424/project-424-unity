using UnityEngine;

namespace Perrinn424.AerodynamicsSystem
{
    // Deliberately bounded empirical model, not a measured 424 wake map.
    public static class AeroWake
    {
        public const int MaximumCars = 32;
        public const float Range = 120f;
        const float CombinedHalfLengths = 5f;
        const float MaximumCentreDistance = Range + CombinedHalfLengths + 1f;
        public const float DragReduction = .20f;
        public const float FrontLoss = .15f;
        public const float RearLoss = .10f;
        public const float ResponseTime = .20f;

        public static float Strength(Vector3 followerPosition, Vector3 followerForward, Vector3 followerVelocity,
            Vector3 leaderPosition, Quaternion leaderRotation, Vector3 leaderVelocity)
        {
            Vector3 offset = followerPosition - leaderPosition;
            // The extra metre covers lateral and vertical offsets at the wake's far end.
            if (offset.sqrMagnitude > MaximumCentreDistance * MaximumCentreDistance) return 0;
            Vector3 up = leaderRotation * Vector3.up;
            Vector3 velocity = Vector3.ProjectOnPlane(leaderVelocity, up);
            float speed = velocity.magnitude;
            if (speed <= 10f) return 0;
            Vector3 direction = velocity / speed;
            if (Vector3.Dot(direction, leaderRotation * Vector3.forward) < .5f
                || Vector3.Dot(followerVelocity, direction) <= 0) return 0;

            // Approximate 5 m combined half-lengths, measured from chassis COMs.
            float gap = -Vector3.Dot(offset, direction) - CombinedHalfLengths;
            if (gap < 0 || gap >= Range) return 0;
            float height = Mathf.Abs(Vector3.Dot(offset, up));
            float lateral = Mathf.Abs(Vector3.Dot(offset, Vector3.Cross(up, direction)));
            float halfWidth = 1.5f + .02f * gap;
            float along = 1f - gap / Range;
            float across = 1f - Mathf.SmoothStep(0, 1, lateral / halfWidth);
            float vertical = 1f - Mathf.SmoothStep(0, 1, (height - .5f) / 1.5f);
            float alignment = Mathf.SmoothStep(0, 1, (Vector3.Dot(followerForward, direction) - .5f) / .4f);
            float speedFactor = Mathf.SmoothStep(0, 1, (speed - 10f) / 15f);
            return Mathf.Clamp01(along * along * across * vertical * alignment * speedFactor);
        }

        // Each independent leader contributes once; no recursive amplification.
        public static float Combine(float accumulated, float next)
        {
            return 1f - (1f - Mathf.Clamp01(accumulated)) * (1f - Mathf.Clamp01(next));
        }

        public static float Smooth(float current, float target, float step)
        {
            return Mathf.Lerp(current, target, 1f - Mathf.Exp(-Mathf.Max(0, step) / ResponseTime));
        }
    }
}
