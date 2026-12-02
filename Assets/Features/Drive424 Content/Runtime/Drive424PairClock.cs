using System;

namespace Perrinn.Drive424
{
    // Four timestamps over the existing 20 Hz traffic; no probes or wall-clock dependency.
    public sealed class Drive424PairClock
    {
        struct Pending { public uint sequence; public double sent; }
        struct Sample { public double offset, rtt, received; }
        readonly Pending[] pending = new Pending[128];
        readonly Sample[] samples = new Sample[32];
        int nextSample, count;
        uint acknowledged;
        bool offsetInitialized;
        double lastAdjustment;
        public const double AcquisitionSeconds = .5;
        public const double MaximumOffsetSlew = .002, OffsetSmoothingSeconds = 1;
        public double RawOffset { get; private set; }
        public double RoundTrip { get; private set; }
        public double Offset { get; private set; } // Remote monotonic seconds minus local.
        public bool Ready { get; private set; }
        public void Record(uint sequence, double sent) { pending[sequence % 128] = new Pending { sequence = sequence, sent = sent }; }
        public bool Observe(Drive424PairProtocol.State state, double received)
        {
            if (!state.timed || state.ackSequence == 0 || state.ackSequence <= acknowledged) return false;
            var request = pending[state.ackSequence % 128];
            if (request.sequence != state.ackSequence || received < request.sent || received - request.sent > 1) return false;
            double dwell = state.sentAt - state.ackReceivedAt;
            double rtt = received - request.sent - dwell;
            if (dwell < 0 || dwell > 1 || rtt < -.000001 || rtt > .3) return false;
            acknowledged = state.ackSequence;
            samples[nextSample] = new Sample { offset = ((state.ackReceivedAt - request.sent) + (state.sentAt - received)) * .5,
                rtt = Math.Max(0, rtt), received = received };
            nextSample = (nextSample + 1) % samples.Length; count = Math.Min(count + 1, samples.Length);
            Select(received); return true;
        }
        void Select(double now)
        {
            double minimum = double.PositiveInfinity, selectedOffset = 0, selectedRtt = 0, oldest = now; int valid = 0;
            for (int i = 0; i < count; i++) {
                var sample = samples[i];
                if (now - sample.received < 0 || now - sample.received > 2) continue;
                valid++; oldest = Math.Min(oldest, sample.received);
                if (sample.rtt < minimum) { minimum = sample.rtt; selectedOffset = sample.offset; selectedRtt = sample.rtt; }
            }
            // Acquire over existing traffic before exposing an offset; startup queueing must
            // not become a visible error that the steady-state slew takes seconds to remove.
            Ready = valid >= 3 && (offsetInitialized || now - oldest >= AcquisitionSeconds - 1e-9);
            if (valid > 0) { RawOffset = selectedOffset; RoundTrip = selectedRtt; }
            if (!Ready) { offsetInitialized = false; lastAdjustment = now; return; }
            if (!offsetInitialized) { Offset = RawOffset; offsetInitialized = true; lastAdjustment = now; return; }
            double elapsed = Math.Max(0, Math.Min(.1, now - lastAdjustment));
            lastAdjustment = Math.Max(lastAdjustment, now);
            double adjustment = (RawOffset - Offset) * (1 - Math.Exp(-elapsed / OffsetSmoothingSeconds));
            double limit = MaximumOffsetSlew * elapsed;
            Offset += Math.Max(-limit, Math.Min(limit, adjustment));
        }
        public bool TryAge(Drive424PairProtocol.State state, double now, out float seconds)
            => TryAge(state, now, out seconds, out _);
        public bool TryAge(Drive424PairProtocol.State state, double now, out float seconds, out Drive424PairPredictionFailure failure)
        {
            Select(now); seconds = 0; failure = Drive424PairPredictionFailure.None;
            if (!Ready) { failure = Drive424PairPredictionFailure.ClockNotReady; return false; }
            if (!state.timed) { failure = Drive424PairPredictionFailure.LegacySnapshot; return false; }
            double age = now - (state.sentAt - Offset) + state.poseAge;
            if (double.IsNaN(age) || double.IsInfinity(age)) failure = Drive424PairPredictionFailure.AgeNonFinite;
            else if (age < -.002) failure = Drive424PairPredictionFailure.AgeNegative;
            else if (age > Drive424PairPredictionTime.MaximumAgeSeconds) failure = Drive424PairPredictionFailure.AgeTooOld;
            if (failure != Drive424PairPredictionFailure.None) return false;
            seconds = (float)(Math.Max(0, age) * state.simulationRate); return true;
        }
        public void Reset()
        {
            Array.Clear(pending, 0, pending.Length); Array.Clear(samples, 0, samples.Length);
            nextSample = count = 0; acknowledged = 0; Ready = offsetInitialized = false; Offset = RawOffset = RoundTrip = lastAdjustment = 0;
        }
    }
}
