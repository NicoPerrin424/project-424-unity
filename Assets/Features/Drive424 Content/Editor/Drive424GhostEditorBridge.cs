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
        public bool Accepted { get; private set; }
        public bool Waiting => !lifetime.IsCancellationRequested && !Accepted;
        readonly TcpListener listener;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly object gate = new object();
        byte[] pending;
        TaskCompletionSource<bool> decision;
        TcpClient active;
        public Drive424GhostEditorBridge(string origin, string track, int port = Port)
        {
            if (origin != "https://www.perrinn.com" && origin != "http://localhost:4200") throw new ArgumentException("Unsupported website.");
            if (track != "nordschleife" && track != "silverstone" && track != "le-mans") throw new ArgumentException("Unsupported track.");
            Origin = origin; Track = track;
            var bytes = new byte[32]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            Nonce = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            listener = new TcpListener(IPAddress.Loopback, port); listener.Start(1);
            lifetime.CancelAfter(300000); lifetime.Token.Register(() => { listener.Stop(); active?.Close(); });
            _ = Run();
        }
        public int BoundPort => ((IPEndPoint)listener.LocalEndpoint).Port;
        public bool TryTake(out byte[] admission)
        {
            lock (gate) { admission = pending; pending = null; return admission != null; }
        }
        public void Complete(bool accepted) { lock (gate) decision?.TrySetResult(accepted); }
        async Task Run()
        {
            try {
                for (int count = 0; count < 16 && Waiting; count++) {
                    using (var client = await listener.AcceptTcpClientAsync()) {
                        active = client;
                        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                            deadline.CancelAfter(5000);
                            try { await Handle(client.GetStream(), deadline.Token); }
                            catch (Exception error) when (error is IOException || error is OperationCanceledException || error is SocketException) { }
                        }
                        active = null;
                    }
                }
            } catch (Exception error) when (error is SocketException || error is ObjectDisposedException || error is OperationCanceledException) { }
            finally { lifetime.Cancel(); listener.Stop(); Nonce = ""; }
        }
        async Task Handle(NetworkStream stream, CancellationToken cancel)
        {
            var bytes = new MemoryStream(); var buffer = new byte[512]; int boundary = -1;
            while (boundary < 0 && bytes.Length <= 8192) {
                int count = await stream.ReadAsync(buffer, 0, buffer.Length, cancel); if (count == 0) return;
                bytes.Write(buffer, 0, count);
                boundary = Encoding.ASCII.GetString(bytes.ToArray()).IndexOf("\r\n\r\n", StringComparison.Ordinal);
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
                || host != "127.0.0.1:" + BoundPort || !origin || (first[1] != "/status" && first[1] != "/admission")) {
                await Reply(stream, 403, false, cancel); return;
            }
            if (first[0] == "OPTIONS") { await Reply(stream, 204, true, cancel); return; }
            if (first[0] != "POST" || !headers.TryGetValue("Authorization", out var authorization) || !Matches(authorization, "Bearer " + Nonce)) {
                await Reply(stream, 401, true, cancel); return;
            }
            if (headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out var lengthText)
                || !int.TryParse(lengthText, out int length) || length < 1 || length > 4096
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
                await Reply(stream, Encoding.UTF8.GetString(body) == "{\"trackId\":\"" + Track + "\"}" ? 204 : 400, true, cancel); return;
            }
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (gate) { decision = answer; pending = body; }
            await Task.WhenAny(answer.Task, Task.Delay(4000, cancel));
            bool accepted = answer.Task.Status == TaskStatus.RanToCompletion && answer.Task.Result;
            await Reply(stream, accepted ? 204 : 400, true, cancel);
            Accepted = accepted;
            lock (gate) { pending = null; decision = null; }
        }
        static bool Matches(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int difference = 0; for (int i = 0; i < a.Length; i++) difference |= a[i] ^ b[i]; return difference == 0;
        }
        async Task Reply(NetworkStream stream, int status, bool cors, CancellationToken cancel)
        {
            string response = "HTTP/1.1 " + status + " Result\r\nContent-Length: 0\r\nConnection: close\r\nCache-Control: no-store\r\n";
            if (cors) response += "Access-Control-Allow-Origin: " + Origin + "\r\nVary: Origin\r\nAccess-Control-Allow-Methods: POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, Authorization\r\nAccess-Control-Allow-Private-Network: true\r\n";
            var bytes = Encoding.ASCII.GetBytes(response + "\r\n"); await stream.WriteAsync(bytes, 0, bytes.Length, cancel);
        }
        public void Dispose() { lifetime.Cancel(); listener.Stop(); active?.Close(); lock (gate) { pending = null; decision?.TrySetResult(false); } Nonce = ""; }
    }
}
#endif
