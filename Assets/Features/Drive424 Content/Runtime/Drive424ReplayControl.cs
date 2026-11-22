using System;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Explicit menu actions over the existing authenticated session socket. No polling/retries.
    public sealed class Drive424ReplayControl
    {
        [Serializable] sealed class Reply { public uint id; public bool admin; public int available, count; public string code; }
        [Serializable] sealed class Command { public uint id; public int count; public string competitionId; }
        readonly Drive424PairAdmission admission;
        readonly byte[] ticket, key;
        readonly Action<byte[]> send;
        readonly Func<bool> permitted;
        bool admin;
        uint sequence, pending;
        double requestedAt, receivedAt = double.NegativeInfinity;
        bool checking;
        string message;
        public bool Admin => admin && permitted();
        public int Available { get; private set; }
        public int Count { get; private set; }
        public bool Busy => (checking || pending != 0) && Drive424PairClient.Now - requestedAt < 12;
        public bool Fresh => permitted() && Drive424PairClient.Now - receivedAt < 30;
        public string Status => Busy ? "Checking…" : (checking || pending != 0) ? "Unconfirmed · Refresh" : message;

        public Drive424ReplayControl(Drive424PairAdmission value, byte[] ticket, byte[] key, Action<byte[]> send, Func<bool> permitted = null)
        {
            admission = value; this.ticket = ticket; this.key = key; this.send = send;
            this.permitted = permitted ?? (() => true);
        }

        public void Refresh()
        {
            if (Busy || !permitted() || !admission.Valid) return;
            checking = true; pending = 0; requestedAt = Drive424PairClient.Now;
            Send("{\"id\":0}");
        }

        public void Request(int count, string competitionId)
        {
            if (Busy || !Admin || !Fresh || !admission.Valid || count < 0 || count > Math.Min(9, Available)
                || (count > 0 && string.IsNullOrEmpty(competitionId))) return;
            pending = ++sequence; checking = false; requestedAt = Drive424PairClient.Now;
            Send(JsonUtility.ToJson(new Command { id = pending, count = count, competitionId = count == 0 ? "" : competitionId }));
        }

        void Send(string json)
        {
            var body = Encoding.UTF8.GetBytes(json);
            var packet = new byte[8 + ticket.Length + body.Length + Drive424PairProtocol.Mac];
            packet[0] = 68; packet[1] = 52; packet[2] = 83; packet[3] = 49; packet[4] = 8;
            packet[5] = (byte)admission.slot;
            BitConverter.GetBytes((ushort)ticket.Length).CopyTo(packet, 6);
            ticket.CopyTo(packet, 8); body.CopyTo(packet, 8 + ticket.Length);
            Drive424PairProtocol.Sign(packet, key); send(packet);
        }

        public bool Observe(byte[] bytes)
        {
            if (bytes.Length < 7 + Drive424PairProtocol.Mac || bytes.Length > 512 || bytes[4] != 9
                || bytes[0] != 68 || bytes[1] != 52 || bytes[2] != 83 || bytes[3] != 49
                || !Drive424PairProtocol.Verify(bytes, key)) return false;
            try {
                var value = JsonUtility.FromJson<Reply>(Encoding.UTF8.GetString(bytes, 5, bytes.Length - 5 - Drive424PairProtocol.Mac));
                if (value == null || value.available < 0 || value.available > 10 || value.count < 0 || value.count > 9
                    || (value.id == 0 ? !checking : value.id != pending)) return false;
                admin = value.admin; Available = value.available; Count = value.count;
                checking = false; pending = 0; receivedAt = Drive424PairClient.Now;
                switch (value.code) {
                    case "added": message = "Bots added"; break;
                    case "removed": message = "Bots removed"; break;
                    case "full": message = "Session full · Refresh"; break;
                    case "reference-unavailable": message = "Reference unavailable"; break;
                    case "denied": message = "Admin required"; break;
                    case "limit": message = "Session test limit reached"; break;
                    case "busy": message = "Request pending · Refresh"; break;
                    case "unconfirmed": message = "Unconfirmed · Refresh"; break;
                    default: message = value.admin ? null : "Admin required"; break;
                }
                return true;
            } catch (ArgumentException) { return false; }
        }
    }
}
