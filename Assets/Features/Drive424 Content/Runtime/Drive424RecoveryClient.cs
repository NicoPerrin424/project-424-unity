using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable] public sealed class Drive424RecoveryPermission
    {
        public int version;
        public string id, token;
        public long expiresAt;
        public bool Valid(long now, long admissionExpiry) => version == 1 && expiresAt == admissionExpiry
            && expiresAt > now && id != null && System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-f0-9]{32}$")
            && token != null && System.Text.RegularExpressions.Regex.IsMatch(token, "^[A-Za-z0-9_-]{80,1024}$");
    }

    // One request in flight, no Firebase credentials, no disk persistence and no player restart.
    public sealed class Drive424RecoveryClient
    {
        [Serializable] public sealed class Reply
        {
            public string status;
            public int retryAfterMs;
            public bool newRequest;
            public Drive424PairAdmission admission;
        }
        const string Endpoint = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/recoverDrive424Session";
        readonly Drive424RecoveryPermission permission;
        readonly string owner, track;
        readonly Func<string, string, string, Task<Reply>> transport;
        readonly object gate = new object();
        Task<Reply> pending;
        HttpWebRequest active;
        string requestId = Guid.NewGuid().ToString("N");
        double nextAttempt;
        readonly double driveUntil;
        int failures;
        volatile bool closed;
        public bool Terminal { get; private set; }
        public int Requests { get; private set; }
        public int Rejoins { get; private set; }

        public Drive424RecoveryClient(Drive424PairAdmission admission,
            Func<string, string, string, Task<Reply>> transport = null, double? startedAt = null)
        {
            if (admission?.recovery == null || !admission.Valid || !admission.LiveSession
                || !admission.recovery.Valid(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), admission.expiresAt))
                throw new InvalidOperationException("Invalid automatic recovery permission.");
            permission = admission.recovery; owner = admission.accountUid; track = admission.trackId;
            driveUntil = (startedAt ?? Drive424PairClient.Now) + Math.Max(0,
                (permission.expiresAt - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000d);
            this.transport = transport ?? ((action, id, token) => Task.Run(() => Request(action, id, token)));
        }

        public bool Poll(double now, long utcNow, out Drive424PairAdmission admission)
        {
            admission = null;
            if (closed || Terminal || utcNow >= permission.expiresAt || now >= driveUntil) { Terminal = true; return false; }
            if (pending != null) {
                if (!pending.IsCompleted) return false;
                Reply reply;
                try { reply = pending.GetAwaiter().GetResult(); }
                catch { reply = new Reply { status = "retry", retryAfterMs = 30000 }; }
                pending = null;
                if (closed) return false;
                if (reply?.status == "ready") {
                    var value = reply.admission;
                    if (value == null || !value.Valid || !value.LiveSession || value.accountUid != owner || value.trackId != track
                        || value.expiresAt > permission.expiresAt || value.recovery?.id != permission.id
                        || value.recovery.token != permission.token || value.recovery.expiresAt != permission.expiresAt) {
                        Terminal = true; return false;
                    }
                    Rejoins++; failures = 0; requestId = Guid.NewGuid().ToString("N");
                    admission = value; return true;
                }
                if (reply?.status == "ended" || reply?.status == "limit" || reply?.status == "invalid") { Terminal = true; return false; }
                if (reply?.newRequest == true) requestId = Guid.NewGuid().ToString("N");
                failures++;
                double backoff = failures == 1 ? 5 : failures == 2 ? 15 : failures == 3 ? 30 : failures == 4 ? 60 : 300;
                nextAttempt = now + Math.Min(300, Math.Max(backoff, (reply?.retryAfterMs ?? 30000) / 1000d));
            }
            if (Requests >= 100 || Rejoins >= 12) { Terminal = true; return false; }
            if (now < nextAttempt) return false;
            Requests++;
            pending = transport("recover", requestId, permission.token);
            return false;
        }

        Reply Request(string action, string id, string token)
        {
            var request = (HttpWebRequest)WebRequest.Create(Endpoint);
            request.Method = "POST"; request.ContentType = "application/json";
            request.AllowAutoRedirect = false; request.UseDefaultCredentials = false;
            request.Timeout = action == "close" ? 1000 : 125000; request.ReadWriteTimeout = request.Timeout;
            request.Headers["Authorization"] = "Drive424-Recovery " + token;
            lock (gate) { if (closed && action != "close") throw new OperationCanceledException(); active = request; }
            using var deadline = new Timer(_ => request.Abort(), null, request.Timeout, Timeout.Infinite);
            try {
                byte[] body = Encoding.ASCII.GetBytes("{\"action\":\"" + action + "\",\"requestId\":\"" + id + "\"}");
                request.ContentLength = body.Length;
                using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                HttpWebResponse response;
                try { response = (HttpWebResponse)request.GetResponse(); }
                catch (WebException error) when (error.Response is HttpWebResponse) { response = (HttpWebResponse)error.Response; }
                using (response) {
                    if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == HttpStatusCode.BadRequest
                        || response.StatusCode == HttpStatusCode.NotFound) return new Reply { status = "ended" };
                    using (var input = response.GetResponseStream()) using (var output = new MemoryStream()) {
                        var buffer = new byte[1024];
                        for (int read = 0; read < 5; read++) {
                            int count = input.Read(buffer, 0, buffer.Length); if (count == 0) break;
                            output.Write(buffer, 0, count);
                            if (output.Length > 4096) throw new IOException("Recovery response exceeded its limit.");
                            if (read == 4) throw new IOException("Recovery response exceeded its read limit.");
                        }
                        return JsonUtility.FromJson<Reply>(Encoding.UTF8.GetString(output.ToArray()));
                    }
                }
            } finally { lock (gate) { if (ReferenceEquals(active, request)) active = null; } }
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            lock (gate) { active?.Abort(); active = null; }
            // Best effort on exit; the permission always retains its original hard expiry.
            try { transport("close", Guid.NewGuid().ToString("N"), permission.token).Wait(250); }
            catch { /* No capability or exception text is logged. */ }
        }
    }
}
