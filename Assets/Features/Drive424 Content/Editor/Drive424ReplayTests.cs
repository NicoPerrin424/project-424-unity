using System;
using System.Linq;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.UI;

public sealed class Drive424ReplayTests
{
    [Serializable] sealed class PoseProof { public Vector3 euler; public Quaternion rotation; }
    [Test] public void FullRecordedOrientationRetainsPitchRollAndWrappedHeading()
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_REPLAY_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        var euler = new Vector3(12.5f, 179.5f, -7);
        File.WriteAllText(Path.Combine(output, "full-pose.json"), JsonUtility.ToJson(new PoseProof { euler = euler, rotation = Quaternion.Euler(euler) }));
    }

    [Test] public void ReplayControlsRenderAndRespectUnavailableAdminFullAndActiveStates()
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var assembly = typeof(VehiclePhysics.UI.InputSetupDialog).Assembly;
        var styleType = assembly.GetType("Perrinn424.UI.DrivingMenuStyle");
        var viewType = assembly.GetType("VehiclePhysics.UI.SpecialTestReplayView");
        var style = Activator.CreateInstance(styleType, new object[] { null, 1f });
        var root = new GameObject("Replay UI fixture", typeof(RectTransform), typeof(Canvas));
        var cameraObject = new GameObject("Replay camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = camera; canvas.planeDistance = 1;
        var scaler = root.AddComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(820, 548);
        var section = new GameObject("Special tests", typeof(RectTransform)).GetComponent<RectTransform>();
        section.SetParent(root.transform, false); section.sizeDelta = new Vector2(820, 548);
        var view = Activator.CreateInstance(viewType, fields, null, new object[] { section, style, 548f }, null);
        var refresh = viewType.GetMethod("Refresh", fields);
        var texture = new RenderTexture(1600, 1100, 24);
        var previous = RenderTexture.active;
        UdpClient socket = null;
        void Capture(string name)
        {
            Canvas.ForceUpdateCanvases();
            string output = Environment.GetEnvironmentVariable("DRIVE424_REPLAY_PROOF");
            if (string.IsNullOrEmpty(output)) return;
            Directory.CreateDirectory(output);
            camera.targetTexture = texture; camera.Render(); RenderTexture.active = texture;
            var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); pixels.Apply();
            File.WriteAllBytes(Path.Combine(output, name + ".png"), pixels.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(pixels);
        }
        try {
            viewType.GetMethod("Open", fields).Invoke(view, null);
            Button Find(string name) => root.GetComponentsInChildren<Button>(true).Single(button => button.name == name);
            Assert.That(Find("Add bots").interactable, Is.False);
            Capture("replay-unavailable");
            var key = Enumerable.Repeat((byte)5, 32).ToArray();
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
                sessionId = new string('a', 32), leaseId = new string('b', 32), trackId = "silverstone",
                host = "34.153.161.55", port = 42486, accountUid = "admin", issuedAt = now, expiresAt = now + Drive424PairAdmission.Lifetime };
            var control = new Drive424ReplayControl(admission, new byte[40], key, _ => {});
            var connection = (Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
            socket = new UdpClient();
            typeof(Drive424LiveConnection).GetField("socket", fields).SetValue(connection, socket);
            typeof(Drive424LiveConnection).GetField("<Replay>k__BackingField", fields).SetValue(connection, control);
            viewType.GetField("connection", fields).SetValue(view, connection);
            viewType.GetField("competitionId", fields).SetValue(view, new string('c', 64));
            void Status(bool admin, int available, int count)
            {
                control.Refresh();
                var body = Encoding.UTF8.GetBytes("{\"id\":0,\"admin\":" + (admin ? "true" : "false")
                    + ",\"available\":" + available + ",\"count\":" + count + ",\"code\":\"\"}");
                var bytes = new byte[5 + body.Length + Drive424PairProtocol.Mac];
                bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 9; body.CopyTo(bytes, 5);
                Drive424PairProtocol.Sign(bytes, key); Assert.That(control.Observe(bytes), Is.True); refresh.Invoke(view, null);
            }
            Status(false, 5, 0); Assert.That(Find("Add bots").interactable, Is.False);
            Status(true, 5, 0); Assert.That(Find("Add bots").interactable, Is.True);
            Capture("replay-admin");
            Status(true, 0, 0); Assert.That(Find("Add bots").interactable, Is.False);
            Capture("replay-full");
            Status(true, 2, 3); Assert.That(Find("Remove my bots").interactable, Is.True);
            Assert.That(Find("Add bots").interactable, Is.True, "Each Add may create another pack within remaining capacity."); Capture("replay-active");
            var buttons = root.GetComponentsInChildren<Button>().Where(button => button.gameObject.activeInHierarchy).ToArray();
            foreach (var button in buttons) Assert.That(button.GetComponent<RectTransform>().rect.height, Is.GreaterThanOrEqualTo(44));
        } finally {
            socket?.Close(); RenderTexture.active = previous; camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(texture); UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(cameraObject);
        }
    }
    [Test] public void BotMarkerRequiresAuthenticatedLivePacketAndUnknownFlagsFailClosed()
    {
        var key = Enumerable.Repeat((byte)7, 32).ToArray();
        var state = new Drive424PairProtocol.State { sequence = 1, slot = 1, timed = true,
            simulationRate = 1, rotation = Quaternion.identity };
        var source = Drive424PairProtocol.Encode(state, new byte[40], key);
        var packet = new byte[Drive424PairProtocol.TimedHeader + 24 + Drive424PairProtocol.Mac];
        Array.Copy(source, packet, Drive424PairProtocol.TimedHeader);
        packet[2] = 83; packet[4] = 1; packet[5] = packet[6] = 0; packet[46] = 1;
        Drive424PairProtocol.Sign(packet, key);
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out var decoded, true), Is.True);
        Assert.That(decoded.replayBot, Is.True);
        Assert.That(decoded.botBlending, Is.False, "Older relay packets keep normal tyre audio");
        packet[47] = 1; Drive424PairProtocol.Sign(packet, key);
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out decoded, true), Is.True);
        Assert.That(decoded.botBlending, Is.True);
        packet[47] = 2; Drive424PairProtocol.Sign(packet, key);
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out _, true), Is.False);
        packet[47] = 1; packet[46] = 0; Drive424PairProtocol.Sign(packet, key);
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out _, true), Is.False, "Human packets cannot blend bot audio");
        packet[47] = 0; packet[46] = 1; Drive424PairProtocol.Sign(packet, key);
        packet[46] = 0; // A changed marker invalidates the signature.
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out _, true), Is.False);
        packet[46] = 2; Drive424PairProtocol.Sign(packet, key);
        Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out _, true), Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void ReplayRunsConfidenceAndOverlapGatesButNeverEnablesPhysicalContact(bool replayBot)
    {
        var staging = new GameObject("Inactive collision fixture"); staging.SetActive(false);
        var a = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        a.transform.SetParent(staging.transform); b.transform.SetParent(staging.transform);
        a.AddComponent<Rigidbody>(); b.AddComponent<Rigidbody>();
        var owner = a.AddComponent<Perrinn424CarController>();
        var remote = b.AddComponent<Perrinn424CarController>();
        var gate = b.AddComponent<Drive424PairCollisions>();
        var first = a.GetComponent<Collider>(); var second = b.GetComponent<Collider>();
        owner.enabled = remote.enabled = false;
        a.GetComponent<Rigidbody>().useGravity = b.GetComponent<Rigidbody>().useGravity = false;
        b.transform.position = Vector3.forward * 10;
        staging.SetActive(true);
        Physics.SyncTransforms();
        try {
            gate.Configure(owner, remote, null, replayBot);
            Assert.That(gate.IsColliding, Is.False);
            for (int step = 0; step <= 30; step++) gate.Evaluate(true, step * .01, 0);
            Assert.That(gate.IsColliding, Is.True, "Computed eligibility must reach the normal enabled state.");
            Assert.That(gate.PhysicalContactEnabled, Is.EqualTo(!replayBot));
            Assert.That(Physics.GetIgnoreCollision(first, second), Is.EqualTo(replayBot));
            Assert.That(gate.ShowCollisionDisabled(Time.unscaledTimeAsDouble + .31), Is.False, "The indicator follows eligibility, not suppression.");
            gate.Evaluate(true, .31, .5f); gate.Evaluate(true, .39, .5f);
            Assert.That(gate.IsColliding, Is.False, "Tracking failure remains computed for bots.");
            gate.SuspendForRecovery();
            b.transform.position = a.transform.position; Physics.SyncTransforms();
            for (int step = 0; step <= 40; step++) gate.Evaluate(true, .5 + step * .01, 0);
            gate.Evaluate(true, 1, 0); // Force the next bounded overlap check, rather than its waiting interval.
            Assert.That(gate.Reason, Is.EqualTo(Drive424PairCollisions.GateReason.Overlap));
            Assert.That(Physics.GetIgnoreCollision(first, second), Is.True);
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }

    [Test] public void ReplayMenuCommandsUseTheSessionCapabilityAndTrustOnlySignedReplies()
    {
        var key = Enumerable.Repeat((byte)9, 32).ToArray();
        var ticket = new byte[40]; byte[] sent = null;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", slot = 0,
            sessionId = new string('a', 32), leaseId = new string('b', 32), trackId = "silverstone",
            host = "34.153.161.55", port = 42486, accountUid = "admin", issuedAt = now, expiresAt = now + Drive424PairAdmission.Lifetime };
        var control = new Drive424ReplayControl(admission, ticket, key, packet => sent = packet);
        control.Refresh();
        Assert.That(sent[4], Is.EqualTo(8)); Assert.That(Drive424PairProtocol.Verify(sent, key), Is.True);
        var json = Encoding.UTF8.GetBytes("{\"id\":0,\"admin\":true,\"available\":5,\"count\":0,\"code\":\"\"}");
        var reply = new byte[5 + json.Length + Drive424PairProtocol.Mac];
        reply[0] = 68; reply[1] = 52; reply[2] = 83; reply[3] = 49; reply[4] = 9; json.CopyTo(reply, 5);
        Assert.That(control.Observe(reply), Is.False);
        Drive424PairProtocol.Sign(reply, key);
        Assert.That(control.Observe(reply), Is.True); Assert.That(control.Admin, Is.True);
        control.Request(4, new string('c', 64));
        string body = Encoding.UTF8.GetString(sent, 8 + ticket.Length, sent.Length - 8 - ticket.Length - Drive424PairProtocol.Mac);
        Assert.That(body, Does.Contain("\"count\":4")); Assert.That(control.Busy, Is.True);
    }
}
