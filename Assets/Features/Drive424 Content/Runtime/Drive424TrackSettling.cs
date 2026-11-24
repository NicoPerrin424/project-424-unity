using System.Collections;
using UnityEngine;

namespace Perrinn.Drive424
{
    // A bounded stationary placement check, using the car's existing contact data.
    public sealed class Drive424TrackSettling
    {
        public const float MaximumSeconds = 2f;
        const float StableSeconds = .1f;
        float elapsed, stableFor;
        public bool Settled => stableFor >= StableSeconds;
        public bool Complete => Settled || elapsed >= MaximumSeconds;
        public void Step(Perrinn424CarController car, float seconds)
        {
            if (Complete) return;
            elapsed += Mathf.Max(0, seconds);
            bool stable = car && car.wheelState != null && car.wheelState.Length == 4;
            float load = 0;
            if (stable) foreach (var wheel in car.wheelState) {
                stable &= wheel.grounded && wheel.suspensionState.verticalTireLoad > 0;
                load += wheel.suspensionState.verticalTireLoad;
            }
            var body = car ? car.GetComponent<Rigidbody>() : null;
            float weight = body ? body.mass * Physics.gravity.magnitude : 0;
            stable &= body && Mathf.Abs(body.velocity.y) < .1f && body.angularVelocity.sqrMagnitude < .04f
                && weight > 0 && load > weight * .5f && load < weight * 1.5f;
            stableFor = stable ? stableFor + Mathf.Max(0, seconds) : 0;
        }
        public static IEnumerator Wait(Perrinn424CarController car)
        {
            var settling = new Drive424TrackSettling();
            double deadline = Drive424PairClient.Now + MaximumSeconds;
            double previous = Time.fixedTimeAsDouble;
            while (car && !settling.Complete && Drive424PairClient.Now < deadline) {
                yield return null;
                double now = Time.fixedTimeAsDouble;
                if (now > previous) settling.Step(car, (float)(now - previous));
                previous = now;
            }
        }
    }
}
