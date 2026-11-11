using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

namespace Perrinn.Drive424
{
    public sealed class Drive424TimingCapture : MonoBehaviour
    {
        const int MaximumSeconds = 300;
        const int MaximumSnapshots = MaximumSeconds * 20;
        const long GrantLifetimeMs = 600000;
        [Serializable] sealed class PublicKey { public string modulus, exponent; }
        struct Snapshot { public uint sequence; public double sentAt; }

        Drive424PairRuntime pairSession;
        Drive424LiveRuntime liveSession;
        Drive424PairClient pairClient;
        Drive424LiveConnection liveClient;
        int slot;
        long grantDeadline;
        double captureDeadline;
        Snapshot[] snapshots;
        int count;
        Task<string> saving;
        string savedPath;
        bool used, failed;

        internal static long WindowsDeadline(Drive424PairAdmission admission)
        {
            if (Application.isBatchMode || string.IsNullOrEmpty(admission.timingCaptureGrant)) return 0;
            var key = Resources.Load<TextAsset>("Drive424TimingCapturePublicKey");
            return key == null ? 0 : VerifyGrant(admission, key.text, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        public static long VerifyGrant(Drive424PairAdmission admission, string publicKey, long now)
        {
            var grant = admission?.timingCaptureGrant;
            if (grant == null || grant.Length != 358 || grant[13] != '.'
                || !long.TryParse(grant.Substring(0, 13), NumberStyles.None, CultureInfo.InvariantCulture, out long deadline)
                || deadline <= now || deadline > now + GrantLifetimeMs + 5000 || deadline > admission.expiresAt
                || !Regex.IsMatch(admission.accountUid ?? "", @"\A[A-Za-z0-9_-]{1,128}\z")) return 0;

            try {
                var key = JsonUtility.FromJson<PublicKey>(publicKey);
                if (key?.modulus == null || key.exponent != "AQAB") return 0;
                byte[] modulus = Convert.FromBase64String(key.modulus);
                byte[] signature = Convert.FromBase64String(grant.Substring(14));
                if (modulus.Length != 256 || modulus[0] < 128 || signature.Length != 256) return 0;
                string purpose = admission.LiveSession ? "drive424-live-windows-timing-v1" : "drive424-windows-timing-v1";
                string binding = admission.LiveSession ? admission.leaseId + "\n" + admission.ticket : admission.ticket;
                byte[] message = Encoding.UTF8.GetBytes(string.Join("\n", purpose,
                    admission.accountUid, admission.sessionId, admission.trackId, admission.slot.ToString(CultureInfo.InvariantCulture),
                    admission.expiresAt.ToString(CultureInfo.InvariantCulture), deadline.ToString(CultureInfo.InvariantCulture),
                    binding));
                using (var rsa = RSA.Create()) {
                    rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = new byte[] { 1, 0, 1 } });
                    return rsa.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) ? deadline : 0;
                }
            } catch (ArgumentException) { return 0; }
              catch (FormatException) { return 0; }
              catch (CryptographicException) { return 0; }
        }

        internal void Configure(Drive424PairRuntime runtime, long deadline)
        {
            pairSession = runtime;
            pairClient = runtime.Client;
            slot = runtime.Slot;
            grantDeadline = deadline;
        }
        internal void Configure(Drive424LiveRuntime runtime, int senderSlot, long deadline)
        {
            liveSession = runtime;
            liveClient = runtime.Connection;
            slot = senderSlot;
            grantDeadline = deadline;
        }
        bool Running => (pairSession != null && pairSession.Running) || (liveSession != null && liveSession.Running);
        bool CanStart => !used && Running
            && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < grantDeadline;

        void StartCapture()
        {
            if (!CanStart) return;
            used = true;
            count = 0;
            snapshots = new Snapshot[MaximumSnapshots];
            captureDeadline = Drive424PairClient.Now + MaximumSeconds;
            if (liveClient != null) liveClient.SnapshotSent += Record;
            else pairClient.SnapshotSent += Record;
        }
        void Record(uint sequence, double sentAt)
        {
            if (sentAt >= captureDeadline) { SaveCapture(); return; }
            snapshots[count++] = new Snapshot { sequence = sequence, sentAt = sentAt };
            if (count == snapshots.Length) SaveCapture();
        }
        void Update()
        {
            if (snapshots != null && (!Running || Drive424PairClient.Now >= captureDeadline))
                SaveCapture();
            if (saving == null || !saving.IsCompleted) return;
            savedPath = saving.GetAwaiter().GetResult();
            failed = string.IsNullOrEmpty(savedPath);
            saving = null;
        }
        void SaveCapture()
        {
            if (snapshots == null) return;
            if (liveClient != null) liveClient.SnapshotSent -= Record;
            else pairClient.SnapshotSent -= Record;
            var batch = snapshots;
            snapshots = null;
            int length = count;
            string directory = Path.Combine(Application.persistentDataPath, "Drive424Timing");
            string protocol = liveClient != null ? "D4S1" : "D4P1";
            int senderSlot = slot;
            saving = Task.Run(() => WriteCapture(directory, batch, length, protocol, senderSlot));
        }
        static string WriteCapture(string directory, Snapshot[] batch, int length, string protocol, int slot)
        {
            string temporary = null;
            try {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "sender-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
                temporary = path + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{{\"kind\":\"metadata\",\"schemaVersion\":2,\"protocol\":\"{0}\",\"slot\":{1}}}", protocol, slot));
                    for (int i = 0; i < length; i++) {
                        writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                            "{{\"kind\":\"send\",\"sequence\":{0},\"sentAt\":{1:R}}}", batch[i].sequence, batch[i].sentAt));
                    }
                    writer.WriteLine("{\"kind\":\"end\",\"snapshots\":" + length.ToString(CultureInfo.InvariantCulture) + "}");
                }
                File.Move(temporary, path);
                return path;
            } catch (IOException) { return null; }
              catch (UnauthorizedAccessException) { return null; }
            finally {
                if (temporary != null) {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
        void OnGUI()
        {
            if (snapshots != null) {
                if (GUI.Button(new Rect(16, 48, 180, 44), "Stop and save timing")) SaveCapture();
                GUI.Label(new Rect(16, 96, 260, 24), "Timing capture active");
            } else if (CanStart) {
                if (GUI.Button(new Rect(16, 48, 180, 44), "Start timing capture")) StartCapture();
            } else if (saving != null) {
                GUI.Label(new Rect(16, 48, 260, 24), "Saving timing capture…");
            } else if (failed) {
                GUI.Label(new Rect(16, 48, 260, 24), "Could not save timing capture");
            } else if (savedPath != null) {
                if (GUI.Button(new Rect(16, 48, 180, 44), "Copy timing log path")) GUIUtility.systemCopyBuffer = savedPath;
            }
        }
        void OnDisable()
        {
            SaveCapture();
            saving?.Wait(1000);
        }
    }
}
