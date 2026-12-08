#if UNITY_EDITOR
using System;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;

public class Drive424EditorDrivingConnectionTests
{
    [Test]
    public void AutomaticConnectionAttemptsAsSoonAsTheCarIsReadyAndOnlyOnce()
    {
        var attempt = new Drive424EditorDrivingConnection.AutomaticConnection();
        attempt.Start(10);
        Assert.That(attempt.TryTake(10.1, true, false), Is.False, "Wait only for a usable car and circuit");
        Assert.That(attempt.Pending, Is.True);
        Assert.That(attempt.TryTake(10.2, true, true), Is.True, "There is no stopped-car or settling delay");
        Assert.That(attempt.TryTake(10.3, true, true), Is.False);
    }
    [Test]
    public void WaitingForAUsableCarDoesNotExtendTheDeadline()
    {
        var attempt = new Drive424EditorDrivingConnection.AutomaticConnection();
        attempt.Start(0);
        Assert.That(attempt.TryTake(1, true, false), Is.False);
        Assert.That(attempt.TryTake(9, true, false), Is.False);
        Assert.That(attempt.TryTake(10, true, true), Is.False);
        Assert.That(attempt.Pending, Is.False);
    }
    [Test]
    public void ExitAndManualCancellationEndTheAutomaticAttempt()
    {
        var attempt = new Drive424EditorDrivingConnection.AutomaticConnection();
        attempt.Start(0);
        Assert.That(attempt.TryTake(1, false, true), Is.False);
        Assert.That(attempt.Pending, Is.False);
        attempt.Start(2); attempt.Cancel();
        Assert.That(attempt.TryTake(3, true, true), Is.False);
        attempt.Start(4);
        Assert.That(attempt.TryTake(4, true, true), Is.True);
    }
    static Drive424RecordingAccess Access() => new Drive424RecordingAccess { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        version = 1, accountUid = "editor-test", trackId = "le-mans", token = "scoped.test",
        expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
        indexUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingIndex",
        chunkUrl = "https://us-central1-perrinn-d5fc1.cloudfunctions.net/getDrive424RecordingChunk"
    };
    [TestCase("le-mans")]
    [TestCase("spa-francorchamps")]
    public void EditorReplayAccessRejectsWrongOwnerCircuitAndExpiry(string track)
    {
        var access = Access(); access.trackId = track;
        Assert.Throws<System.IO.InvalidDataException>(() => Drive424RecordingAccess.SetEditorAccess(access, "other", track));
        Assert.Throws<System.IO.InvalidDataException>(() => Drive424RecordingAccess.SetEditorAccess(access, "editor-test", "silverstone"));
        access.expiresAt = 0;
        Assert.Throws<System.IO.InvalidDataException>(() => Drive424RecordingAccess.SetEditorAccess(access, "editor-test", track));
    }
    [TestCase("le-mans")]
    [TestCase("spa-francorchamps")]
    public void EditorReplayAccessRetainsBoundsAndOnlyItsOwnerCanClearIt(string track)
    {
        var access = Access(); access.trackId = track;
        try {
            Drive424RecordingAccess.SetEditorAccess(access, "editor-test", track);
            Assert.That(Drive424RecordingAccess.Current, Is.SameAs(access));
            Drive424RecordingAccess.ClearEditorAccess(Access());
            Assert.That(Drive424RecordingAccess.Current, Is.SameAs(access));
            for (int i = 0; i < 64; i++) Assert.That(access.TakeIndexRead(), Is.True);
            Assert.That(access.TakeIndexRead(), Is.False);
        } finally { Drive424RecordingAccess.ClearEditorAccess(access); }
        Assert.That(Drive424RecordingAccess.Current, Is.Null);
    }
    [Test]
    public void MissingCarCancelsTheOwnedInvitationAndRestoresBackgroundExecution()
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var type = typeof(Drive424EditorDrivingConnection);
        bool previous = UnityEngine.Application.runInBackground;
        using (var bridge = new Drive424GhostEditorBridge("http://localhost:4200", "le-mans", 0, paired: true, replay: true)) {
            try {
                type.GetField("bridge", flags).SetValue(null, bridge);
                type.GetField("ownsBackground", flags).SetValue(null, true);
                type.GetField("previousBackground", flags).SetValue(null, previous);
                UnityEngine.Application.runInBackground = !previous;
                type.GetMethod("Tick", flags).Invoke(null, null);
                Assert.That(bridge.Waiting, Is.False);
                Assert.That(bridge.Nonce, Is.Empty);
                Assert.That(UnityEngine.Application.runInBackground, Is.EqualTo(previous));
                Assert.That(Drive424EditorConnection.Label, Is.EqualTo("Connect to PERRINN"));
            } finally { Drive424EditorDrivingConnection.Disconnect(); UnityEngine.Application.runInBackground = previous; }
        }
    }
    [Test]
    public void DisconnectRestoresMenuStateAndIsIdempotent()
    {
        Drive424EditorDrivingConnection.Disconnect();
        Drive424EditorDrivingConnection.Disconnect();
        Assert.That(Drive424EditorConnection.Label, Is.EqualTo("Connect to PERRINN"));
        Assert.That(Drive424EditorConnection.Failed, Is.False);
        Assert.That(Drive424EditorConnection.Toggle, Is.Not.Null);
    }
}
#endif
