using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace Perrinn424.CameraSystem
{
    public struct DroneReferenceSample
    {
        public RecordedLap Lap;
        public float Time, Speed;
        public Vector3 Position;
    }

    // Camera-only sampling of an already-loaded reference. Otherwise use the
    // observed car path behind and a bounded turning prediction ahead.
    public sealed class DroneTrajectoryAim
    {
        readonly Vector3[] history = new Vector3[128];
        int count, newest;
        Vector3 position, forward;
        float speed, turnRate, sampleTime;

        public void Reset(Vector3 target, Vector3 direction)
        {
            position = target;
            forward = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
            count = 1; newest = 0; history[0] = target;
            speed = turnRate = sampleTime = 0f;
        }

        public void Observe(Vector3 target, Vector3 velocity, float dt)
        {
            position = target;
            if (dt <= 0f) return;
            var travel = Vector3.ProjectOnPlane(velocity, Vector3.up);
            speed = travel.magnitude;
            if (speed > 2f)
            {
                var next = travel.normalized;
                // Atan2 preserves tiny signed turns; acos-based angles quantize
                // near zero and can turn position noise into aim-rate pulses.
                float radians = Mathf.Atan2(Vector3.Dot(Vector3.up, Vector3.Cross(forward, next)),
                    Mathf.Clamp(Vector3.Dot(forward, next), -1f, 1f));
                float rate = Mathf.Clamp(radians / dt, -1.5f, 1.5f);
                turnRate = Mathf.Lerp(turnRate, rate, 1f - Mathf.Exp(-dt / .4f));
                forward = travel.normalized;
            }
            else turnRate = Mathf.Lerp(turnRate, 0f, 1f - Mathf.Exp(-dt / .4f));
            sampleTime += dt;
            if (sampleTime >= .1f && (target - history[newest]).sqrMagnitude >= .04f)
            {
                sampleTime = 0f; newest = (newest + 1) % history.Length;
                history[newest] = target; count = Mathf.Min(count + 1, history.Length);
            }
        }

        public Vector3 Point(float signedDistance, DroneReferenceSample reference)
        {
            if (TryReference(position, signedDistance, reference, out var recorded)) return recorded;
            if (signedDistance < 0f && count > 1)
            {
                float remaining = -signedDistance;
                var from = position;
                // At most 128 retained points; no scan of a recording or scene.
                for (int i = 0; i < count; i++)
                {
                    var to = history[(newest - i + history.Length) % history.Length];
                    float length = Vector3.Distance(from, to);
                    if (length >= remaining && length > .001f) return Vector3.Lerp(from, to, remaining / length);
                    remaining -= length; from = to;
                }
                return from;
            }
            float seconds = Mathf.Clamp(signedDistance / Mathf.Max(speed, 5f), -3f, 3f);
            float angle = turnRate * seconds;
            // Stable arc limits at zero turn: denominator clamping used to
            // shorten the look distance abruptly for very gentle steering.
            float square = angle * angle;
            float sinc = Mathf.Abs(angle) < .01f ? 1f - square / 6f + square * square / 120f : Mathf.Sin(angle) / angle;
            float cosc = Mathf.Abs(angle) < .01f ? angle * (.5f - square / 24f + square * square / 720f) : (1f - Mathf.Cos(angle)) / angle;
            var right = Vector3.Cross(Vector3.up, forward);
            return position + signedDistance * (forward * sinc + right * cosc);
        }

        public static bool TryReference(Vector3 target, float signedDistance, DroneReferenceSample reference, out Vector3 point)
        {
            point = default;
            var lap = reference.Lap;
            if (!lap || lap.samples == null || lap.Count < 2 || lap.Count > 180000
                || !Finite(reference.Time) || !Finite(reference.Speed) || !Finite(reference.Position.x)
                || !Finite(reference.Position.y) || !Finite(reference.Position.z) || !Finite(lap.lapTime) || lap.lapTime <= 0f
                || (reference.Position - target).sqrMagnitude > 144f) return false;
            float time = reference.Time + signedDistance / Mathf.Max(5f, reference.Speed);
            bool closed = (lap[0].position - lap[lap.Count - 1].position).sqrMagnitude < 400f;
            time = closed ? Mathf.Repeat(time, lap.lapTime) : Mathf.Clamp(time, 0f, lap.lapTime);
            int start;
            var times = lap.sampleTimes;
            if (times != null && times.Count == lap.Count)
            {
                int low = 0, high = lap.Count - 1;
                for (int step = 0; step < 18 && low < high; step++)
                {
                    int middle = (low + high + 1) / 2;
                    if (times[middle] <= time) low = middle; else high = middle - 1;
                }
                start = Mathf.Min(low, lap.Count - 2);
            }
            else
            {
                if (!Finite(lap.frequency) || lap.frequency <= 0f) return false;
                start = Mathf.Clamp(Mathf.FloorToInt(time * lap.frequency), 0, lap.Count - 2);
            }
            float a = lap.TimeAt(start, start + 1, 0f), b = lap.TimeAt(start, start + 1, 1f);
            if (!Finite(a) || !Finite(b) || b <= a || (lap[start + 1].position - lap[start].position).sqrMagnitude > 400f) return false;
            var sample = Vector3.Lerp(lap[start].position, lap[start + 1].position, Mathf.InverseLerp(a, b, time));
            if (!Finite(sample.x) || !Finite(sample.y) || !Finite(sample.z)
                || (sample - reference.Position).magnitude > Mathf.Abs(signedDistance) * 2f + 12f) return false;
            point = sample + target - reference.Position;
            return true;
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
