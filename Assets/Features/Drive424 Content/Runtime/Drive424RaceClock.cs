using System;

namespace Perrinn.Drive424
{
    // Server UTC mapped to a local monotonic clock using an authenticated echoed send.
    public sealed class Drive424RaceClock
    {
        readonly double[] offsets = new double[8], delays = new double[8];
        int samples;
        uint sequence, revision;
        double offset, receivedAt, authorityUntil;
        public double StartAt { get; private set; }
        public int Rank { get; private set; }
        public bool Ready => samples >= 3;
        public double Utc(double now) => now * 1000 + offset;
        public bool Fresh(double now) => Ready && now >= receivedAt && now - receivedAt <= 2.5 && Utc(now) < authorityUntil;
        public bool Observe(byte[] bytes, byte[] key, double sent, double received)
        {
            if (bytes == null || bytes.Length != 78 || bytes[0] != 68 || bytes[1] != 52 || bytes[2] != 83
                || bytes[3] != 49 || bytes[4] != 6 || !Drive424PairProtocol.Verify(bytes, key)) return false;
            uint ack = BitConverter.ToUInt32(bytes, 5), version = BitConverter.ToUInt32(bytes, 9);
            double server = BitConverter.ToDouble(bytes, 13), echo = BitConverter.ToDouble(bytes, 21);
            double start = BitConverter.ToDouble(bytes, 29), until = BitConverter.ToDouble(bytes, 38);
            int rank = bytes[37];
            if (ack <= sequence || version < revision || sent <= 0 || echo != sent || received < sent || received - sent > .5
                || !Finite(server) || !Finite(start) || !Finite(until) || server < 0 || start < 0 || start % 300000 != 0
                || (start != 0 && (start < server - 5000 || start > server + Drive424PairAdmission.Lifetime))
                || until <= server || until > server + 10000 || rank > Drive424LiveConnection.Capacity || (rank > 0 && start == 0)) return false;
            int index = samples % offsets.Length;
            offsets[index] = server - (sent + received) * 500; delays[index] = received - sent;
            samples++;
            double best = double.PositiveInfinity;
            for (int i = 0; i < Math.Min(samples, offsets.Length); i++)
                if (delays[i] < best) { best = delays[i]; offset = offsets[i]; }
            sequence = ack; revision = version; receivedAt = received; authorityUntil = until;
            StartAt = start; Rank = rank;
            return true;
        }
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
