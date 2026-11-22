using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
#if XR_MANAGER
using UnityEngine.XR;
using UnityEngine.XR.Management;
#endif

namespace VehiclePhysics
{
    // Read the existing Windows choice; never write registry/environment settings.
    public static class VRRuntimeSelection
    {
        public static string LastSelection { get; private set; } = "unchanged";
        public static bool LastFallback { get; private set; }
        public static bool LastReady { get; private set; }
        public static string LastAttempts { get; private set; } = "";

        public static bool PrefersOpenXR(string manifest)
        {
            if (string.IsNullOrWhiteSpace(manifest)) return false;
            string normalized = manifest.Replace('\\', '/');
            string name = normalized.Substring(normalized.LastIndexOf('/') + 1);
            return !name.Equals("oculus_openxr_64.json", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("oculus_openxr_32.json", StringComparison.OrdinalIgnoreCase);
        }

        public static string SelectManifest(string environmentOverride, string registered)
            => string.IsNullOrWhiteSpace(environmentOverride) ? registered : environmentOverride;

        static string ActiveManifest()
        {
            string environmentOverride = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (!string.IsNullOrWhiteSpace(environmentOverride)) return SelectManifest(environmentOverride, null);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try {
                uint bytes = 4096;
                var value = new StringBuilder(2048);
                int result = RegGetValue(new IntPtr(unchecked((int)0x80000002)), @"SOFTWARE\Khronos\OpenXR\1",
                    "ActiveRuntime", 0x00010002, out uint type, value, ref bytes);
                // A registered but unusually long manifest still means OpenXR is configured.
                if (result == 234) return "unrecognized OpenXR runtime";
                return result == 0 ? SelectManifest(environmentOverride, value.ToString()) : null;
            } catch (Exception) { return null; }
#else
            return null;
#endif
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("advapi32.dll", EntryPoint = "RegGetValueW", CharSet = CharSet.Unicode)]
        static extern int RegGetValue(IntPtr key, string subkey, string name, uint flags,
            out uint type, StringBuilder value, ref uint bytes);
#endif

#if XR_MANAGER
        public static List<XRLoader> OrderProviders(IReadOnlyList<XRLoader> configured, string manifest)
        {
            string preferred = PrefersOpenXR(manifest) ? "UnityEngine.XR.OpenXR.OpenXRLoader" : "Unity.XR.Oculus.OculusLoader";
            var ordered = new List<XRLoader>();
            foreach (var loader in configured)
                if (loader != null && loader.GetType().FullName == preferred) ordered.Add(loader);
            foreach (var loader in configured)
                if (loader != null && !ordered.Contains(loader)) ordered.Add(loader);
            return ordered;
        }

        public static void InitializeAndStart(XRManagerSettings manager)
        {
            if (manager == null) return;
            Start(manager, ActiveManifest(), IsReady);
        }

        const double ProviderWaitSeconds = 5;
        sealed class Startup
        {
            public XRManagerSettings manager;
            public List<XRLoader> configured, ordered;
            public Func<XRLoader, bool> ready;
            public int index;
            public double deadline;
        }
        static Startup pending;
        public static bool IsStarting => pending != null;

        public static void TickStartup() => Tick(Time.realtimeSinceStartupAsDouble);

        internal static void Tick(double now)
        {
            var startup = pending;
            if (startup == null) return;
            if (startup.manager == null) { pending = null; LastReady = false; return; }
            var loader = startup.manager.activeLoader;
            if (loader != null && startup.ready(loader)) { Complete(startup, true); return; }
            if (now < startup.deadline) return;
            Note(loader, "readiness timeout " + Subsystems(loader));
            if (!Release(startup.manager)) { Complete(startup, false); return; }
            Attempt(startup, now);
        }

        public static void CancelStartup()
        {
            var startup = pending;
            if (startup == null) return;
            Note(startup.manager ? startup.manager.activeLoader : null, "cancelled");
            if (startup.manager != null) {
                Release(startup.manager);
                startup.manager.TrySetLoaders(startup.configured);
            }
            pending = null; LastReady = false;
        }

        static bool IsReady(XRLoader loader)
        {
            var display = loader.GetLoadedSubsystem<XRDisplaySubsystem>();
            var input = loader.GetLoadedSubsystem<XRInputSubsystem>();
            // Device tracking is deliberately not required: controllers can sleep,
            // and wheel drivers need not have tracked hand controllers connected.
            return display != null && display.running && input != null && input.running;
        }

        internal static bool Start(XRManagerSettings manager, string manifest, Func<XRLoader, bool> ready)
        {
            if (pending != null) return false;
            if (manager.activeLoader != null) {
                manager.StartSubsystems();
                return ready(manager.activeLoader);
            }
            var configured = new List<XRLoader>(manager.activeLoaders);
            LastSelection = PrefersOpenXR(manifest) ? "OpenXR preferred" : "Oculus preferred";
            LastFallback = false; LastReady = false; LastAttempts = "";
            pending = new Startup { manager = manager, configured = configured,
                ordered = OrderProviders(configured, manifest), ready = ready };
            return Attempt(pending, Time.realtimeSinceStartupAsDouble);
        }

        static bool Attempt(Startup startup, double now)
        {
            var manager = startup.manager;
            try {
                // Two attempts maximum, with five seconds of unscaled readiness
                // time per accepted start. OpenXR pumps its own events between frames.
                while (startup.index < startup.ordered.Count && startup.index < 2) {
                    LastFallback = startup.index > 0;
                    var candidate = startup.ordered[startup.index++];
                    if (!manager.TrySetLoaders(new List<XRLoader> { candidate })) {
                        Note(candidate, "provider selection rejected"); break;
                    }
                    try {
                        manager.InitializeLoaderSync();
                        if (manager.activeLoader != null) {
                            if (manager.activeLoader.Start()) {
                                if (startup.ready(manager.activeLoader)) { Complete(startup, true); return true; }
                                Note(candidate, "start accepted; waiting for session readiness");
                                startup.deadline = now + ProviderWaitSeconds;
                                return false;
                            }
                            Note(candidate, "start rejected");
                        } else Note(candidate, "initialisation failed");
                    } catch (Exception error) { Note(candidate, "startup exception " + error.GetType().Name); }
                    if (!Release(manager)) break;
                }
                Complete(startup, false);
                return false;
            } finally {
                // Preserve the project's configured providers, including for the next session.
                manager.TrySetLoaders(startup.configured);
            }
        }

        static void Complete(Startup startup, bool ready)
        {
            LastReady = ready; pending = null;
            Note(startup.manager.activeLoader, ready ? "ready" : "startup failed");
            if (ready) Debug.Log("Drive 424 VR startup: " + LastSelection + "; " + LastAttempts);
            else Debug.LogWarning("Drive 424 could not start a VR display and input provider.");
        }

        static string Subsystems(XRLoader loader)
        {
            if (loader == null) return "no active loader";
            var display = loader.GetLoadedSubsystem<XRDisplaySubsystem>();
            var input = loader.GetLoadedSubsystem<XRInputSubsystem>();
            return "display=" + (display == null ? "missing" : display.running ? "running" : "stopped")
                + ",input=" + (input == null ? "missing" : input.running ? "running" : "stopped");
        }

        static void Note(XRLoader loader, string reason)
        {
            string entry = (loader != null ? loader.GetType().Name : "none") + ": " + reason;
            if (LastAttempts.Length < 800) LastAttempts += (LastAttempts.Length == 0 ? "" : "; ") + entry;
        }

        static bool Release(XRManagerSettings manager)
        {
            try {
                if (manager.activeLoader != null) manager.DeinitializeLoader();
                return manager.activeLoader == null;
            } catch (Exception) {
                Debug.LogWarning("Drive 424 could not release the failed VR provider; no further startup attempt.");
                return false;
            }
        }
#endif
    }
}
