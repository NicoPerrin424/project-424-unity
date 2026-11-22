using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Management;
using VehiclePhysics;
using Object = UnityEngine.Object;

public class Perrinn424VrRuntimeSelectionTests
{
    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase(@"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json", false)]
    [TestCase(@"C:\Oculus\OCULUS_OPENXR_32.JSON", false)]
    [TestCase(@"C:\Steam\steamapps\common\SteamVR\steamxr_win64.json", true)]
    [TestCase(@"C:\Other\runtime.json", true)]
    public void RegisteredRuntimeChoosesTheCompatibleProvider(string manifest, bool openXR)
    {
        Assert.That(VRRuntimeSelection.PrefersOpenXR(manifest), Is.EqualTo(openXR));
        var oculus = AssetDatabase.LoadAssetAtPath<XRLoader>("Assets/XR/Loaders/OculusLoader.asset");
        var open = AssetDatabase.LoadAssetAtPath<XRLoader>("Assets/XR/Loaders/OpenXRLoader.asset");
        Assert.That(oculus, Is.Not.Null); Assert.That(open, Is.Not.Null);
        var ordered = VRRuntimeSelection.OrderProviders(new[] { oculus, open }, manifest);
        Assert.That(ordered[0], Is.SameAs(openXR ? open : oculus));
        Assert.That(ordered[1], Is.SameAs(openXR ? oculus : open));
    }

    [Test]
    public void ProcessRuntimeOverrideTakesPrecedenceWithoutChangingTheRegisteredChoice()
    {
        const string meta = @"C:\Oculus\oculus_openxr_64.json", steam = @"C:\Steam\steamxr_win64.json";
        Assert.That(VRRuntimeSelection.SelectManifest(steam, meta), Is.EqualTo(steam));
        Assert.That(VRRuntimeSelection.SelectManifest(meta, steam), Is.EqualTo(meta));
        Assert.That(VRRuntimeSelection.SelectManifest(null, meta), Is.EqualTo(meta));
        Assert.That(VRRuntimeSelection.SelectManifest("", steam), Is.EqualTo(steam));
    }

    [Test]
    public void FailedSubsystemReadinessReleasesTheFirstProviderAndStartsOneFallback()
    {
        WithManager((manager, first, second, third) => {
            var checkedProviders = new List<XRLoader>();
            Assert.That(Start(manager, loader => { checkedProviders.Add(loader); return loader == second; }), Is.False);
            Assert.That(VRRuntimeSelection.IsStarting, Is.True);
            Assert.That(first.stops, Is.Zero, "An accepted asynchronous start must survive its first frame.");
            Tick(Time.realtimeSinceStartupAsDouble + 6);
            Assert.That(checkedProviders, Does.Contain(second));
            Assert.That(first.stops, Is.EqualTo(1)); Assert.That(first.deinitializations, Is.EqualTo(1));
            Assert.That(manager.activeLoader, Is.SameAs(second));
            Assert.That(manager.activeLoaders, Is.EqualTo(new[] { first, second, third }));
            Assert.That(VRRuntimeSelection.LastFallback, Is.True);
            Assert.That(VRRuntimeSelection.LastReady, Is.True);
            Assert.That(third.initializations, Is.Zero);
            Assert.That(Start(manager, loader => true), Is.True, "A repeated start keeps the selected provider.");
            Assert.That(first.initializations, Is.EqualTo(1)); Assert.That(second.initializations, Is.EqualTo(1));
        });
    }

    [Test]
    public void DelayedSessionReadinessKeepsThePreferredProviderWithoutFallback()
    {
        WithManager((manager, first, second, third) => {
            bool ready = false;
            Assert.That(Start(manager, loader => ready), Is.False);
            Assert.That(VRRuntimeSelection.IsStarting, Is.True);
            Tick(Time.realtimeSinceStartupAsDouble + .1);
            Assert.That(first.deinitializations, Is.Zero);
            Assert.That(second.initializations, Is.Zero);
            ready = true;
            Tick(Time.realtimeSinceStartupAsDouble + .2);
            Assert.That(VRRuntimeSelection.IsStarting, Is.False);
            Assert.That(VRRuntimeSelection.LastReady, Is.True);
            Assert.That(VRRuntimeSelection.LastFallback, Is.False);
            Assert.That(manager.activeLoader, Is.SameAs(first));
            Assert.That(first.deinitializations, Is.Zero);
        });
    }

    [Test]
    public void ContextCancellationReleasesPendingStartupWithoutTryingAnotherProvider()
    {
        WithManager((manager, first, second, third) => {
            Start(manager, loader => false);
            VRRuntimeSelection.CancelStartup();
            Tick(Time.realtimeSinceStartupAsDouble + 20);
            Assert.That(VRRuntimeSelection.IsStarting, Is.False);
            Assert.That(manager.activeLoader, Is.Null);
            Assert.That(first.deinitializations, Is.EqualTo(1));
            Assert.That(second.initializations, Is.Zero);
            Assert.That(manager.activeLoaders, Is.EqualTo(new[] { first, second, third }));
            StringAssert.Contains("cancelled", VRRuntimeSelection.LastAttempts);
        });
    }

    [Test]
    public void InitializationFailureTriesTheFallbackWithoutWaitingForControllers()
    {
        WithManager((manager, first, second, third) => {
            first.initialize = false;
            Assert.That(Start(manager, loader => true), Is.True);
            Assert.That(first.starts, Is.Zero);
            Assert.That(second.starts, Is.EqualTo(1));
            Assert.That(manager.activeLoader, Is.SameAs(second));
            Assert.That(third.initializations, Is.Zero);
        });
    }

    [Test]
    public void UnavailableProvidersStopAfterTwoAttemptsAndRestoreConfiguration()
    {
        WithManager((manager, first, second, third) => {
            Assert.That(Start(manager, loader => false), Is.False);
            double now = Time.realtimeSinceStartupAsDouble;
            Tick(now + 6);
            Assert.That(VRRuntimeSelection.IsStarting, Is.True);
            LogAssert.Expect(LogType.Warning, "Drive 424 could not start a VR display and input provider.");
            Tick(now + 12);
            Assert.That(VRRuntimeSelection.IsStarting, Is.False);
            Assert.That(manager.activeLoader, Is.Null);
            Assert.That(first.deinitializations, Is.EqualTo(1)); Assert.That(second.deinitializations, Is.EqualTo(1));
            Assert.That(third.initializations, Is.Zero);
            Assert.That(manager.activeLoaders, Is.EqualTo(new[] { first, second, third }));
        });
    }

    static bool Start(XRManagerSettings manager, Func<XRLoader, bool> ready)
        => (bool)typeof(VRRuntimeSelection).GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { manager, "", ready });

    static void Tick(double now) => typeof(VRRuntimeSelection).GetMethod("Tick", BindingFlags.NonPublic | BindingFlags.Static)
        .Invoke(null, new object[] { now });

    static void WithManager(Action<XRManagerSettings, RuntimeTestLoader, RuntimeTestLoader, RuntimeTestLoader> run)
    {
        var manager = ScriptableObject.CreateInstance<XRManagerSettings>();
        var first = ScriptableObject.CreateInstance<RuntimeTestLoader>();
        var second = ScriptableObject.CreateInstance<RuntimeTestLoader>();
        var third = ScriptableObject.CreateInstance<RuntimeTestLoader>();
        try {
            Assert.That(manager.TrySetLoaders(new List<XRLoader> { first, second, third }), Is.True);
            run(manager, first, second, third);
        } finally {
            VRRuntimeSelection.CancelStartup();
            if (manager.activeLoader != null) manager.DeinitializeLoader();
            Object.DestroyImmediate(manager); Object.DestroyImmediate(first); Object.DestroyImmediate(second); Object.DestroyImmediate(third);
        }
    }
}

public sealed class RuntimeTestLoader : XRLoader
{
    public bool initialize = true;
    public int initializations, starts, stops, deinitializations;
    public override bool Initialize() { initializations++; return initialize; }
    public override bool Start() { starts++; return true; }
    public override bool Stop() { stops++; return true; }
    public override bool Deinitialize() { deinitializations++; return true; }
    public override T GetLoadedSubsystem<T>() => null;
}
