#if UNITY_EDITOR
using System;
using System.Collections;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using UnityEngine;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.TestTools;
using Perrinn.Drive424.Editor;

public class Drive424GhostEditorBridgeTests
{
    static async Task<string> Post(Drive424GhostEditorBridge bridge, string path, string body, string origin = "http://localhost:4200", string nonce = null)
    {
        using (var client = new TcpClient()) {
            await client.ConnectAsync("127.0.0.1", bridge.BoundPort);
            var stream = client.GetStream(); stream.ReadTimeout = 5000;
            var bytes = Encoding.UTF8.GetBytes(body);
            string header = "POST " + path + " HTTP/1.1\r\nHost: 127.0.0.1:" + bridge.BoundPort + "\r\nOrigin: " + origin
                + "\r\nAuthorization: Bearer " + (nonce ?? bridge.Nonce) + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\n\r\n";
            var prefix = Encoding.ASCII.GetBytes(header); await stream.WriteAsync(prefix, 0, prefix.Length); await stream.WriteAsync(bytes, 0, bytes.Length);
            var reply = new byte[1024]; int count = await stream.ReadAsync(reply, 0, reply.Length);
            return Encoding.ASCII.GetString(reply, 0, count);
        }
    }
    static IEnumerator Wait(Task task)
    {
        double deadline = UnityEditor.EditorApplication.timeSinceStartup + 7;
        while (!task.IsCompleted && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
        Assert.That(task.IsCompleted, Is.True, "Loopback request did not complete within seven seconds.");
        if (task.IsFaulted) throw task.Exception;
    }
    sealed class UnpumpedContext : SynchronizationContext {
        public override void Post(SendOrPostCallback callback, object state) { }
    }
    static IEnumerator Responsive(Task task)
    {
        double deadline = UnityEditor.EditorApplication.timeSinceStartup + 2;
        while (!task.IsCompleted && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
        Assert.That(task.IsCompleted, Is.True, "A browser status request must not wait for Unity focus or an idle socket.");
        if (task.IsFaulted) throw task.Exception;
    }
    [UnityTest] public IEnumerator AcceptedEditorConnectionRetainsOnlyTheBoundedDefaultsChannel() {
        using(var bridge=new Drive424GhostEditorBridge("http://localhost:4200","le-mans",0,paired:true,replay:true,defaults:true)) {
            var status=Post(bridge,"/status","{\"trackId\":\"le-mans\",\"mode\":\"pair\"}");
            yield return Wait(status);Assert.That(status.Result,Does.Contain("X-Drive424-Car-Setup: 8"));
            var admission=Post(bridge,"/admission","{}");byte[] bytes=null;
            double until=UnityEditor.EditorApplication.timeSinceStartup+2;
            while(!bridge.TryTake(out bytes) && UnityEditor.EditorApplication.timeSinceStartup<until)yield return null;
            Assert.That(bytes,Is.Not.Null);bridge.Complete(true);yield return Wait(admission);
            Assert.That(bridge.Accepted,Is.True);Assert.That(bridge.Nonce,Is.Not.Empty);
            for(int n=0;n<64;n++) {
                var update=Post(bridge,"/defaults","{\"revision\":"+n+"}");bytes=null;until=UnityEditor.EditorApplication.timeSinceStartup+2;
                while(!bridge.TryTakeDefaults(out bytes) && UnityEditor.EditorApplication.timeSinceStartup<until)yield return null;
                Assert.That(bytes,Is.Not.Null);bridge.Complete(true);yield return Wait(update);Assert.That(update.Result,Does.Contain("204"));
            }
            var excess=Post(bridge,"/defaults","{}");yield return Wait(excess);Assert.That(excess.Result,Does.Contain("409"));
            var wrong=Post(bridge,"/defaults","{}",nonce:new string('b',64));yield return Wait(wrong);Assert.That(wrong.Result,Does.Contain("401"));
        }
    }
    [Test]
    public void BackgroundSettingIsTemporaryAndRestoredOnDisconnect()
    {
        bool original = Application.runInBackground;
        var window = ScriptableObject.CreateInstance<Drive424InputCloneWindow>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        try {
            foreach (bool previous in new[] { false, true }) {
                Application.runInBackground = previous;
                typeof(Drive424InputCloneWindow).GetMethod("KeepEditorRunning", flags).Invoke(window, null);
                Assert.That(Application.runInBackground, Is.True);
                typeof(Drive424InputCloneWindow).GetMethod("Disconnect", flags).Invoke(window, null);
                Assert.That(Application.runInBackground, Is.EqualTo(previous));
            }
        } finally { UnityEngine.Object.DestroyImmediate(window); Application.runInBackground = original; }
    }
    [UnityTest]
    public IEnumerator ReplayCapabilityIsExplicitAndOnlyAvailableForPairedConnections()
    {
        foreach (bool paired in new[] { false, true }) {
            using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0, paired: paired, replay: true)) {
                var request = Post(bridge, "/status", paired ? "{\"trackId\":\"le-mans\",\"mode\":\"pair\"}" : "{\"trackId\":\"le-mans\"}");
                yield return Responsive(request);
                Assert.That(request.Result.Contains("X-Drive424-Replay: 1"), Is.EqualTo(paired));
            }
        }
    }
    [UnityTest]
    public IEnumerator PairedStatusCannotBeMistakenForAnEchoConnection()
    {
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0, paired: true)) {
            var wrong = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}");
            yield return Responsive(wrong); Assert.That(wrong.Result, Does.Contain("400"));
            var right = Post(bridge, "/status", "{\"trackId\":\"le-mans\",\"mode\":\"pair\"}");
            yield return Responsive(right); Assert.That(right.Result, Does.Contain("204"));
        }
    }
    [UnityTest]
    public IEnumerator OverlappingAdmissionsCannotReplaceTheMainThreadDecision()
    {
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0)) {
            var first = Post(bridge, "/admission", "{\"version\":1}");
            byte[] body = null; double deadline = UnityEditor.EditorApplication.timeSinceStartup + 2;
            while (!bridge.TryTake(out body) && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(body, Is.Not.Null);
            var second = Post(bridge, "/admission", "{\"version\":2}");
            yield return Responsive(second); Assert.That(second.Result, Does.Contain("409"));
            Assert.That(bridge.TryTake(out _), Is.False);
            Assert.That(bridge.Complete(true), Is.True);
            yield return Wait(first); Assert.That(first.Result, Does.Contain("204"));
        }
    }
    [UnityTest]
    public IEnumerator SocketRepliesDoNotRequireTheEditorsSynchronizationContext()
    {
        var original = SynchronizationContext.Current;
        Drive424GhostEditorBridge bridge;
        try {
            SynchronizationContext.SetSynchronizationContext(new UnpumpedContext());
            bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0);
        } finally { SynchronizationContext.SetSynchronizationContext(original); }
        using (bridge) {
            var status = Task.Run(() => Post(bridge, "/status", "{\"trackId\":\"le-mans\"}"));
            yield return Responsive(status); Assert.That(status.Result, Does.Contain("204"));
        }
    }
    [UnityTest]
    public IEnumerator IdleBrowserConnectionCannotBlockTheRealStatusRequest()
    {
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0))
        using (var idle = new TcpClient()) {
            var connect = idle.ConnectAsync("127.0.0.1", bridge.BoundPort); yield return Wait(connect);
            yield return null;
            var status = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}");
            yield return Responsive(status); Assert.That(status.Result, Does.Contain("204"));
        }
    }
    [UnityTest]
    public IEnumerator CanonicalProductionOriginIsAcceptedAndRedirectAliasIsRejected()
    {
        using (var bridge = new Drive424GhostEditorBridge("https://perrinn.com", "le-mans", 0)) {
            var canonical = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}", "https://perrinn.com");
            yield return Wait(canonical);
            Assert.That(canonical.Result, Does.Contain("204"));
            Assert.That(canonical.Result, Does.Contain("Access-Control-Allow-Origin: https://perrinn.com"));
            var alias = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}", "https://www.perrinn.com");
            yield return Wait(alias); Assert.That(alias.Result, Does.Contain("403"));
        }
    }
    [UnityTest]
    public IEnumerator NonceOriginTrackAndPayloadBoundariesProtectTheEditorInvitation()
    {
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0)) {
            var wrongOrigin = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}", "https://untrusted.example");
            yield return Wait(wrongOrigin); Assert.That(wrongOrigin.Result, Does.Contain("403"));
            var wrongNonce = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}", nonce: new string('a', 64));
            yield return Wait(wrongNonce); Assert.That(wrongNonce.Result, Does.Contain("401"));
            var wrongTrack = Post(bridge, "/status", "{\"trackId\":\"silverstone\"}");
            yield return Wait(wrongTrack); Assert.That(wrongTrack.Result, Does.Contain("400"));
            var oversized = Post(bridge, "/admission", new string('x', 4097));
            yield return Wait(oversized); Assert.That(oversized.Result, Does.Contain("400"));
            Assert.That(bridge.TryTake(out _), Is.False);
            var status = Post(bridge, "/status", "{\"trackId\":\"le-mans\"}");
            yield return Wait(status); Assert.That(status.Result, Does.Contain("204"));
            Assert.That(bridge.Waiting, Is.True);
        }
    }
    [UnityTest]
    public IEnumerator AdmissionWaitsForMainThreadValidationAndClosesAfterOneAcceptedHandoff()
    {
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0)) {
            var delivery = Post(bridge, "/admission", "{\"version\":1}");
            byte[] body = null; double deadline = UnityEditor.EditorApplication.timeSinceStartup + 4;
            while (!bridge.TryTake(out body) && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(body, Is.Not.Null); Assert.That(delivery.IsCompleted, Is.False);
            bridge.Complete(true); yield return Wait(delivery);
            Assert.That(delivery.Result, Does.Contain("204"));
            Assert.That(bridge.Accepted, Is.True); Assert.That(bridge.Waiting, Is.False);
        }
    }
}
#endif
