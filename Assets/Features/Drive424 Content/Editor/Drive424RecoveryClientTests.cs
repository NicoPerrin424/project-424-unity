using System;
using System.Collections.Generic;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using NUnit.Framework;
using Perrinn.Drive424;

public sealed class Drive424RecoveryClientTests
{
    static Drive424PairAdmission Admission()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new Drive424PairAdmission { version = 1, protocol = "D4S1", slot = 0, accountUid = "driver",
            trackId = "silverstone", sessionId = new string('b', 32), leaseId = new string('c', 32),
            issuedAt = now, expiresAt = now + 3600000, host = "34.153.161.55", port = 42486,
            recovery = new Drive424RecoveryPermission { version = 1, id = new string('a', 32), token = new string('a', 100), expiresAt = now + 3600000 } };
    }
    [Test] public void RecoveryIsSingleFlightBacksOffAndReusesTheRequestAfterAnUnknownOutcome()
    {
        var original = Admission();
        var pending = new TaskCompletionSource<Drive424RecoveryClient.Reply>();
        var requests = new List<string>();
        var client = new Drive424RecoveryClient(original, (action, id, token) => {
            Assert.That(action, Is.EqualTo("recover")); Assert.That(token, Is.EqualTo(original.recovery.token));
            requests.Add(id); return pending.Task;
        }, 0);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        client.Poll(0, utc, out _);
        for (int frame = 1; frame < 100; frame++) client.Poll(frame / 60d, utc, out _);
        Assert.That(requests.Count, Is.EqualTo(1));
        pending.SetException(new TimeoutException()); client.Poll(2, utc, out _);
        pending = new TaskCompletionSource<Drive424RecoveryClient.Reply>();
        client.Poll(31, utc, out _); Assert.That(requests.Count, Is.EqualTo(1));
        client.Poll(32, utc, out _); Assert.That(requests.Count, Is.EqualTo(2));
        Assert.That(requests[1], Is.EqualTo(requests[0]));
        var next = Admission(); next.recovery = original.recovery; next.expiresAt = original.expiresAt;
        pending.SetResult(new Drive424RecoveryClient.Reply { status = "ready", admission = next });
        Assert.That(client.Poll(33, utc, out var recovered), Is.True);
        Assert.That(recovered, Is.SameAs(next)); Assert.That(client.Rejoins, Is.EqualTo(1));
    }
    [Test] public void RecoveryRejectsAnotherAccountAndCannotReviveAfterExitOrExpiry()
    {
        var original = Admission(); var other = Admission(); other.accountUid = "other"; other.recovery = original.recovery;
        var client = new Drive424RecoveryClient(original, (_, __, ___) => Task.FromResult(
            new Drive424RecoveryClient.Reply { status = "ready", admission = other }), 0);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        client.Poll(0, utc, out _); Assert.That(client.Poll(1, utc, out _), Is.False); Assert.That(client.Terminal, Is.True);
        var pending = new TaskCompletionSource<Drive424RecoveryClient.Reply>(); var close = 0;
        var cancelled = new Drive424RecoveryClient(original, (action, _, __) => {
            if (action == "close") { close++; return Task.FromResult(new Drive424RecoveryClient.Reply { status = "closed" }); }
            return pending.Task;
        }, 0);
        cancelled.Poll(0, utc, out _); cancelled.Close(); cancelled.Close();
        pending.SetResult(new Drive424RecoveryClient.Reply { status = "ready", admission = original });
        Assert.That(cancelled.Poll(1, utc, out _), Is.False); Assert.That(close, Is.EqualTo(1));
        var expired = new Drive424RecoveryClient(original, (_, __, ___) => throw new Exception("Expired permission made a request"), 0);
        Assert.That(expired.Poll(3601, utc, out _), Is.False); Assert.That(expired.Terminal, Is.True);
    }
    static FieldInfo Field(string name) => typeof(Drive424LiveConnection).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
    static void Redirect(Drive424LiveConnection connection, int port)
    {
        ((UdpClient)Field("socket").GetValue(connection))?.Close();
        var local = new UdpClient(); local.Connect(IPAddress.Loopback, port);
        Field("socket").SetValue(connection, local);
    }
    [Test] public void ReadmissionRotatesTheLeaseWithoutResettingTheOriginalPacketBudget()
    {
        var original = Admission(); original.key = Convert.ToBase64String(new byte[32]);
        original.ticket = Convert.ToBase64String(new byte[64]);
        var next = Admission(); next.slot = 3; next.leaseId = new string('d', 32);
        next.key = Convert.ToBase64String(new byte[32]); next.ticket = Convert.ToBase64String(new byte[64]);
        next.recovery = original.recovery; next.expiresAt = original.expiresAt;
        var client = new Drive424RecoveryClient(original, (action, _, __) => Task.FromResult(
            new Drive424RecoveryClient.Reply { status = action == "close" ? "closed" : "ready", admission = next }), Drive424PairClient.Now);
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var connection = new Drive424LiveConnection(original, "Driver", "blue")) {
            int port = ((IPEndPoint)receiver.Client.LocalEndPoint).Port;
            Redirect(connection, port); Field("recoveryClient").SetValue(connection, client);
            Field("sent").SetValue(connection, 37);
            byte[] oldKey = (byte[])Field("key").GetValue(connection);
            typeof(Drive424LiveConnection).GetMethod("BeginRecovery", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(connection, null);
            Assert.That(connection.Running, Is.True); Assert.That(connection.Phase, Is.EqualTo("reconnecting"));
            Assert.That(oldKey, Is.All.Zero); Assert.That((int)Field("sent").GetValue(connection), Is.EqualTo(38));
            // Neither recovery step needs or replaces the local car.
            connection.Step(null); connection.Step(null);
            Redirect(connection, port);
            Assert.That(connection.Running, Is.True); Assert.That(connection.Slot, Is.EqualTo(3));
            Assert.That(connection.LeaseVersion, Is.EqualTo(2));
            Assert.That((int)Field("sent").GetValue(connection), Is.EqualTo(38));
            var owner = new UnityEngine.GameObject("Recovery car fixture"); owner.SetActive(false);
            try {
                var car = owner.AddComponent<Perrinn424CarController>();
                var race = new Drive424RaceStart(car, connection, null);
                race.Abort(true); Assert.That(connection.Running, Is.True, "stale race timing must not dispose the connection");
                race.Release();
            } finally { UnityEngine.Object.DestroyImmediate(owner); }
        }
    }

}
