using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Display-only continuation. Never supplies a physics target or collision confidence.
    public sealed class Drive424ClonePresentation
    {
        public const double FreshSeconds = .25, GraceSeconds = .25;
        public const double MaximumAge = FreshSeconds + GraceSeconds;
        Drive424PairClient peer;
        Drive424TrackingTarget last;
        uint epoch;
        public uint Sequence { get; private set; }
        double capturedAt, expiresAt;
        float rate;

        public struct Motion {
            public Drive424TrackingTarget Target;
            public uint Sequence;
            public bool Predicted, Coasting;
            public bool Available => Predicted || Coasting;
        }
        // Shared presentation authority for the HUD and clone, independent of clone existence.
        // This never supplies collision confidence or a physics target.
        public Motion Resolve(Drive424PairClient source, double now, float localDelay = 0, double simulationTime = double.NaN)
        {
            float delay=source.TrackingTimeAnchor.localRate>0
                ?localDelay*source.TrackingState.simulationRate/source.TrackingTimeAnchor.localRate:0;
            bool valid=Drive424PairTargetPrediction.TryPredict(source,Drive424PairClockMode.PhysicsStepTime,
                now,double.IsNaN(simulationTime)?Time.timeAsDouble:simulationTime,out var target,out float age,out _,out uint sequence,out var failure,delay);
            if(valid)Capture(source,target,now,age+delay);
            bool coast=!valid && TryContinue(source,now,failure,out target);
            return new Motion {Target=target,Sequence=coast?Sequence:sequence,Predicted=valid,Coasting=coast};
        }
        public void Capture(Drive424PairClient source, Drive424TrackingTarget target, double now, float age)
        {
            peer = source; last = target; epoch = source.ReferenceEpoch;
            Sequence = source.TrackingState.sequence;
            capturedAt = now; rate = source.TrackingState.simulationRate;
            double wallAge = Math.Max(now - source.TrackingReceivedAt, age / rate);
            expiresAt = now + Math.Max(0, MaximumAge - wallAge);
        }

        public bool TryContinue(Drive424PairClient source, double now, Drive424PairPredictionFailure failure,
            out Drive424TrackingTarget target)
        {
            target = default;
            if (source == null || source != peer || !source.Running || !source.HasSnapshot
                || source.ReferenceEpoch != epoch || Time.timeScale <= 0 || rate <= 0
                || source.TrackingState.simulationRate != rate
                || double.IsNaN(now) || double.IsInfinity(now) || now < capturedAt || now > expiresAt
                || (failure != Drive424PairPredictionFailure.AgeTooOld
                    && failure != Drive424PairPredictionFailure.NoFreshSnapshot
                    && failure != Drive424PairPredictionFailure.AcceptedReferenceStale)) return false;
            float seconds = (float)((now - capturedAt) * rate);
            float yaw = last.angularVelocity.y, angle = yaw * seconds;
            float along = seconds, across = 0;
            if (Mathf.Abs(yaw) > .0001f) {
                along = Mathf.Sin(angle) / yaw; across = (1 - Mathf.Cos(angle)) / yaw;
            }
            target = last;
            target.position += new Vector3(along * last.velocity.x + across * last.velocity.z,
                seconds * last.velocity.y, along * last.velocity.z - across * last.velocity.x);
            var turn = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.up);
            target.rotation = turn * last.rotation;
            target.velocity = turn * last.velocity;
            target.angularVelocity = Vector3.up * yaw;
            return true;
        }
    }
}
