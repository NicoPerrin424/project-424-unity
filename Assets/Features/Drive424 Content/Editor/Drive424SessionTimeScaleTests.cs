using System;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.Utilities;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424SessionTimeScaleTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    GameObject root;
    float originalScale;
    [SetUp] public void SaveScale() => originalScale = Time.timeScale;
    [TearDown] public void Cleanup()
    {
        DestroyController();
        Time.timeScale = originalScale;
        Assert.That(TimeScaleController.IsRealTimeRequired, Is.False);
    }
    TimeScaleController Controller()
    {
        root = new GameObject("Time controller test"); root.SetActive(false);
        var controller = root.AddComponent<TimeScaleController>();
        typeof(TimeScaleController).GetField("timeScales", Hidden).SetValue(controller, new float[] {0, .1f, .3f, 1, 2, 5, 10});
        root.SetActive(true);
        // Ordinary MonoBehaviours do not receive runtime enable callbacks in EditMode.
        if (typeof(TimeScaleController).GetField("timeScalesIterator", Hidden).GetValue(controller) == null)
            typeof(TimeScaleController).GetMethod("OnEnable", Hidden).Invoke(controller, null);
        return controller;
    }
    void DestroyController()
    {
        if (!root) return;
        typeof(TimeScaleController).GetMethod("OnDisable", Hidden).Invoke(root.GetComponent<TimeScaleController>(), null);
        Object.DestroyImmediate(root); root = null;
    }
    static void Change(TimeScaleController controller, bool faster) => typeof(TimeScaleController)
        .GetMethod(faster ? "NextTimeScale" : "PreviousTimeScale", Hidden).Invoke(controller, null);
    static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Hidden).SetValue(owner, value);

    [TestCase(false)] [TestCase(true)]
    public void JoiningForcesRealTimeAndBlocksSpeedShortcutsUntilDisconnect(bool faster)
    {
        var controller = Controller(); Change(controller, faster);
        float notified = -1; controller.onTimeScaleChanged += value => notified = value;
        using (TimeScaleController.RequireRealTime()) {
            Assert.That(controller.IsRealTime, Is.True);
            Assert.That(notified, Is.EqualTo(1), "Audio/display must receive the corrected selection.");
            for (int i = 0; i < 20; i++) {
                Change(controller, i % 2 == 0);
                Assert.That(Time.timeScale, Is.EqualTo(1));
                Assert.That(controller.TimeScale, Is.EqualTo(1));
            }
            Time.timeScale = 0;
            typeof(TimeScaleController).GetMethod("LateUpdate", Hidden).Invoke(controller, null);
            Assert.That(Time.timeScale, Is.EqualTo(1));
        }
        Assert.That(Time.timeScale, Is.EqualTo(1), "Disconnect must not restore stale playback speed.");
        Change(controller, false); Assert.That(Time.timeScale, Is.EqualTo(.3f));
    }
    [Test] public void LocksSurviveControllerReplacementAndEveryOwnerMustRelease()
    {
        Controller();
        using var first = TimeScaleController.RequireRealTime();
        using var second = TimeScaleController.RequireRealTime();
        DestroyController();
        var replacement = Controller();
        first.Dispose(); first.Dispose(); Change(replacement, true);
        Assert.That(TimeScaleController.IsRealTimeRequired, Is.True);
        Assert.That(Time.timeScale, Is.EqualTo(1));
        second.Dispose(); Change(replacement, true);
        Assert.That(Time.timeScale, Is.EqualTo(2));
    }
    [Test] public void SingleCarEditorEchoDoesNotLockSoloSpeed()
    {
        var controller = Controller(); Change(controller, false);
        using (var echo = Drive424LiveConnection.CreateEditorEcho()) {
            Assert.That(TimeScaleController.IsRealTimeRequired, Is.False);
            Assert.That(Time.timeScale, Is.EqualTo(.3f));
            Change(controller, false); Assert.That(Time.timeScale, Is.EqualTo(.1f));
        }
        Assert.That(Time.timeScale, Is.EqualTo(.1f));
    }
    static Drive424LiveConnection Live(Drive424RecoveryClient recovery = null)
    {
        // No socket is opened and no packet is sent by these lifecycle tests.
        var live = (Drive424LiveConnection)FormatterServices.GetUninitializedObject(typeof(Drive424LiveConnection));
        Set(live, "peers", new Drive424PairClient[Drive424LiveConnection.Capacity]);
        Set(live, "recoveryClient", recovery);
        Set(live, "realTimeLease", TimeScaleController.RequireRealTime());
        return live;
    }
    [Test] public void DisposingEitherTransportReleasesTheLockWithoutASocket()
    {
        using (var live = Live()) { live.Dispose(); live.Dispose(); Assert.That(TimeScaleController.IsRealTimeRequired, Is.False); }
        using var pair = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        Set(pair, "realTimeLease", TimeScaleController.RequireRealTime());
        pair.Dispose(); pair.Dispose(); Assert.That(TimeScaleController.IsRealTimeRequired, Is.False);
    }
    [Test] public void ReconnectionKeepsRealTimeUntilDisposed()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version = 1, protocol = "D4S1", slot = 0,
            host = "34.153.161.55", port = 42486, accountUid = "test-driver", trackId = "silverstone",
            sessionId = new string('a', 32), leaseId = new string('b', 32), issuedAt = now,
            expiresAt = now + Drive424PairAdmission.Lifetime,
            recovery = new Drive424RecoveryPermission {version = 1, id = new string('c', 32), token = new string('d', 80),
                expiresAt = now + Drive424PairAdmission.Lifetime}};
        var recovery = new Drive424RecoveryClient(admission, (action, id, token) =>
            Task.FromResult(new Drive424RecoveryClient.Reply {status = "closed"}));
        using var live = Live(recovery);
        typeof(Drive424LiveConnection).GetMethod("BeginRecovery", Hidden).Invoke(live, null);
        Assert.That(live.Running, Is.True);
        Time.timeScale = .1f; TimeScaleController.EnforceRealTime();
        Assert.That(Time.timeScale, Is.EqualTo(1));
        Assert.That(TimeScaleController.IsRealTimeRequired, Is.True);
    }
    [Test] public void TerminalConnectionFailureReleasesTheLock()
    {
        using var live = Live();
        typeof(Drive424LiveConnection).GetMethod("BeginRecovery", Hidden).Invoke(live, null);
        Assert.That(live.Running, Is.False); Assert.That(TimeScaleController.IsRealTimeRequired, Is.False);
    }
    [Test] public void RejectedAdmissionsCannotLockSoloDriving()
    {
        Time.timeScale = .3f;
        Assert.Throws<InvalidOperationException>(() => new Drive424LiveConnection(new Drive424PairAdmission(), "", "white"));
        Assert.Throws<InvalidOperationException>(() => new Drive424PairClient(new Drive424PairAdmission()));
        Assert.That(TimeScaleController.IsRealTimeRequired, Is.False); Assert.That(Time.timeScale, Is.EqualTo(.3f));
    }

    [TestCase(false)] [TestCase(true)]
    public void SuccessfulTransportConstructionOwnsRealTimeBeforeAnyPeerArrives(bool liveSession)
    {
        var controller = Controller(); Change(controller, false);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),version = 1, protocol = liveSession ? "D4S1" : "D4P1",
            slot = 0, host = "34.153.161.55", port = 42486, accountUid = "test-driver", trackId = "silverstone",
            sessionId = new string('a', 32), leaseId = new string('b', 32), issuedAt = now,
            expiresAt = now + Drive424PairAdmission.Lifetime,
            key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[128])};
        IDisposable connection = null;
        try {
            // UDP Connect only selects a destination. Do not step/send either transport.
            connection = liveSession ? (IDisposable)new Drive424LiveConnection(admission, "Test", "white")
                : new Drive424PairClient(admission);
            Assert.That(TimeScaleController.IsRealTimeRequired, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(1));
            Assert.That(controller.IsRealTime, Is.True);
        } finally {
            if (connection != null) {
                // Remove the socket before Dispose so even its best-effort leave packet is suppressed.
                var socket = (System.Net.Sockets.UdpClient)connection.GetType().GetField("socket", Hidden).GetValue(connection);
                socket?.Close(); Set(connection, "socket", null); connection.Dispose();
            }
        }
        Assert.That(TimeScaleController.IsRealTimeRequired, Is.False);
        Change(controller, false); Assert.That(Time.timeScale, Is.EqualTo(.3f));
    }
}
