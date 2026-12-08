using System;

namespace Perrinn.Drive424
{
    // Each capability owns its sample. Network transit is charged conservatively;
    // no sample is persisted and no device calendar is an authority.
    public sealed class Drive424ServerClock
    {
        readonly long sample;
        readonly double received;
        readonly Func<double> elapsed;
        public bool Ready => sample > 0;
        public Drive424ServerClock(long serverTime, double? started = null, Func<double> elapsed = null)
        {
            this.elapsed = elapsed ?? (() => Drive424PairClient.Now);
            received = this.elapsed();
            double transit = started.HasValue ? received - started.Value : 0;
            if (serverTime > 0 && serverTime <= 8640000000000000 && transit >= 0 && transit <= 180)
                sample = checked(serverTime + (long)Math.Ceiling(transit * 1000));
        }
        public long Now => Ready && elapsed() >= received ? sample + (long)Math.Ceiling((elapsed() - received) * 1000) : long.MaxValue;
    }
}
