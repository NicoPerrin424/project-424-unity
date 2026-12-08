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
            public long serverTime;
            public bool newRequest;
            public Drive424PairAdmission admission;
            public SessionInfo session;
        }
        [Serializable] public sealed class Counts
        {
            public int nordschleife, silverstone, goodwood;
            // JsonUtility cannot bind the hyphenated le-mans key; normalized before parsing.
            public int leMans, spaFrancorchamps;
            public bool Valid => nordschleife >= 0 && nordschleife <= 10 && silverstone >= 0 && silverstone <= 10
                && leMans >= 0 && leMans <= 10 && goodwood >= 0 && goodwood <= 10
                && spaFrancorchamps >= 0 && spaFrancorchamps <= 10
                && nordschleife + silverstone + leMans + spaFrancorchamps + goodwood <= 10;
        }
        [Serializable] public sealed class SessionInfo
        {
            public string sessionId, phase;
            public Counts counts;
        }
        public bool Suspended { get; private set; }
        public bool CanManage => !closed && !Terminal && Drive424PairClient.Now < driveUntil
            && clock.Now < permission.expiresAt && controlSequence <= 200;
        public bool Leaving => pendingAction == "leave";
        public bool Joining => pendingAction == "join";
        public bool StatusKnown { get; private set; }
        public bool StatusFailed { get; private set; }
        public SessionInfo Session { get; private set; }
        public string Notice { get; private set; }
        Task<Reply> statusPending;
        int controlSequence, statusRequests, transportEpoch;
        string pendingAction = "recover";
        double nextStatus;
        const string Endpoint = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/recoverDrive424Session";
        readonly Drive424RecoveryPermission permission;
        readonly Drive424ServerClock clock;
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
            clock = admission?.Clock;
            if (admission?.recovery == null || !admission.Valid || !admission.LiveSession
                || !admission.recovery.Valid(clock.Now, admission.expiresAt))
                throw new InvalidOperationException("Invalid automatic recovery permission.");
            permission = admission.recovery; owner = admission.accountUid; track = admission.trackId;
            driveUntil = (startedAt ?? Drive424PairClient.Now) + Math.Max(0,
                (permission.expiresAt - clock.Now) / 1000d);
            this.transport = transport ?? ((action, id, token) => {
                int ordered = controlSequence, epoch = transportEpoch;
                return Task.Run(() => Request(action, id, token, ordered, epoch));
            });
        }

        public bool Poll(double now, out Drive424PairAdmission admission)
        {
            admission = null;
            if (closed || Terminal || clock.Now >= permission.expiresAt || now >= driveUntil) { Terminal = true; return false; }
            if (statusPending != null) return false;
            if (pending != null) {
                if (!pending.IsCompleted) return false;
                Reply reply;
                try { reply = pending.GetAwaiter().GetResult(); }
                catch { reply = new Reply { status = "retry", retryAfterMs = 30000 }; }
                pending = null;
                if (closed) return false;
                if (reply?.status == "solo" && pendingAction == "leave") {
                    pendingAction = null; Notice = null; return false;
                }
                if (reply?.status == "ready" && !Suspended) {
                    var value = reply.admission;
                    if (value == null || !value.Valid || !value.LiveSession || value.accountUid != owner || value.trackId != track
                        || value.expiresAt > permission.expiresAt || value.recovery?.id != permission.id
                        || value.recovery.token != permission.token || value.recovery.expiresAt != permission.expiresAt) {
                        Terminal = true; return false;
                    }
                    Rejoins++; failures = 0; requestId = Guid.NewGuid().ToString("N"); pendingAction = "recover"; Notice = null;
                    admission = value; return true;
                }
                if (reply?.status == "ended" || reply?.status == "limit" || reply?.status == "invalid" || reply?.status == "superseded") { Terminal = true; return false; }
                if (reply?.newRequest == true) requestId = Guid.NewGuid().ToString("N");
                Notice = pendingAction == "leave" ? "Could not confirm departure · Retrying…" : "Session unavailable · Retrying…";
                failures++;
                double backoff = failures == 1 ? 5 : failures == 2 ? 15 : failures == 3 ? 30 : failures == 4 ? 60 : 300;
                nextAttempt = now + Math.Min(300, Math.Max(backoff, (reply?.retryAfterMs ?? 30000) / 1000d));
            }
            if (Suspended && pendingAction != "leave") return false;
            if (Requests >= (pendingAction == "leave" ? 101 : 100) || Rejoins >= 12 && pendingAction != "leave") { Terminal = true; return false; }
            if (now < nextAttempt) return false;
            Requests++;
            pending = transport(pendingAction ?? "recover", requestId, permission.token);
            return false;
        }

        public bool Leave()
        {
            if (!CanManage || Suspended) return false;
            SetIntent("leave"); Suspended = true; return true;
        }

        public bool Join()
        {
            if (!CanManage || !Suspended || Requests >= 100 || Rejoins >= 12) return false;
            SetIntent("join"); Suspended = false; return true;
        }

        void SetIntent(string action)
        {
            CancelActive(); pending = null; statusPending = null;
            controlSequence++; requestId = Guid.NewGuid().ToString("N"); pendingAction = action;
            failures = 0; nextAttempt = 0; Notice = null; ClearStatus();
        }

        void CancelActive() { lock (gate) { transportEpoch++; active?.Abort(); active = null; } }
        void ClearStatus(bool failed = false) { Session = null; StatusKnown = false; StatusFailed = failed; }

        // One shared request slot, 15 seconds between starts, at most 1,920 in this drive.
        // Closing the page discards and aborts its status request, without cancelling lifecycle work.
        public void PollStatus(bool visible, double now)
        {
            if (!visible || !CanManage) {
                if (statusPending != null) { CancelActive(); statusPending = null; }
                ClearStatus(); return;
            }
            if (statusPending != null) {
                if (!statusPending.IsCompleted) return;
                try {
                    var reply = statusPending.GetAwaiter().GetResult();
                    if (reply?.status == "status" && (reply.session == null || reply.session.counts == null
                        || reply.session.counts.Valid)) { Session = reply.session; StatusKnown = true; StatusFailed = false; }
                    else ClearStatus(true);
                } catch { ClearStatus(true); }
                statusPending = null;
            }
            if (pending != null || Leaving || Joining || now < nextStatus || statusRequests >= 1920) return;
            nextStatus = now + 15; statusRequests++;
            statusPending = transport("status", Guid.NewGuid().ToString("N"), permission.token);
        }

        Reply Request(string action, string id, string token, int ordered, int epoch)
        {
            double started = Drive424PairClient.Now;
            var request = (HttpWebRequest)WebRequest.Create(Endpoint);
            request.Method = "POST"; request.ContentType = "application/json";
            request.AllowAutoRedirect = false; request.UseDefaultCredentials = false;
            request.Timeout = action == "close" ? 1000 : action == "status" || action == "leave" ? 10000 : 35000; request.ReadWriteTimeout = request.Timeout;
            request.Headers["Authorization"] = "Drive424-Recovery " + token;
            lock (gate) { if ((closed || epoch != transportEpoch) && action != "close") throw new OperationCanceledException(); active = request; }
            using var deadline = new Timer(_ => request.Abort(), null, request.Timeout, Timeout.Infinite);
            try {
                byte[] body = Encoding.ASCII.GetBytes("{\"action\":\"" + action + "\",\"requestId\":\"" + id + "\",\"controlSequence\":" + ordered + "}");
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
                        var reply = JsonUtility.FromJson<Reply>(Encoding.UTF8.GetString(output.ToArray()).Replace("\"le-mans\":", "\"leMans\":").Replace("\"spa-francorchamps\":", "\"spaFrancorchamps\":"));
                        reply?.admission?.AnchorTime(reply.serverTime, started);
                        return reply;
                    }
                }
            } finally { lock (gate) { if (ReferenceEquals(active, request)) active = null; } }
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            CancelActive(); ClearStatus();
            // Best effort on exit; the permission always retains its original hard expiry.
            try { transport("close", Guid.NewGuid().ToString("N"), permission.token).Wait(250); }
            catch { /* No capability or exception text is logged. */ }
        }
    }
}
