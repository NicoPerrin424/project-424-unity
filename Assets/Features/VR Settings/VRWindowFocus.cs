using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

namespace VehiclePhysics.UI
{
    // A launch handoff, not an ongoing focus lock. SteamVR can take desktop focus
    // after the launcher has already activated the simulation window.
    [DisallowMultipleComponent]
    public sealed class VRWindowFocus : MonoBehaviour
    {
        internal sealed class StartupRequest
        {
            readonly double readyAt, deadline;
            bool completed;
            public StartupRequest(double now) { readyAt = now + 3; deadline = now + 10; }
            public bool Poll(double now) => now >= readyAt && Observe(true, now);
            public bool Expired(double now) => completed || now >= deadline;
            public bool Observe(bool focused, double now)
            {
                if (!focused || Expired(now)) return false;
                completed = true;
                return true;
            }
        }

        static bool started;
        public static int Requests { get; private set; }
        public static int AcceptedRequests { get; private set; }
        readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        StartupRequest request;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState() { started = false; Requests = AcceptedRequests = 0; }

        public static void BeginStartup(GameObject owner)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (started) return;
            started = true;
            owner.AddComponent<VRWindowFocus>();
#endif
        }

        public static void CancelStartup(GameObject owner)
        {
            var pending = owner.GetComponent<VRWindowFocus>();
            if (pending != null) { pending.enabled = false; Destroy(pending); }
        }

        void Awake()
        {
            request = new StartupRequest(Time.realtimeSinceStartupAsDouble);
            SubsystemManager.GetInstances(displays);
            // The active loader owns a small fixed display set; never retain an
            // unbounded device inventory or repeatedly attempt to take focus.
            if (displays.Count > 8) { Destroy(this); return; }
            foreach (var display in displays) display.displayFocusChanged += DisplayFocusChanged;
        }

        void DisplayFocusChanged(bool focused)
        {
            if (!request.Observe(focused, Time.realtimeSinceStartupAsDouble)) return;
            TryFocus();
            Destroy(this);
        }

        void Update()
        {
            // OpenXR may already be focused before the callback is subscribed.
            // One delayed fallback covers that launch without a recurring focus lock.
            double now = Time.realtimeSinceStartupAsDouble;
            if (request.Poll(now)) TryFocus();
            if (request.Expired(now)) Destroy(this);
        }

        void OnDisable()
        {
            foreach (var display in displays) display.displayFocusChanged -= DisplayFocusChanged;
            displays.Clear();
        }

        // Also used for the explicit user action that opens keyboard assignment.
        // Only our visible Unity player window is eligible; normal Windows
        // foreground restrictions remain in force.
        public static bool TryFocus()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Requests++;
            uint pid = GetCurrentProcessId();
            if (GetWindowThreadProcessId(GetForegroundWindow(), out uint foregroundPid) != 0 && foregroundPid == pid)
            { AcceptedRequests++; return true; }
            IntPtr candidate = IntPtr.Zero;
            long largestArea = 0;
            int visited = 0;
            EnumWindows((window, _) => {
                if (++visited > 512) return false;
                GetWindowThreadProcessId(window, out uint ownerPid);
                if (ownerPid != pid || !IsWindowVisible(window)) return true;
                var name = new StringBuilder(64);
                if (GetClassName(window, name, name.Capacity) == 0 || name.ToString() != "UnityWndClass") return true;
                if (!GetClientRect(window, out Rect rect)) return true;
                long area = (long)(rect.right - rect.left) * (rect.bottom - rect.top);
                if (area > largestArea) { candidate = window; largestArea = area; }
                return true;
            }, IntPtr.Zero);
            if (candidate == IntPtr.Zero) return false;
            GetWindowThreadProcessId(candidate, out uint candidatePid);
            if (candidatePid != pid) return false;
            if (IsIconic(candidate)) ShowWindow(candidate, 9);
            bool accepted = SetForegroundWindow(candidate);
            if (accepted) AcceptedRequests++;
            return accepted;
#else
            return false;
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)] struct Rect { public int left, top, right, bottom; }
        delegate bool EnumWindow(IntPtr window, IntPtr parameter);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder value, int capacity);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
#endif
    }
}
