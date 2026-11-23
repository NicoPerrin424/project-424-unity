using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Four received poses estimate velocity at the latest pose, never a delayed
    // playback position. Used by the shared clone predictor at every detail level.
    public sealed class Drive424PlanarPrediction
    {
        const int Capacity = 4;
        const float MaximumSideCorrection = 3, PoseWeight = .75f;
        readonly Drive424PairProtocol.State[] poses = new Drive424PairProtocol.State[Capacity];
        int count, next;
        uint epoch, sequence;
        bool fitted;
        Vector2 velocity;
        float longitudinalAcceleration, yawRate;
        public void Reset() { count = next = 0; fitted = false; }
        public void Push(Drive424PairProtocol.State latest, uint referenceEpoch)
        {
            if (count > 0 && epoch != referenceEpoch) Reset();
            if (count == 0 || sequence != latest.sequence) Observe(latest, referenceEpoch);
        }
        public bool TryPredict(Drive424PairProtocol.State latest, uint referenceEpoch, float seconds,
            Drive424TrackingTarget original, Vector3 originalAcceleration,
            out Drive424TrackingTarget result, out Vector3 acceleration)
        {
            result = original; acceleration = originalAcceleration;
            if (!Finite(latest.position) || !Finite(latest.velocity) || !Finite(latest.angularVelocity)
                || double.IsNaN(latest.sourceTime) || double.IsInfinity(latest.sourceTime)
                || !Finite(seconds) || seconds < 0 || Drive424MotionInterval.WallSeconds(seconds, latest.simulationRate) > .3 + 1e-7) { Reset(); return false; }
            if (count > 0 && epoch != referenceEpoch) Reset();
            if (count == 0 || sequence != latest.sequence) Observe(latest, referenceEpoch);
            if (!fitted) return false;
            float speed = velocity.magnitude;
            if (speed < 1) return false;
            Vector2 forward = velocity / speed, right = new Vector2(forward.y, -forward.x);
            float duration = seconds;
            if (longitudinalAcceleration < 0) duration = Mathf.Min(duration, speed / -longitudinalAcceleration);
            double q = yawRate * duration, q2 = q * q;
            double cosine, sine, accelCosine, accelSine;
            if (Math.Abs(q) < .01) {
                // Stable straight-line limit: avoid subtracting nearly equal cosines.
                cosine = duration * (1 - q2 / 6 + q2 * q2 / 120);
                sine = duration * (q / 2 - q * q2 / 24 + q * q2 * q2 / 720);
                accelCosine = duration * duration * (.5 - q2 / 8 + q2 * q2 / 144);
                accelSine = duration * duration * (q / 3 - q * q2 / 30 + q * q2 * q2 / 840);
            } else {
                double sin = Math.Sin(q), cos = Math.Cos(q), w = yawRate;
                cosine = sin / w; sine = (1 - cos) / w;
                accelCosine = duration * sin / w + (cos - 1) / (w * w);
                accelSine = -duration * cos / w + sin / (w * w);
            }
            Vector2 displacement = forward * (float)(speed * cosine + longitudinalAcceleration * accelCosine)
                + right * (float)(speed * sine + longitudinalAcceleration * accelSine);
            Vector2 direction = forward * (float)Math.Cos(q) + right * (float)Math.Sin(q);
            float futureSpeed = Mathf.Clamp(speed + longitudinalAcceleration * seconds, 0, 150);
            Vector2 futureVelocity = direction * futureSpeed;
            Vector2 futureAcceleration = seconds > duration ? Vector2.zero : direction * longitudinalAcceleration
                + new Vector2(direction.y, -direction.x) * (futureSpeed * yawRate);
            result.position.x = latest.position.x + displacement.x;
            result.position.z = latest.position.z + displacement.y;
            result.velocity.x = futureVelocity.x; result.velocity.z = futureVelocity.y;
            acceleration.x = futureAcceleration.x; acceleration.z = futureAcceleration.y;
            return true;
        }
        void Observe(Drive424PairProtocol.State latest, uint referenceEpoch)
        {
            if (count > 0) {
                var previous = poses[(next - 1 + Capacity) % Capacity];
                double dt = latest.sourceTime - previous.sourceTime;
                if (!Drive424MotionInterval.Usable(dt, latest.simulationRate) || Vector3.Distance(previous.position + previous.velocity * (float)dt,
                    latest.position) > .5f + 50 * dt * dt) Reset();
            }
            epoch = referenceEpoch; sequence = latest.sequence; fitted = false;
            poses[next] = latest; next = (next + 1) % Capacity; count = Math.Min(count + 1, Capacity);
            if (count < Capacity) return;
            var prior = poses[(next - 2 + Capacity) % Capacity];
            double span = latest.sourceTime - poses[next].sourceTime;
            // Each of the three retained intervals has already passed the wall-time
            // gap limit. Their simulation-time span scales with playback speed.
            if (span <= 0) return;
            double s2 = 0, s3 = 0, s4 = 0, rx1 = 0, rx2 = 0, rz1 = 0, rz2 = 0;
            for (int i = 0; i < Capacity - 1; i++) {
                var pose = poses[(next + i) % Capacity];
                double t = (pose.sourceTime - latest.sourceTime) / span, t2 = .5 * t * t;
                double dx = pose.position.x - latest.position.x, dz = pose.position.z - latest.position.z;
                s2 += t * t; s3 += t * t2; s4 += t2 * t2;
                rx1 += t * dx; rx2 += t2 * dx; rz1 += t * dz; rz2 += t2 * dz;
            }
            double determinant = s2 * s4 - s3 * s3;
            if (determinant < .000001) return;
            var trend = new Vector2((float)((rx1 * s4 - rx2 * s3) / determinant / span),
                (float)((rz1 * s4 - rz2 * s3) / determinant / span));
            var measured = new Vector2(latest.velocity.x, latest.velocity.z);
            float speed = measured.magnitude;
            if (speed < 1 || speed > 150 || Mathf.Abs(latest.angularVelocity.y) > 4) return;
            var side = new Vector2(measured.y, -measured.x) / speed;
            float correction = Mathf.Clamp(Vector2.Dot(trend - measured, side), -MaximumSideCorrection, MaximumSideCorrection);
            velocity = measured + side * (PoseWeight * correction);
            float previousSpeed = new Vector2(prior.velocity.x, prior.velocity.z).magnitude;
            longitudinalAcceleration = Mathf.Clamp((speed - previousSpeed) / (float)(latest.sourceTime - prior.sourceTime), -100, 100);
            yawRate = latest.angularVelocity.y;
            fitted = true;
        }
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
