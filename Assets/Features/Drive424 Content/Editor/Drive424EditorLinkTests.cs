#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Perrinn.Drive424.Editor;

public class Drive424EditorLinkTests
{
    internal sealed class MemoryVault : Drive424EditorLinkStore.IVault
    {
        readonly Dictionary<string,string> saved = new Dictionary<string,string>();
        public string Read(string account) => saved.TryGetValue(account, out var value) ? value : null;
        public void Write(string account, string value) => saved[account] = value;
        public void Delete(string account) => saved.Remove(account);
    }
    Drive424EditorLinkStore.IVault previous;
    [SetUp] public void SetUp() { previous = Drive424EditorLinkStore.Vault; Drive424EditorLinkStore.Vault = new MemoryVault(); }
    [TearDown] public void TearDown() {
        Drive424EditorDrivingConnection.Disconnect(); Drive424EditorDrivingConnection.Transport = null;
        Drive424EditorLinkStore.Vault = previous;
    }
    [Test] public void ALinkSurvivesConnectionDisposalAndPinsTheAccount()
    {
        var value = Drive424EditorLinkStore.Create();
        Assert.That(value.Valid, Is.True); Assert.That(value.Id, Is.Not.EqualTo(value.token));
        Drive424EditorLinkStore.Save(value);
        using (var client = new Drive424EditorLinkClient(value.token)) { }
        var restored = Drive424EditorLinkStore.Load();
        Assert.That(restored.token, Is.EqualTo(value.token)); Assert.That(restored.Id, Is.EqualTo(value.Id));
        restored.accountUid = "editor-test"; Drive424EditorLinkStore.Save(restored);
        Assert.That(Drive424EditorLinkStore.Load().accountUid, Is.EqualTo("editor-test"));
        Drive424EditorLinkStore.Delete(); Assert.That(Drive424EditorLinkStore.Load(), Is.Null);
    }
    [Test] public void BrokenSecureStorageCannotFallBackToAnEditorPreferenceOrFile()
    {
        Drive424EditorLinkStore.Vault = new UnavailableVault();
        Assert.Throws<InvalidOperationException>(() => Drive424EditorLinkStore.Save(Drive424EditorLinkStore.Create()));
        Assert.Throws<InvalidOperationException>(() => Drive424EditorLinkStore.Load());
    }
    sealed class UnavailableVault : Drive424EditorLinkStore.IVault
    {
        public string Read(string account) => throw new InvalidOperationException();
        public void Write(string account, string value) => throw new InvalidOperationException();
        public void Delete(string account) => throw new InvalidOperationException();
    }
    [Test] public void TheClientHasOneFlightAndDoesNotRetryAnUncertainConnection()
    {
        int calls = 0; var pending = new TaskCompletionSource<string>();
        using (var client = new Drive424EditorLinkClient(new string('a',64), (token, body, cancel) => { calls++; return pending.Task; })) {
            var first = client.Send("{\"action\":\"connect\"}");
            var second = client.Send("{}");
            Assert.Throws<InvalidOperationException>(() => second.GetAwaiter().GetResult());
            pending.SetException(new System.IO.IOException());
            Assert.That(SpinWait.SpinUntil(() => first.IsCompleted, 2000), Is.True);
            Assert.Throws<System.IO.IOException>(() => first.GetAwaiter().GetResult());
            Assert.That(calls, Is.EqualTo(1));
        }
    }
    [Test] public void LateResultsAreRejectedAfterContextCancellation()
    {
        var pending = new TaskCompletionSource<string>(); CancellationToken captured = default;
        var client = new Drive424EditorLinkClient(new string('a',64), (token, body, cancel) => { captured = cancel; return pending.Task; });
        var request = client.Send("{}"); client.Dispose();
        Assert.That(captured.IsCancellationRequested, Is.True);
        pending.SetResult("{}");
        Assert.That(SpinWait.SpinUntil(() => request.IsCompleted, 2000), Is.True);
        Assert.Throws<OperationCanceledException>(() => request.GetAwaiter().GetResult());
    }
    [Test] public void ForgetRemovesTheLinkOnlyAfterAConfirmedRevocation()
    {
        var value = Drive424EditorLinkStore.Create(); Drive424EditorLinkStore.Save(value);
        Drive424EditorDrivingConnection.Transport = (token, body, cancel) => Task.FromException<string>(new System.IO.IOException());
        Drive424EditorDrivingConnection.ForgetEditor();
        typeof(Drive424EditorDrivingConnection).GetMethod("Tick", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null);
        Assert.That(Drive424EditorLinkStore.Load(), Is.Not.Null, "An uncertain revocation retains its credential");
        Drive424EditorDrivingConnection.Transport = (token, body, cancel) => Task.FromResult("{\"revoked\":true}");
        Drive424EditorDrivingConnection.ForgetEditor();
        typeof(Drive424EditorDrivingConnection).GetMethod("Tick", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null);
        Assert.That(Drive424EditorLinkStore.Load(), Is.Null);
    }
    [Test] public void NativeSecureStorageRoundTripUsesOnlyADisposableTestCredential()
    {
        if (Environment.GetEnvironmentVariable("DRIVE424_EDITOR_VAULT_PROOF") != "1") Assert.Ignore("Explicit local secure-storage proof only.");
        var vault = new Drive424EditorLinkStore.SystemVault();
        string account = "test-" + Guid.NewGuid().ToString("N");
        try {
            Assert.That(vault.Read(account), Is.Null);
            vault.Write(account, "disposable-editor-link-test");
            Assert.That(vault.Read(account), Is.EqualTo("disposable-editor-link-test"));
            vault.Write(account, "updated-disposable-editor-link-test");
            Assert.That(vault.Read(account), Is.EqualTo("updated-disposable-editor-link-test"));
        } finally { vault.Delete(account); }
        Assert.That(vault.Read(account), Is.Null);
    }
    [Test] public void OversizedResponsesAndCredentialsCannotBeAccepted()
    {
        Assert.Throws<ArgumentException>(() => new Drive424EditorLinkClient(""));
        using (var client = new Drive424EditorLinkClient(new string('a',64), (token, body, cancel) => Task.FromResult(new string('x',8193))))
            Assert.Throws<System.IO.InvalidDataException>(() => client.Send("{}").GetAwaiter().GetResult());
    }
}
#endif
