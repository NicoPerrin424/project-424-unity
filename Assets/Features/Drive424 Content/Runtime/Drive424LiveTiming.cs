using System;
using System.Globalization;
using System.Text;

namespace Perrinn.Drive424
{
    // One cumulative, informational summary per driving lease; never an official lap result.
    public sealed class Drive424LiveTiming
    {
        public const int MaximumMilliseconds = 1800000, MaximumCompleted = 28800, MaximumLap = 57600;
        public const double SendInterval = 1.1; // Leave room for network jitter at the relay's one-second ceiling.
        uint sequence;
        int lap, completed;
        int? elapsed, last, best;
        bool valid, lastValid, stopped;
        double nextSend;

        public void Begin(bool fullLap)
        {
            if (stopped) return;
            if (lap == MaximumLap) { stopped = true; return; }
            lap++; elapsed = 0; valid = fullLap;
        }

        public void Observe(double milliseconds, bool lapValid)
        {
            if (stopped) return;
            if (!Duration(milliseconds, true, out int value)) { stopped = true; return; }
            if (elapsed.HasValue && value < elapsed.Value) Begin(false);
            elapsed = value; valid &= lapValid;
        }

        public void Unavailable()
        {
            if (elapsed.HasValue) Begin(false);
            elapsed = null;
        }

        public void Complete(double milliseconds, bool lapValid)
        {
            if (stopped) return;
            if (completed == MaximumCompleted || !Duration(milliseconds, false, out int value)) { stopped = true; return; }
            bool accepted = elapsed.HasValue && valid && lapValid;
            // Completion can precede the timer's begin event. Advance now so every sampled frame is coherent.
            Begin(false);
            if (stopped) return;
            completed++; last = value; lastValid = accepted;
            if (accepted) best = Math.Min(best ?? int.MaxValue, value);
            elapsed = null;
        }

        static bool Duration(double milliseconds, bool zero, out int value)
        {
            value = 0;
            if (double.IsNaN(milliseconds) || double.IsInfinity(milliseconds)
                || milliseconds < 0 || milliseconds > MaximumMilliseconds) return false;
            value = (int)Math.Round(milliseconds, MidpointRounding.AwayFromZero);
            return zero || value > 0;
        }

        public byte[] Packet(double now, int slot, byte[] ticket, byte[] key)
        {
            if (stopped || now < nextSend || double.IsNaN(now) || double.IsInfinity(now)) return null;
            if (sequence == uint.MaxValue) { stopped = true; return null; }
            if (slot < 0 || slot >= Drive424LiveConnection.Capacity || ticket == null || ticket.Length < 40
                || ticket.Length > 512 || key == null || key.Length != 32) throw new ArgumentException("Invalid timing authority.");
            nextSend = now + SendInterval;
            string json = "{\"version\":1,\"seq\":" + (++sequence).ToString(CultureInfo.InvariantCulture)
                + ",\"lap\":" + lap.ToString(CultureInfo.InvariantCulture)
                + ",\"completed\":" + completed.ToString(CultureInfo.InvariantCulture)
                + ",\"elapsedMs\":" + Number(elapsed) + ",\"valid\":" + (elapsed.HasValue ? Boolean(valid) : "null")
                + ",\"lastMs\":" + Number(last) + ",\"lastValid\":" + (last.HasValue ? Boolean(lastValid) : "null")
                + ",\"bestMs\":" + Number(best) + "}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            if (body.Length > 384) { stopped = true; return null; }
            var bytes = new byte[8 + ticket.Length + body.Length + Drive424PairProtocol.Mac];
            bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 7; bytes[5] = (byte)slot;
            bytes[6] = (byte)ticket.Length; bytes[7] = (byte)(ticket.Length >> 8);
            ticket.CopyTo(bytes, 8); body.CopyTo(bytes, 8 + ticket.Length);
            Drive424PairProtocol.Sign(bytes, key);
            return bytes;
        }

        static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "null";
        static string Boolean(bool value) => value ? "true" : "false";
    }
}
