using System;
namespace Perrinn.Drive424
{
    public enum Drive424PairClockMode { NetworkTime, PhysicsStepTime }
    public enum Drive424PairPredictionFailure {
        None, NoFreshSnapshot, NoBody, NoVelocity, AcceptedReferenceStale, ClockNotReady, LegacySnapshot,
        AgeNonFinite, AgeNegative, AgeTooOld, PhysicsAnchorUnavailable, PhysicsTimeRewound, CachedTargetExpired, ControllerReset
    }
    public struct Drive424PairTimeAnchor
    {
        public bool valid;
        public Drive424PairPredictionFailure failure;
        public uint sequence;
        public double fixedTime, wallAge;
        public float localRate;
    }
    public static class Drive424PairPredictionTime
    {
        public const double MaximumAgeSeconds = .25;
        public static Drive424PairTimeAnchor Capture(Drive424PairClock clock, Drive424PairProtocol.State state,
            double now, double fixedTime, float localRate)
        {
            bool valid = clock.TryAge(state, now, out float seconds, out var failure);
            return new Drive424PairTimeAnchor { valid = valid, failure = failure, sequence = state.sequence, fixedTime = fixedTime,
                wallAge = state.simulationRate > 0 ? seconds / state.simulationRate : 0, localRate = localRate };
        }
        public static bool TryAge(Drive424PairClockMode mode, Drive424PairClock clock, Drive424PairProtocol.State state,
            double now, double fixedTime, Drive424PairTimeAnchor anchor, out float seconds)
            => TryAge(mode, clock, state, now, fixedTime, anchor, out seconds, out _);
        public static bool TryAge(Drive424PairClockMode mode, Drive424PairClock clock, Drive424PairProtocol.State state,
            double now, double fixedTime, Drive424PairTimeAnchor anchor, out float seconds, out Drive424PairPredictionFailure failure)
        {
            seconds = 0; failure = Drive424PairPredictionFailure.None;
            if (mode == Drive424PairClockMode.NetworkTime) return clock.TryAge(state, now, out seconds, out failure);
            if (mode != Drive424PairClockMode.PhysicsStepTime || !anchor.valid || anchor.sequence != state.sequence
                || anchor.localRate <= 0 || state.simulationRate <= 0) {
                failure = anchor.failure != Drive424PairPredictionFailure.None ? anchor.failure : Drive424PairPredictionFailure.PhysicsAnchorUnavailable; return false;
            }
            if (fixedTime < anchor.fixedTime) { failure = Drive424PairPredictionFailure.PhysicsTimeRewound; return false; }
            double age = anchor.wallAge + (fixedTime - anchor.fixedTime) / anchor.localRate;
            if (double.IsNaN(age) || double.IsInfinity(age)) failure = Drive424PairPredictionFailure.AgeNonFinite;
            else if (age < -.002) failure = Drive424PairPredictionFailure.AgeNegative;
            else if (age > MaximumAgeSeconds) failure = Drive424PairPredictionFailure.AgeTooOld;
            if (failure != Drive424PairPredictionFailure.None) return false;
            seconds = (float)(Math.Max(0, age) * state.simulationRate); return true;
        }
    }
}
