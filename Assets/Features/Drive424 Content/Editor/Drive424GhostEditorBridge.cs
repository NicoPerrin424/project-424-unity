#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Perrinn.Drive424.Editor
{
    // One short-lived loopback invitation, one request at a time, no persistence or credentials.
    public sealed class Drive424GhostEditorBridge : IDisposable
    {
        public const int Port = 42487;
        public string Nonce { get; private set; }
        public string Origin { get; }
        public string Track { get; }
        public bool Paired { get; }
        public string EditorLink { get; }
        readonly bool replay, liveDefaults;
        bool pendingDefaults;
        int defaultUpdates;
        volatile bool accepted;
        public bool Accepted => accepted;
        public bool Waiting => !lifetime.IsCancellationRequested && !Accepted;
        readonly TcpListener listener;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly object gate = new object();
        byte[] pending;
        public double ReceivedAt { get; private set; }
        TaskCompletionSource<bool> decision;
        readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        readonly SemaphoreSlim slots = new SemaphoreSlim(2, 2);
        public Drive424GhostEditorBridge(string origin, string track, int port = Port, bool paired = false, bool replay = false, bool defaults = false, string editorLink = null)
        {
            if (origin != "https://perrinn.com" && origin != "http://localhost:4200") throw new ArgumentException("Unsupported website.");
            if (track != "nordschleife" && track != "silverstone" && track != "le-mans" && track != "spa-francorchamps") throw new ArgumentException("Unsupported track.");
            if (editorLink != null && (!paired || !System.Text.RegularExpressions.Regex.IsMatch(editorLink, "^[a-f0-9]{64}$")))
                throw new ArgumentException("Invalid editor link.");
            EditorLink = editorLink;
            Origin = origin; Track = track; Paired = paired; this.replay = paired && replay; liveDefaults = paired && defaults;
            var bytes = new byte[32]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            Nonce = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            listener = new TcpListener(IPAddress.Loopback, port); listener.Start(2);
            lifetime.CancelAfter(300000); lifetime.Token.Register(StopSockets);
            _ = Task.Run(Run);
        }
        public int BoundPort => ((IPEndPoint)listener.LocalEndpoint).Port;
        public bool TryTake(out byte[] admission)
        {
            lock (gate) {
                admission = !pendingDefaults && decision != null && !decision.Task.IsCompleted ? pending : null;
                if(admission!=null)pending = null; return admission != null;
            }
        }
        public bool TryTakeDefaults(out byte[] value) {
            lock(gate) { value = pendingDefaults && decision != null && !decision.Task.IsCompleted ? pending : null;
                if(value!=null)pending=null;return value!=null; }
        }
        public bool Complete(bool value) { lock (gate) return decision != null && decision.TrySetResult(value); }
        void StopSockets()
        {
            listener.Stop();
            TcpClient[] open;
            lock (gate) { open = new TcpClient[clients.Count]; clients.CopyTo(open); }
            foreach (var client in open) client.Close();
        }
        async Task Run()
        {
            var handlers = new List<Task>();
            try {
                for (int count = 0; count < (liveDefaults ? 144 : 16) && !lifetime.IsCancellationRequested && (!Accepted || liveDefaults); count++) {
                    await slots.WaitAsync(lifetime.Token);
                    TcpClient client = null;
                    try {
                        client = await listener.AcceptTcpClientAsync();
                        lifetime.Token.ThrowIfCancellationRequested();
                        lock (gate) clients.Add(client);
                        handlers.Add(HandleClient(client));
                    } catch { client?.Close(); slots.Release(); throw; }
                }
                await Task.WhenAll(handlers);
            } catch (Exception error) when (error is SocketException || error is ObjectDisposedException || error is OperationCanceledException) { }
            finally { lifetime.Cancel(); listener.Stop(); await Task.WhenAll(handlers); Nonce = ""; }
        }
        async Task HandleClient(TcpClient client)
        {
            try {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                    deadline.CancelAfter(5000);
                    try {
                        using (deadline.Token.Register(client.Close)) await Handle(client.GetStream(), deadline.Token);
                    }
                    catch (Exception error) when (error is IOException || error is OperationCanceledException || error is SocketException || error is ObjectDisposedException) { }
                }
            } finally {
                lock (gate) clients.Remove(client);
                client.Close(); slots.Release();
            }
        }
        async Task Handle(NetworkStream stream, CancellationToken cancel)
        {
            var bytes = new MemoryStream(); var buffer = new byte[512]; int boundary = -1;
            using (var headerDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                headerDeadline.CancelAfter(1000); // Chrome may preconnect without sending a request.
                using (headerDeadline.Token.Register(stream.Close))
                while (boundary < 0 && bytes.Length <= 8192) {
                    int count = await stream.ReadAsync(buffer, 0, buffer.Length, headerDeadline.Token); if (count == 0) return;
                    bytes.Write(buffer, 0, count);
                    boundary = Encoding.ASCII.GetString(bytes.ToArray()).IndexOf("\r\n\r\n", StringComparison.Ordinal);
                }
            }
            if (boundary < 0 || boundary > 8192) { await Reply(stream, 400, false, cancel); return; }
            var raw = bytes.ToArray(); var lines = Encoding.ASCII.GetString(raw, 0, boundary).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' '); var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++) {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0 || headers.ContainsKey(lines[i].Substring(0, colon))) { await Reply(stream, 400, false, cancel); return; }
                headers.Add(lines[i].Substring(0, colon), lines[i].Substring(colon + 1).Trim());
            }
            bool origin = headers.TryGetValue("Origin", out var actual) && actual == Origin;
            if (first.Length != 3 || first[2] != "HTTP/1.1" || !headers.TryGetValue("Host", out var host)
                || host != "127.0.0.1:" + BoundPort || !origin || (first[1] != "/status" && first[1] != "/admission" && !(liveDefaults && Accepted && first[1] == "/defaults"))) {
                await Reply(stream, 403, false, cancel); return;
            }
            if (first[0] == "OPTIONS") { await Reply(stream, 204, true, cancel); return; }
            if (first[0] != "POST" || !headers.TryGetValue("Authorization", out var authorization) || !Matches(authorization, "Bearer " + Nonce)) {
                await Reply(stream, 401, true, cancel); return;
            }
            if (headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out var lengthText)
                || !int.TryParse(lengthText, out int length) || length < 1 || length > (liveDefaults ? 8192 : 4096)
                || !headers.TryGetValue("Content-Type", out var contentType) || contentType != "application/json") {
                await Reply(stream, 400, true, cancel); return;
            }
            int offset = boundary + 4, available = raw.Length - offset;
            if (available > length) { await Reply(stream, 400, true, cancel); return; }
            var body = new byte[length]; Buffer.BlockCopy(raw, offset, body, 0, available);
            while (available < length) {
                int count = await stream.ReadAsync(body, available, length - available, cancel); if (count == 0) return; available += count;
            }
            if (first[1] == "/status") {
                await Reply(stream, Encoding.UTF8.GetString(body) == "{\"trackId\":\"" + Track + (Paired ? "\",\"mode\":\"pair\"}" : "\"}") ? 204 : 400, true, cancel); return;
            }
            bool updating = first[1] == "/defaults";
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool busy;
            lock (gate) {
                busy = decision != null || updating && defaultUpdates >= 64;
                if (!busy) { if(updating)defaultUpdates++; decision = answer; pending = body; ReceivedAt = Drive424PairClient.Now; pendingDefaults = updating; }
            }
            if (busy) { await Reply(stream, 409, true, cancel); return; }
            try {
                using (cancel.Register(() => answer.TrySetCanceled())) {
                    await Task.WhenAny(answer.Task, Task.Delay(4000, cancel));
                    if (!answer.Task.IsCompleted) answer.TrySetResult(false);
                    bool value = answer.Task.Status == TaskStatus.RanToCompletion && answer.Task.Result;
                    await Reply(stream, value ? 204 : 400, true, cancel);
                    if (!updating) {
                        accepted = value;
                        if (value) { if(liveDefaults)lifetime.CancelAfter(28800000);else lifetime.Cancel(); }
                    }
                }
            } finally {
                lock (gate) if (decision == answer) { pending = null; decision = null; }
            }
        }

        static bool Matches(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int difference = 0; for (int i = 0; i < a.Length; i++) difference |= a[i] ^ b[i]; return difference == 0;
        }
        async Task Reply(NetworkStream stream, int status, bool cors, CancellationToken cancel)
        {
            string response = "HTTP/1.1 " + status + " Result\r\nContent-Length: 0\r\nConnection: close\r\nCache-Control: no-store\r\n";
            if (cors) response += "Access-Control-Allow-Origin: " + Origin + "\r\nVary: Origin\r\nAccess-Control-Allow-Methods: POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, Authorization\r\nAccess-Control-Expose-Headers: X-Drive424-Appearance, X-Drive424-Live-Session, X-Drive424-Car-Setup, X-Drive424-Replay, X-Drive424-Editor-Link\r\nX-Drive424-Appearance: 1\r\nX-Drive424-Car-Setup: " + (liveDefaults ? "8" : "5") + "\r\nAccess-Control-Allow-Private-Network: true\r\n";
            if (cors && EditorLink != null) response += "X-Drive424-Editor-Link: " + EditorLink + "\r\n";
            if (cors && replay) response += "X-Drive424-Replay: 1\r\n";
            if (cors && Paired) response += "X-Drive424-Live-Session: 1\r\n";
            var bytes = Encoding.ASCII.GetBytes(response + "\r\n"); await stream.WriteAsync(bytes, 0, bytes.Length, cancel);
        }
        public void Dispose() { lifetime.Cancel(); listener.Stop(); lock (gate) { pending = null; decision?.TrySetResult(false); } Nonce = ""; }
    }
}
#endif
