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
            if (manager.activeLoader != null) {
                manager.StartSubsystems();
                return ready(manager.activeLoader);
            }
            var configured = new List<XRLoader>(manager.activeLoaders);
            var ordered = OrderProviders(configured, manifest);
            LastSelection = PrefersOpenXR(manifest) ? "OpenXR preferred" : "Oculus preferred";
            LastFallback = false; LastReady = false;
            try {
                // At most two configured providers, once each, only during startup.
                for (int index = 0; index < ordered.Count && index < 2; index++) {
                    LastFallback = index > 0;
                    if (!manager.TrySetLoaders(new List<XRLoader> { ordered[index] })) break;
                    try {
                        manager.InitializeLoaderSync();
                        if (manager.activeLoader != null) {
                            manager.StartSubsystems();
                            if (ready(manager.activeLoader)) {
                                LastReady = true;
                                Debug.Log("Drive 424 VR startup: " + LastSelection + "; selected "
                                    + manager.activeLoader.GetType().Name + "; fallback=" + LastFallback);
                                return true;
                            }
                        }
                    } catch (Exception) { Debug.LogWarning("Drive 424 VR provider startup failed."); }
                    if (!Release(manager)) break;
                }
                Debug.LogWarning("Drive 424 could not start a VR display and input provider.");
                return false;
            } finally {
                // Preserve the project's configured providers, including for the next session.
                manager.TrySetLoaders(configured);
            }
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
