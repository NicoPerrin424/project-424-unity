using System;

namespace Perrinn.Drive424
{
    // Transport receipts never grant permission. All deadlines remain bounded by
    // the signed admission and are projected conservatively onto monotonic time.
    public sealed class Drive424SessionRecovery
    {
        readonly long expiresAt;
        readonly double driveUntil;
        double authorityUntil, recoveryUntil;
        bool confirmed;
        public bool Closed { get; private set; }
        public uint ReceiptSequence { get; private set; }

        public Drive424SessionRecovery(long expiresAt, long utcNow, double now)
        {
            this.expiresAt = expiresAt;
            driveUntil = now + Math.Max(0, (expiresAt - utcNow) / 1000d);
            recoveryUntil = Math.Min(driveUntil, now + 180);
        }

        public bool Authorized(double now) => !Closed && now < authorityUntil && now < driveUntil;
        public bool Alive(double now) => !Closed && now < recoveryUntil && now < driveUntil;
        public string Phase(double now) => !Alive(now) ? "disconnected"
            : Authorized(now) ? "active" : confirmed ? "reconnecting" : "joining";

        public bool Observe(byte[] bytes, byte[] key, uint sentSequence, double roundTrip, double now)
        {
            if (bytes == null || bytes.Length != 66 || bytes[0] != 68 || bytes[1] != 52
                || bytes[2] != 83 || bytes[3] != 49 || bytes[4] != 10 || bytes[33] > 2
                || !Drive424PairProtocol.Verify(bytes, key)) return false;
            uint sequence = BitConverter.ToUInt32(bytes, 5);
            double serverNow = BitConverter.ToDouble(bytes, 9), validUntil = BitConverter.ToDouble(bytes, 17);
            double deadline = BitConverter.ToDouble(bytes, 25);
            if (sequence <= ReceiptSequence || sequence > sentSequence || !Finite(roundTrip) || roundTrip < 0 || roundTrip > 180
                || !Finite(serverNow) || serverNow <= 0 || !Finite(validUntil) || !Finite(deadline)
                || deadline <= 0 || deadline > expiresAt || deadline > serverNow + 180000
                || (bytes[33] == 0 ? validUntil <= serverNow || validUntil > serverNow + 10000 || validUntil > deadline : validUntil != 0))
                return false;
            ReceiptSequence = sequence;
            Closed = bytes[33] == 2;
            authorityUntil = validUntil == 0 ? now : Math.Min(driveUntil, now + Math.Max(0, (validUntil - serverNow) / 1000 - roundTrip));
            recoveryUntil = Math.Min(driveUntil, now + Math.Max(0, (deadline - serverNow) / 1000 - roundTrip));
            if (bytes[33] == 0) confirmed = true;
            return true;
        }

        public void LegacyReceipt(uint sequence, double roundTrip, double now)
        {
            if (sequence <= ReceiptSequence || !Finite(roundTrip) || roundTrip < 0 || roundTrip > 25) return;
            ReceiptSequence = sequence; confirmed = true;
            authorityUntil = Math.Min(driveUntil, now + Math.Max(0, 10 - roundTrip));
            recoveryUntil = Math.Min(driveUntil, now + Math.Max(0, 25 - roundTrip));
        }

        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
