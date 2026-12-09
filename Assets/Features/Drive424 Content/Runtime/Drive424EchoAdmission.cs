using System;
using System.IO;
using System.Net;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424EchoAdmission
    {
        public int version, port;
        public string accountUid, trackId, host, ticket, key;
        public long expiresAt, serverTime;
        Drive424ServerClock clock;
        public long Now => (clock ?? (clock = new Drive424ServerClock(serverTime))).Now;
        public bool Valid => expiresAt > Now;
        public static Drive424EchoAdmission Parse(byte[] bytes, string owner, string track)
        {
            if (bytes == null || bytes.Length > 4096) throw new InvalidDataException("Invalid clone test admission.");
            var data = JsonUtility.FromJson<Drive424EchoAdmission>(System.Text.Encoding.UTF8.GetString(bytes));
            IPAddress address;
            if (data == null || data.version != 1 || string.IsNullOrEmpty(owner) || data.accountUid != owner || data.trackId != track
                || data.port != 42486 || !IPAddress.TryParse(data.host, out address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
                || !data.Valid || data.expiresAt > data.Now + 600000
                || Convert.FromBase64String(data.key ?? "").Length != 32 || Convert.FromBase64String(data.ticket ?? "").Length > 768
                || Convert.FromBase64String(data.ticket).Length < 40) throw new InvalidDataException("Invalid clone test admission.");
            return data;
        }
    }
}
