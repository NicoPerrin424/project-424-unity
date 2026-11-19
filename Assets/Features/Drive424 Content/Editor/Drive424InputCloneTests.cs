#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections;
using Perrinn424.AutopilotSystem;
using UnityEngine.TestTools;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Perrinn.Drive424;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
using Perrinn.Drive424.Editor;

public sealed class Drive424InputCloneTests
{
    static readonly byte[] Ticket = Enumerable.Repeat((byte)9, 100).ToArray();
    static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    [TestCase("Assets/Scenes/424 Nordschleife Scene.unity", 0)]
    [TestCase("Assets/Scenes/424 Silverstone Scene.unity", 1)]
    [TestCase("Assets/Scenes/424 Le Mans Scene.unity", 2)]
    [TestCase("Assets/Scenes/424 Sandbox Scene.unity", -1)]
    [TestCase("Assets/Other/424 Le Mans Scene.unity", -1)]
    [TestCase("", -1)]
    [TestCase(null, -1)]
    public void TrackDetectionRecognizesOnlySupportedCircuitScenes(string path, int expected)
    {
        Assert.That(Drive424InputCloneWindow.DetectTrack(path), Is.EqualTo(expected));
    }

    [Test]
    public void ControlsAndPoseRoundTripExactlyAndRejectReflectionTamperingAndBounds()
    {
        var state = new Drive424InputProtocol.State { sequence = 37, sentAt = 100.25, steer = -1234,
            throttle = 8765, brake = 4321, gear = Drive424InputProtocol.Gear.Drive, lift = true,
            position = new Vector3(1234.25f, -3.5f, 9999), heading = -179.5f };
        var request = Drive424InputProtocol.Encode(state, Ticket, Key);
        Assert.That(request.Length, Is.EqualTo(44 + Ticket.Length + 32));
        Assert.That(Drive424InputProtocol.Decode(request, Ticket, Key, out _), Is.False);
        var reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
        Assert.That(Drive424InputProtocol.Decode(reply, Ticket, Key, out var decoded), Is.True);
        Assert.That(decoded.steer, Is.EqualTo(state.steer)); Assert.That(decoded.throttle, Is.EqualTo(state.throttle));
        Assert.That(decoded.brake, Is.EqualTo(state.brake)); Assert.That(decoded.gear, Is.EqualTo(state.gear));
        Assert.That(decoded.lift, Is.True); Assert.That(decoded.sentAt, Is.EqualTo(state.sentAt));
        Assert.That(decoded.position, Is.EqualTo(state.position)); Assert.That(decoded.heading, Is.EqualTo(state.heading));
        reply[19] ^= 1; Assert.That(Drive424InputProtocol.Decode(reply, Ticket, Key, out _), Is.False);
        state.throttle = 10001; Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.throttle = 0; state.heading = 180.01f;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.heading = 0; state.position.x = float.NaN;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.position = Vector3.zero; state.sentAt = double.NaN;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
    }
    [Test]
    public void ClientNeedsAnExactAuthenticatedEchoAndPreservesSequenceAcrossReopen()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            var session = new Drive424EchoAdmission { host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
                ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key) };
            using (var client = new Drive424InputClient(session, false)) {
                Assert.That(client.Start(), Is.True);
                var state = new Drive424InputProtocol.State { throttle = 8765, steer = -1234, gear = Drive424InputProtocol.Gear.Drive,
                    position = new Vector3(12,3,-5), heading = 179 };
                client.Step(state, false);
                Assert.That(client.HasSnapshot, Is.False, "Sending controls alone must never drive the clone");
                IPEndPoint peer = null; var request = relay.Receive(ref peer);
                state.sequence = BitConverter.ToUInt32(request, 7); state.sentAt = BitConverter.ToDouble(request, 11);
                var altered = state; altered.throttle = 1000;
                var reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer); Thread.Sleep(10); client.Step(state, true);
                Assert.That(client.HasSnapshot, Is.False, "Even signed controls must match the sent sample");
                altered = state; altered.position.x += 1;
                reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer); Thread.Sleep(10); client.Step(state, true);
                Assert.That(client.HasSnapshot, Is.False, "Even signed reference poses must match the sent sample");
                reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.HasSnapshot, Is.True); Assert.That(client.Latest.throttle, Is.EqualTo(8765));
                Assert.That(client.Latest.steer, Is.EqualTo(-1234));
                Assert.That(client.Latest.position, Is.EqualTo(state.position)); Assert.That(client.Latest.heading, Is.EqualTo(179));
                client.Stop(); var stop = relay.Receive(ref peer); Assert.That(stop[4], Is.EqualTo(2));
                Assert.That(client.HasSnapshot, Is.False); Assert.That(client.Running, Is.False);
                Assert.That(client.Start(), Is.True); client.Step(state, false);
                var reopened = relay.Receive(ref peer);
                Assert.That(BitConverter.ToUInt32(reopened, 7), Is.GreaterThan(BitConverter.ToUInt32(stop, 7)));
            }
        }
    }

    [Test]
    public void ClientUsesFixedTwentyHertzWithoutCatchupOrSnapshotLoss()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            var session = new Drive424EchoAdmission {
                host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
                ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key)
            };
            using (var client = new Drive424InputClient(session, false)) {
                Assert.That(client.Start(), Is.True);
                var controls = new Drive424InputProtocol.State { throttle = 5000 };
                client.Step(controls, false);
                IPEndPoint peer = null;
                byte[] first = relay.Receive(ref peer);
                var sent = controls;
                sent.sequence = BitConverter.ToUInt32(first, 7); sent.sentAt = BitConverter.ToDouble(first, 11);
                byte[] reply = Drive424InputProtocol.Encode(sent, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { client.Step(controls, true); Thread.Sleep(1); }
                Assert.That(client.HasSnapshot, Is.True);
                uint previous = sent.sequence; double previousTime = sent.sentAt;
                for (int i = 0; i < 3; i++) {
                    Assert.That(client.Frequency, Is.EqualTo(20));
                    Assert.That(client.Running, Is.True); Assert.That(client.Latest.sequence, Is.EqualTo(sent.sequence));
                    until = Drive424InputClient.Now + 1;
                    while (relay.Available == 0 && Drive424InputClient.Now < until) { client.Step(controls, false); Thread.Sleep(1); }
                    Assert.That(relay.Available, Is.GreaterThan(0));
                    byte[] next = relay.Receive(ref peer);
                    var sample = new Drive424InputProtocol.State {
                        sequence = BitConverter.ToUInt32(next, 7), sentAt = BitConverter.ToDouble(next, 11)
                    };
                    Assert.That(sample.sequence, Is.EqualTo(previous + 1), "Same session and no catch-up burst");
                    Assert.That(sample.sentAt - previousTime, Is.GreaterThanOrEqualTo(1d / client.Frequency - .0001));
                    previous = sample.sequence; previousTime = sample.sentAt;
                    Assert.That(client.HasSnapshot, Is.True);
                }
                Assert.That(client.Frequency, Is.EqualTo(20));
            }
        }
    }

    [Test]
    public void VelocityPacketsRoundTripBothHorizontalComponentsAndBindThemToTheMac()
    {
        var state = new Drive424InputProtocol.State { sequence = 1, sentAt = 10, hasHorizontalVelocity = true,
            position = new Vector3(5, 7, 9), heading = 32, horizontalVelocity = new Vector2(80, -12) };
        var bytes = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
        Assert.That(bytes.Length, Is.EqualTo(52 + Ticket.Length + 32));
        Assert.That(Drive424InputProtocol.Decode(bytes, Ticket, Key, out var decoded), Is.True);
        Assert.That(decoded.hasHorizontalVelocity, Is.True);
        Assert.That(decoded.horizontalVelocity, Is.EqualTo(state.horizontalVelocity));
        Assert.That(decoded.position, Is.EqualTo(state.position));
        bytes[44] ^= 1; Assert.That(Drive424InputProtocol.Decode(bytes, Ticket, Key, out _), Is.False);
        state.horizontalVelocity = new Vector2(float.NaN, 0);
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.horizontalVelocity = new Vector2(120, 120);
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
    }
    static Drive424EchoAdmission VelocityAdmission(UdpClient relay) => new Drive424EchoAdmission {
        host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
        expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
        ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key)
    };
    [Test]
    public void NegotiatedVelocityMustMatchTheOriginalAuthenticatedSampleExactly()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                Assert.That(client.Start(), Is.True);
                var state = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(30, -4) };
                client.Step(state, false); IPEndPoint peer = null; var request = relay.Receive(ref peer);
                Assert.That(request[3], Is.EqualTo(51)); state.hasHorizontalVelocity = true;
                state.sequence = BitConverter.ToUInt32(request, 7); state.sentAt = BitConverter.ToDouble(request, 11);
                var altered = state; altered.horizontalVelocity.x += 1;
                var reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                Thread.Sleep(10); client.Step(state, true); Assert.That(client.HasSnapshot, Is.False);
                reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.Latest.hasHorizontalVelocity, Is.True);
                Assert.That(client.Latest.horizontalVelocity, Is.EqualTo(state.horizontalVelocity));
            }
        }
    }
    [Test]
    public void OldServerFallbackStopsAfterFourVelocityProbesAndKeepsNormalCadence()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                Assert.That(client.Start(), Is.True); IPEndPoint peer = null;
                var state = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(20, 1) };
                for (int i = 0; i < 4; i++) {
                    if (i > 0) Thread.Sleep(55);
                    client.Step(state, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(51));
                }
                client.Step(state, false); Assert.That(relay.Available, Is.Zero);
                Thread.Sleep(120); client.Step(state, false); var legacy = relay.Receive(ref peer);
                Assert.That(legacy[3], Is.EqualTo(50));
                state.sequence = BitConverter.ToUInt32(legacy, 7); state.sentAt = BitConverter.ToDouble(legacy, 11);
                var reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.HasSnapshot, Is.True); Assert.That(client.Latest.hasHorizontalVelocity, Is.False);
                Thread.Sleep(55); client.Step(state, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(50));
            }
        }
    }

    [Test]
    public void ProbeDeadlineExpiresAfterAStalledFrameAndInvalidVelocityStopsCleanly()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000; IPEndPoint peer = null;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                client.Start(); client.Step(default, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(51));
                Thread.Sleep(270); client.Step(default, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(50));
            }
            while (relay.Available > 0) relay.Receive(ref peer);
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                client.Start(); var bad = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(float.NaN, 0) };
                Assert.DoesNotThrow(() => client.Step(bad, false));
                Assert.That(client.Running, Is.False); Assert.That(client.HasSnapshot, Is.False);
                Assert.That(relay.Available, Is.Zero);
            }
        }
    }

}
public sealed class Drive424CloneSteeringTests
{
    [UnitySetUp]
    public IEnumerator EnterPlayMode() { yield return new EnterPlayMode(); }
    [UnityTearDown]
    public IEnumerator ExitPlayMode() { if (Application.isPlaying) yield return new ExitPlayMode(); }

}
#endif
