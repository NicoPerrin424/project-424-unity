#if UNITY_EDITOR
using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Perrinn.Drive424.Editor
{
    // One bounded HTTPS operation. No Firebase tokens, redirects, disk files or request retries.
    internal sealed class Drive424EditorLinkClient : IDisposable
    {
        internal const string Endpoint = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/drive424EditorConnect";
        internal sealed class UnlinkedException : Exception { }
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        readonly string token;
        internal delegate Task<string> Transport(string token, string body, CancellationToken cancel);
        readonly Transport transport;
        bool busy;
        internal Drive424EditorLinkClient(string token, Transport transport = null)
        {
            if (token == null || !System.Text.RegularExpressions.Regex.IsMatch(token, "^[a-f0-9]{64}$")) throw new ArgumentException();
            this.token = token; this.transport = transport ?? Request;
        }
        internal async Task<string> Send(string body)
        {
            if (busy || lifetime.IsCancellationRequested || Encoding.UTF8.GetByteCount(body) > 1024) throw new InvalidOperationException();
            busy = true;
            try {
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token)) {
                    deadline.CancelAfter(60000);
                    var result = await transport(token, body, deadline.Token).ConfigureAwait(false);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (result == null || Encoding.UTF8.GetByteCount(result) > 8192) throw new InvalidDataException();
                    return result;
                }
            } finally { busy = false; }
        }
        static Task<string> Request(string token, string body, CancellationToken cancel) => Task.Run(() => {
            var request = (HttpWebRequest)WebRequest.Create(Endpoint);
            request.Method = "POST"; request.ContentType = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Drive424-Editor " + token;
            request.Headers["X-Drive424-Car-Setup"] = "8";
            request.AllowAutoRedirect = false; request.Timeout = 60000; request.ReadWriteTimeout = 15000;
            var bytes = Encoding.UTF8.GetBytes(body); request.ContentLength = bytes.Length;
            using (cancel.Register(request.Abort)) {
                cancel.ThrowIfCancellationRequested();
                try {
                    using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
                    using (var response = (HttpWebResponse)request.GetResponse()) {
                        if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 8192) throw new InvalidDataException();
                        using (var stream = response.GetResponseStream())
                        using (var output = new MemoryStream()) {
                            var buffer = new byte[1024]; int read;
                            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                                cancel.ThrowIfCancellationRequested();
                                if (output.Length + read > 8192) throw new InvalidDataException();
                                output.Write(buffer, 0, read);
                            }
                            return Encoding.UTF8.GetString(output.ToArray());
                        }
                    }
                } catch (WebException error) {
                    using (var response = error.Response as HttpWebResponse) {
                        if (response?.StatusCode == HttpStatusCode.Forbidden) throw new UnlinkedException();
                    }
                    throw new IOException("Editor connection unavailable.");
                } finally { Array.Clear(bytes, 0, bytes.Length); }
            }
        }, cancel);
        public void Dispose() { lifetime.Cancel(); }
    }
}
#endif
