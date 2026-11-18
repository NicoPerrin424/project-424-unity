using System;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;
using Object = UnityEngine.Object;
public sealed class Drive424VisualStateProtocolTests
{
    static readonly byte[] Key = new byte[32];
    static byte[] Forward(Drive424PairProtocol.State state, bool visual = true) {
        var sample = Drive424PairProtocol.Encode(state, Array.Empty<byte>(), Key, 1, visual);
        int header = visual ? 128 : 120;
        var bytes = new byte[header + 24 + 32]; Array.Copy(sample, bytes, header); bytes[2] = 83;
        Drive424PairProtocol.Sign(bytes, Key); return bytes;
    }
    static Drive424PairProtocol.State Sample() => new Drive424PairProtocol.State {
        sequence = 1, slot = 1, timed = true, rotation = Quaternion.Euler(12, 40, -9), simulationRate = 1,
        rearLightMode = Drive424PairProtocol.RearLightMode.Flashing, rearLightPhase = .08f, hasDrsAngle = true, drsAngle = -73.5f
    };
    [Test] public void RoundTripPreservesVisualOutputsAndLegacyIsUnknown() {
        var bytes = Forward(Sample());
        Assert.That(Drive424PairProtocol.Decode(bytes, Key, 0, out var decoded, true), Is.True);
        Assert.That(decoded.rearLightMode, Is.EqualTo(Drive424PairProtocol.RearLightMode.Flashing));
        Assert.That(decoded.rearLightPhase, Is.EqualTo(.08f).Within(.00001));
        Assert.That(decoded.hasDrsAngle, Is.True); Assert.That(decoded.drsAngle, Is.EqualTo(-73.5f));
        Assert.That(Drive424PairProtocol.Decode(Forward(Sample(), false), Key, 0, out decoded, true), Is.True);
        Assert.That(decoded.rearLightMode, Is.EqualTo(Drive424PairProtocol.RearLightMode.Unknown)); Assert.That(decoded.hasDrsAngle, Is.False);
        bytes[120] ^= 1; Assert.That(Drive424PairProtocol.Decode(bytes, Key, 0, out _, true), Is.False);
    }
    [TestCase(120, 4)] [TestCase(121, 2)]
    public void InvalidFlagsAreRejected(int offset, byte value) {
        var bytes = Forward(Sample()); bytes[offset] = value; Drive424PairProtocol.Sign(bytes, Key);
        Assert.That(Drive424PairProtocol.Decode(bytes, Key, 0, out _, true), Is.False);
    }
    [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)] [TestCase(181f)]
    public void InvalidDrsAngleIsRejected(float angle) {
        var state = Sample(); state.drsAngle = angle;
        Assert.That(Drive424PairProtocol.Decode(Forward(state), Key, 0, out _, true), Is.False);
    }
    [Test] public void CaptureUsesLampOutputAndActualDrsTransformRatherThanDriverInputs() {
        var source = new GameObject("Inactive visual sample"); source.SetActive(false);
        var lamp = new GameObject("lamp"); lamp.transform.parent = source.transform;
        try {
            var car = source.AddComponent<Perrinn424CarController>();
            var lights = source.AddComponent<Perrinn424CollisionWarningLights>(); lights.lamps = new[] { lamp.AddComponent<MeshRenderer>() };
            var aero = source.AddComponent<Perrinn424Aerodynamics>(); aero.drsFlap = lamp.transform;
            aero.drsFlap.localRotation = Quaternion.Euler(-42, 0, 0);
            var capture = new Drive424LiveVisualState(); var state = default(Drive424PairProtocol.State);
            capture.Capture(car, 1, ref state);
            Assert.That(state.hasDrsAngle, Is.True); Assert.That(state.drsAngle, Is.EqualTo(-42).Within(.001));
            Assert.That(state.rearLightMode, Is.EqualTo(Drive424PairProtocol.RearLightMode.Off));
        } finally { Object.DestroyImmediate(source); }
    }
    [Test] public void LiveTransportFallsBackUntilASignedCapabilityReplyArrives() {
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var server = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        server.Client.ReceiveTimeout = 1000;
        var client = new System.Net.Sockets.UdpClient(); client.Connect((System.Net.IPEndPoint)server.Client.LocalEndPoint);
        var connection = (Drive424LiveConnection)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
        void Set(string name, object value) => typeof(Drive424LiveConnection).GetField(name, flags).SetValue(connection, value);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Set("admission", new Drive424PairAdmission { version = 1, protocol = "D4S1", slot = 0, accountUid = "synthetic",
            leaseId = new string('a', 32), sessionId = new string('b', 32), trackId = "le-mans", host = "34.153.161.55", port = 42486,
            issuedAt = utc, expiresAt = utc + 60000 });
        Set("key", Key); Set("ticket", new byte[40]); Set("encryptedAppearance", Array.Empty<byte>());
        Set("peers", new Drive424PairClient[5]); Set("socket", client); Set("nextSend", double.MaxValue);
        Set("lastAuthority", Drive424PairClient.Now);
        var send = typeof(Drive424LiveConnection).GetMethod("Send", flags);
        System.Net.IPEndPoint endpoint = null;
        try {
            double now = Drive424PairClient.Now;
            send.Invoke(connection, new object[] { Sample(), now, false }); var first = server.Receive(ref endpoint);
            Assert.That(first[45], Is.EqualTo(2));
            send.Invoke(connection, new object[] { Sample(), now + .05, false }); var fallback = server.Receive(ref endpoint);
            Assert.That(fallback[45], Is.EqualTo(1));
            var pulse = new byte[42]; pulse[0] = 68; pulse[1] = 52; pulse[2] = 83; pulse[3] = 49; pulse[4] = 3; pulse[9] = 2;
            Array.Copy(fallback, 7, pulse, 5, 4); Drive424PairProtocol.Sign(pulse, Key);
            var forged = (byte[])pulse.Clone(); forged[10] ^= 1;
            server.Send(forged, forged.Length, endpoint);
            Assert.That(System.Threading.SpinWait.SpinUntil(() => client.Available > 0, 1000), Is.True); connection.Step(null);
            send.Invoke(connection, new object[] { Sample(), now + .1, false });
            Assert.That(server.Receive(ref endpoint)[45], Is.EqualTo(1), "unauthenticated reply cannot switch layouts");
            server.Send(pulse, pulse.Length, endpoint);
            Assert.That(System.Threading.SpinWait.SpinUntil(() => client.Available > 0, 1000), Is.True); connection.Step(null);
            send.Invoke(connection, new object[] { Sample(), now + .15, false });
            Assert.That(server.Receive(ref endpoint)[45], Is.EqualTo(2));
        } finally { Set("socket", null); client.Close(); server.Close(); }
    }

}
