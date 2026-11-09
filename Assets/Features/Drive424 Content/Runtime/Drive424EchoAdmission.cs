using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424EchoAdmission
    {
        public int version, port;
        public string accountUid, trackId, host, ticket, key;
        public long expiresAt;
        public bool Valid => expiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public static Drive424EchoAdmission Read(string path, string expected, string owner, string track)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (string.IsNullOrEmpty(expected) || !File.Exists(path) || new FileInfo(path).Length > 4096) throw new InvalidDataException("Invalid ghost test admission.");
            var bytes = File.ReadAllBytes(path);
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() != expected) throw new InvalidDataException("Ghost test admission verification failed.");
            return Parse(bytes, owner, track);
        }
        public static Drive424EchoAdmission Parse(byte[] bytes, string owner, string track)
        {
            if (bytes == null || bytes.Length > 4096) throw new InvalidDataException("Invalid ghost test admission.");
            var data = JsonUtility.FromJson<Drive424EchoAdmission>(System.Text.Encoding.UTF8.GetString(bytes));
            IPAddress address;
            if (data == null || data.version != 1 || string.IsNullOrEmpty(owner) || data.accountUid != owner || data.trackId != track
                || data.port != 42486 || !IPAddress.TryParse(data.host, out address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
                || !data.Valid || data.expiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 600000
                || Convert.FromBase64String(data.key ?? "").Length != 32 || Convert.FromBase64String(data.ticket ?? "").Length > 768
                || Convert.FromBase64String(data.ticket).Length < 40) throw new InvalidDataException("Invalid ghost test admission.");
            return data;
        }
    }
}
