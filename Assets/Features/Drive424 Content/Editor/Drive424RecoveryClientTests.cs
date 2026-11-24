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


    [Test] public void ManualLeaveIgnoresLateRecoveryAndStaysSoloUntilAnExplicitJoin()
    {
        var original = Admission(); double now = Drive424PairClient.Now;
        var late = new TaskCompletionSource<Drive424RecoveryClient.Reply>();
        var requests = new List<string>();
        var client = new Drive424RecoveryClient(original, (action, id, token) => {
            requests.Add(action);
            return action == "recover" ? late.Task : Task.FromResult(new Drive424RecoveryClient.Reply {
                status = action == "leave" ? "solo" : action == "join" ? "ready" : "closed", admission = original });
        }, now);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        client.Poll(now, utc, out _);
        Assert.That(client.Leave(), Is.True);
        late.SetResult(new Drive424RecoveryClient.Reply { status = "ready", admission = original });
        Assert.That(client.Poll(now + 1, utc, out _), Is.False);
        client.Poll(now + 2, utc, out _);
        for (int i = 0; i < 100; i++) client.Poll(now + 3 + i, utc, out _);
        Assert.That(client.Suspended, Is.True); Assert.That(client.Rejoins, Is.Zero);
        Assert.That(requests, Is.EqualTo(new[] { "recover", "leave" }));
        Assert.That(client.Join(), Is.True);
        client.Poll(now + 104, utc, out _);
        Assert.That(client.Poll(now + 105, utc, out var admission), Is.True);
        Assert.That(admission, Is.SameAs(original)); Assert.That(client.Suspended, Is.False);
        client.Close();
    }

    [Test] public void LeavingDuringManualJoinDiscardsItsLateAdmission()
    {
        var original = Admission(); double now = Drive424PairClient.Now;
        var late = new TaskCompletionSource<Drive424RecoveryClient.Reply>();
        var client = new Drive424RecoveryClient(original, (action, id, token) => action == "join" ? late.Task
            : Task.FromResult(new Drive424RecoveryClient.Reply {status = action == "leave" ? "solo" : "closed"}), now);
        long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        client.Leave(); client.Poll(now, utc, out _); client.Poll(now + 1, utc, out _);
        client.Join(); client.Poll(now + 2, utc, out _);
        Assert.That(client.Leave(), Is.True);
        late.SetResult(new Drive424RecoveryClient.Reply {status = "ready", admission = original});
        client.Poll(now + 3, utc, out _); client.Poll(now + 4, utc, out _);
        Assert.That(client.Suspended, Is.True); Assert.That(client.Rejoins, Is.Zero);
        client.Close();
    }

    [Test] public void SessionCountsAreSingleFlightThrottledAndDiscardedOnMenuClose()
    {
        var original = Admission(); double now = Drive424PairClient.Now;
        var pending = new TaskCompletionSource<Drive424RecoveryClient.Reply>(); int requests = 0;
        var client = new Drive424RecoveryClient(original, (action, id, token) => {
            if (action == "close") return Task.FromResult(new Drive424RecoveryClient.Reply {status = "closed"});
            Assert.That(action, Is.EqualTo("status")); requests++; return pending.Task;
        }, now);
        client.PollStatus(true, now);
        client.PollStatus(true, now + 1);
        Assert.That(requests, Is.EqualTo(1));
        pending.SetResult(new Drive424RecoveryClient.Reply {status = "status", session = new Drive424RecoveryClient.SessionInfo {
            counts = new Drive424RecoveryClient.Counts {silverstone = 2, leMans = 3}}});
        client.PollStatus(true, now + 2);
        Assert.That(client.StatusKnown, Is.True); Assert.That(client.Session.counts.leMans, Is.EqualTo(3));
        client.PollStatus(true, now + 14); Assert.That(requests, Is.EqualTo(1));
        pending = new TaskCompletionSource<Drive424RecoveryClient.Reply>();
        client.PollStatus(true, now + 15); Assert.That(requests, Is.EqualTo(2));
        client.PollStatus(false, now + 16);
        pending.SetResult(new Drive424RecoveryClient.Reply {status = "status", session = new Drive424RecoveryClient.SessionInfo {
            counts = new Drive424RecoveryClient.Counts {silverstone = 9}}});
        client.PollStatus(false, now + 17);
        Assert.That(client.StatusKnown, Is.False); Assert.That(client.Session, Is.Null);
        client.PollStatus(true, now + 18); Assert.That(requests, Is.EqualTo(2));
        client.Close();
    }

    [Test] public void SessionStatusFailureClearsCountsAndTheDriveRequestBudgetIsFinite()
    {
        var original = Admission(); double now = Drive424PairClient.Now; int requests = 0;
        var client = new Drive424RecoveryClient(original, (action, id, token) => {
            requests++; return Task.FromResult(new Drive424RecoveryClient.Reply {status = "retry"});
        }, now);
        typeof(Drive424RecoveryClient).GetField("statusRequests", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client, 1919);
        client.PollStatus(true, now); client.PollStatus(true, now + 1); client.PollStatus(true, now + 16);
        Assert.That(requests, Is.EqualTo(1)); Assert.That(client.StatusKnown, Is.False);
        Assert.That(new Drive424RecoveryClient.Counts {silverstone = int.MaxValue, leMans = int.MaxValue}.Valid, Is.False);
        client.Close();
    }

    [Test] public void ManualSoloReleasesRealTimeAndRejoinLocksTimeBeforeAdmission()
    {
        var original = Admission(); original.key = Convert.ToBase64String(new byte[32]);
        original.ticket = Convert.ToBase64String(new byte[64]);
        var client = new Drive424RecoveryClient(original, (action, id, token) => Task.FromResult(
            new Drive424RecoveryClient.Reply {status = action == "leave" ? "solo" : "closed"}), Drive424PairClient.Now);
        using (var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        using (var connection = new Drive424LiveConnection(original, "Driver", "blue")) {
            Redirect(connection, ((IPEndPoint)receiver.Client.LocalEndPoint).Port);
            Field("recoveryClient").SetValue(connection, client);
            Assert.That(connection.LeaveSession(), Is.True);
            Assert.That(connection.Running, Is.False); Assert.That(connection.Alive, Is.True);
            Assert.That(connection.AutopilotAllowed, Is.True);
            Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.False);
            UnityEngine.Time.timeScale = .3f;
            connection.Step(null); connection.Step(null);
            Assert.That(UnityEngine.Time.timeScale, Is.EqualTo(.3f));
            Assert.That(connection.JoinSession(), Is.True);
            Assert.That(connection.Running, Is.True); Assert.That(connection.Phase, Is.EqualTo("reconnecting"));
            Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.True);
            Assert.That(UnityEngine.Time.timeScale, Is.EqualTo(1));
            Assert.That(connection.AutopilotAllowed, Is.False);
        }
        Assert.That(Perrinn424.Utilities.TimeScaleController.IsRealTimeRequired, Is.False);
    }

    [Test] public void FinalLeaveRemainsAvailableAtTheOrderedControlCeiling()
    {
        var original = Admission(); double now = Drive424PairClient.Now;
        var client = new Drive424RecoveryClient(original, (action, id, token) => System.Threading.Tasks.Task.FromResult(
            new Drive424RecoveryClient.Reply {status = action == "leave" ? "solo" : "closed"}), now);
        typeof(Drive424RecoveryClient).GetField("controlSequence", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(client, 200);
        Assert.That(client.Leave(), Is.True);
        long utc = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        client.Poll(now, utc, out _); client.Poll(now + 1, utc, out _);
        Assert.That(client.Suspended, Is.True); Assert.That(client.Join(), Is.False);
        client.Close();
    }
}
