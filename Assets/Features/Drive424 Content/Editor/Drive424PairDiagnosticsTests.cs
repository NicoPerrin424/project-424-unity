#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public class Drive424PairDiagnosticsTests
{
    [Test]
    public void CaptureStopsAtSampleEventAndWallTimeLimits()
    {
        var samples = new Drive424PairCapture(10, 2, 2);
        samples.Add(default, 10); samples.Add(default, 10.1); samples.Add(default, 10.2);
        Assert.That(samples.SampleCount, Is.EqualTo(2)); Assert.That(samples.StopReason, Is.EqualTo("sample-limit"));
        var events = new Drive424PairCapture(10, 2, 2);
        events.Mark("first", 10); events.Mark("second", 10.1); events.Mark("third", 10.2);
        Assert.That(events.EventCount, Is.EqualTo(2)); Assert.That(events.StopReason, Is.EqualTo("event-limit"));
        var time = new Drive424PairCapture(10, 2, 2);
        time.Add(default, 610); Assert.That(time.SampleCount, Is.Zero); Assert.That(time.StopReason, Is.EqualTo("time-limit"));
    }
    [Test]
    public void CaptureExportsChronologicalEventsAndSamplesWithoutReplacingEvidence()
    {
        string path = Path.Combine(Path.GetTempPath(), "drive424-diagnostic-test-" + Guid.NewGuid().ToString("N") + ".jsonl");
        var capture = new Drive424PairCapture(10, 2, 2);
        try {
            capture.Mark("capture-started", 10); capture.Add(new Drive424PairCapture.Sample { trackingError = .3f }, 10.1);
            capture.Mark("user-marker", 10.2); capture.Stop("user-stopped");
            capture.Write(path, new Drive424PairCapture.Metadata { track = "le-mans" });
            var lines = File.ReadAllLines(path);
            Assert.That(lines.Length, Is.EqualTo(5)); Assert.That(lines[1], Does.Contain("capture-started"));
            Assert.That(JsonUtility.FromJson<Drive424PairCapture.Sample>(lines[2]).trackingError, Is.EqualTo(.3f));
            Assert.That(lines[3], Does.Contain("user-marker")); Assert.That(lines[4], Does.Contain("\"complete\":true"));
            Assert.That(new FileInfo(path).Length, Is.LessThan(Drive424PairCapture.MaximumBytes));
            Assert.Throws<IOException>(() => capture.Write(path, new Drive424PairCapture.Metadata()));
            Assert.That(File.ReadAllLines(path).Length, Is.EqualTo(5));
        } finally { if (File.Exists(path)) File.Delete(path); }
    }
    [Test]
    public void MovingCarCanJoinPairedDiagnosticsAndSaveCaptureWithoutRepositioning()
    {
        var parent = new GameObject("Inactive diagnostic fixture"); parent.SetActive(false);
        string output = Path.Combine(Path.GetTempPath(), "drive424-recorder-test-" + Guid.NewGuid().ToString("N"));
        bool background = Application.runInBackground;
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), parent.transform);
            var car = source.GetComponent<Perrinn424CarController>(); var body = car.GetComponent<Rigidbody>();
            body.velocity = Vector3.forward * 20; body.angularVelocity = Vector3.up * .25f;
            Vector3 position = body.position; Quaternion rotation = body.rotation;
            var velocity = body.velocity; var angularVelocity = body.angularVelocity;
            Drive424PairRuntime.Attach(car, new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4P1", accountUid = "synthetic",
                sessionId = new string('a', 32), trackId = "le-mans", host = "34.153.161.55", port = 42486, slot = 1,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
                key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[40]) }, repositionOnJoin: false);
            var runtime = car.GetComponent<Drive424PairRuntime>();
            // Redirect the disposable fixture's UDP socket before any Update/Dispose; no packets go to London.
            using (var sink = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
                var socket = (UdpClient)typeof(Drive424PairClient).GetField("socket", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime.Client);
                socket.Connect((IPEndPoint)sink.Client.LocalEndPoint);
                var recorder = car.gameObject.AddComponent<Drive424PairRecorder>(); recorder.Begin(runtime, output, "synthetic", "synthetic");
                typeof(Drive424PairRecorder).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(recorder, null);
                Assert.That(recorder.SampleCount, Is.EqualTo(1)); Assert.That(recorder.Latest.snapshot, Is.False);
                typeof(Drive424PairRecorder).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(recorder, null);
                Assert.That(recorder.Recording, Is.False); Assert.That(File.Exists(recorder.SavedPath), Is.True);
                string saved = File.ReadAllText(recorder.SavedPath);
                Assert.That(saved, Does.Contain("recorder-disabled")); Assert.That(saved, Does.Not.Contain("accountUid"));
                Assert.That(saved, Does.Not.Contain("ticket")); Assert.That(saved, Does.Not.Contain("sessionId"));
                Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
                Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
                UnityEngine.Object.DestroyImmediate(runtime);
            }
        } finally {
            UnityEngine.Object.DestroyImmediate(parent); Application.runInBackground = background;
            if (Directory.Exists(output)) Directory.Delete(output, true);
        }
    }
    [Test]
    public void FullCaptureFitsTheDeclaredDiskBudget()
    {
        string path = Path.Combine(Path.GetTempPath(), "drive424-full-capture-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try {
            var capture = new Drive424PairCapture(0);
            for (int i = 0; i < Drive424PairCapture.MaximumSamples; i++) capture.Add(new Drive424PairCapture.Sample {
                collisionGate = "PredictionInvalid", ownerPosition = Vector3.one * 123456,
                clonePosition = Vector3.one * -123456, utcMs = 1800000000000, managedBytes = 123456789
            }, i * .049);
            capture.Write(path, new Drive424PairCapture.Metadata());
            Assert.That(new FileInfo(path).Length, Is.LessThanOrEqualTo(Drive424PairCapture.MaximumBytes));
            string[] lines = File.ReadAllLines(path);
            Assert.That(lines.Length, Is.EqualTo(Drive424PairCapture.MaximumSamples + 2));
            Assert.That(lines[lines.Length - 1], Does.Contain("\"complete\":true"));
        } finally { if (File.Exists(path)) File.Delete(path); }
    }
    [Test]
    public void ActiveCaptureCannotWriteAndCapacityCannotExceedBudget()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Drive424PairCapture(0, Drive424PairCapture.MaximumSamples + 1));
        Assert.Throws<InvalidOperationException>(() => new Drive424PairCapture(0).Write("unused", new Drive424PairCapture.Metadata()));
    }
}
#endif
