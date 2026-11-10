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
            double minimum = double.PositiveInfinity; int valid = 0;
            for (int i = 0; i < count; i++) {
                var sample = samples[i];
                if (now - sample.received < 0 || now - sample.received > 2) continue;
                valid++;
                if (sample.rtt < minimum) { minimum = sample.rtt; Offset = sample.offset; RoundTrip = sample.rtt; }
            }
            Ready = valid >= 3;
        }
        public bool TryAge(Drive424PairProtocol.State state, double now, out float seconds)
        {
            Select(now); seconds = 0;
            if (!Ready || !state.timed) return false;
            double age = now - (state.sentAt - Offset) + state.poseAge;
            // Clock/path uncertainty must never produce an unbounded or frozen prediction.
            if (double.IsNaN(age) || double.IsInfinity(age) || age < -.002 || age > .15) return false;
            seconds = (float)(Math.Max(0, age) * state.simulationRate); return true;
        }
        public void Reset()
        {
            Array.Clear(pending, 0, pending.Length); Array.Clear(samples, 0, samples.Length);
            nextSample = count = 0; acknowledged = 0; Ready = false; Offset = RoundTrip = 0;
        }
    }
}
