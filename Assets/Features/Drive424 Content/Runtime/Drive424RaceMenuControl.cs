using System;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    // One request in flight; menu reads only while open. Mutations are never retried.
    public sealed class Drive424RaceMenuControl
    {
        [Serializable] sealed class Command { public uint id; public string action; public long startAt; public uint revision; }
        readonly Drive424PairAdmission admission;
        readonly byte[] ticket, key;
        readonly Action<byte[]> send;
        readonly Func<bool> permitted;
        readonly Func<double> clock;
        uint sequence, pending;
        double requestedAt, receivedAt = double.NegativeInfinity, nextRead;
        bool admin, changing;
        long serverTime;
        public long[] Starts { get; private set; } = Array.Empty<long>();
        public uint Revision { get; private set; }
        public long ExpiresAt { get; private set; }
        public int Result { get; private set; }
        public string Action { get; private set; }
        public long ActionStart { get; private set; }
        public bool Busy => pending != 0;
        public bool Changing => Busy && changing;
        public bool Fresh => permitted() && clock() - receivedAt < 30 && Now < ExpiresAt;
        public bool Admin => Fresh && admin;
        public long Now => serverTime + (long)((clock() - receivedAt) * 1000);

        public Drive424RaceMenuControl(Drive424PairAdmission admission, byte[] ticket, byte[] key,
            Action<byte[]> send, Func<bool> permitted, Func<double> clock = null)
        {
            this.admission = admission; this.ticket = ticket; this.key = key;
            this.send = send; this.permitted = permitted; this.clock = clock ?? (() => Drive424PairClient.Now);
        }
        public void Open() { nextRead = 0; Tick(true); }
        public void Tick(bool visible)
        {
            double now = clock();
            if (pending != 0 && now - requestedAt >= 12) { pending = 0; Result = 8; }
            if (visible && !Busy && now >= nextRead && permitted() && admission.Valid) Read();
        }
        void Read()
        {
            if (!Begin()) return;
            changing = false;
            Send("{\"id\":" + pending + ",\"action\":\"list\"}");
        }
        bool Begin()
        {
            if (Busy || !permitted() || !admission.Valid || sequence == uint.MaxValue) return false;
            pending = ++sequence; requestedAt = clock(); nextRead = requestedAt + 15; return true;
        }
        public bool Change(long startAt, bool remove)
        {
            if (!Admin || Busy || startAt % 300000 != 0 || (remove ? Array.IndexOf(Starts, startAt) < 0 || startAt <= Now
                : startAt < Now + 90000 || startAt + 3000 >= ExpiresAt || Starts.Length >= 96 || Array.IndexOf(Starts, startAt) >= 0)) return false;
            if (!Begin()) return false;
            changing = true;
            Action = remove ? "remove" : "add"; ActionStart = startAt; Result = 0;
            Send(JsonUtility.ToJson(new Command { id = pending, action = Action, startAt = startAt, revision = Revision }));
            return true;
        }
        void Send(string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json), bytes = new byte[8 + ticket.Length + body.Length + Drive424PairProtocol.Mac];
            bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 15; bytes[5] = (byte)admission.slot;
            BitConverter.GetBytes((ushort)ticket.Length).CopyTo(bytes, 6);
            ticket.CopyTo(bytes, 8); body.CopyTo(bytes, 8 + ticket.Length); Drive424PairProtocol.Sign(bytes, key); send(bytes);
        }
        public bool Observe(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 64 || bytes.Length > 832 || bytes[0] != 68 || bytes[1] != 52
                || bytes[2] != 83 || bytes[3] != 49 || bytes[4] != 16 || !permitted()
                || !Drive424PairProtocol.Verify(bytes, key) || pending == 0 || BitConverter.ToUInt32(bytes, 5) != pending
                || clock() - requestedAt >= 12 || bytes[29] > 1 || bytes[30] > 8 || bytes[31] > 96
                || bytes.Length != 64 + bytes[31] * 8) return false;
            double time = BitConverter.ToDouble(bytes, 9), expiry = BitConverter.ToDouble(bytes, 17);
            uint revision = BitConverter.ToUInt32(bytes, 25);
            if (double.IsNaN(time) || double.IsInfinity(time) || time <= 0 || time != Math.Floor(time)
                || expiry <= time || expiry > time + 28800000 || expiry != Math.Floor(expiry) || revision < Revision) return false;
            var starts = new long[bytes[31]];
            for (int i = 0; i < starts.Length; i++) {
                double value = BitConverter.ToDouble(bytes, 32 + i * 8);
                if (double.IsNaN(value) || value <= 0 || value >= expiry || value % 300000 != 0 || i > 0 && value <= starts[i - 1]) return false;
                starts[i] = (long)value;
            }
            serverTime = (long)time; ExpiresAt = (long)expiry; receivedAt = (requestedAt + clock()) / 2;
            admin = bytes[29] == 1; Revision = revision; Starts = starts; pending = 0;
            if (bytes[30] != 0) Result = bytes[30];
            return true;
        }
    }
}
