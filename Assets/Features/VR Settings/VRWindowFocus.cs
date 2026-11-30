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
        public static string LastOutcome { get; private set; } = "not-attempted";
        readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        StartupRequest request;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState() { started = false; Requests = AcceptedRequests = 0; LastOutcome = "not-attempted"; }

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

        // The queue connection is temporary and exists only for one activation.
        // A failed/throwing activation must never leave input queues connected.
        internal static bool TryActivate(Func<bool> activate, Func<bool> connect, Action disconnect)
        {
            if (activate()) return true;
            if (!connect()) return false;
            try { return activate(); }
            finally { disconnect(); }
        }

        // Also used for the explicit user action that opens keyboard assignment.
        // Only our visible Unity player window is eligible; normal Windows
        // foreground restrictions remain in force.
        public static bool TryFocus()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Requests++;
            LastOutcome = "no-window";
            uint pid = GetCurrentProcessId();
            if (GetWindowThreadProcessId(GetForegroundWindow(), out uint foregroundPid) != 0 && foregroundPid == pid)
            { AcceptedRequests++; LastOutcome = "already-active"; return true; }
            IntPtr candidate = IntPtr.Zero;
            long largestArea = 0;
            bool unityWindow = false;
            int visited = 0;
            EnumWindows((window, _) => {
                if (++visited > 512) return false;
                GetWindowThreadProcessId(window, out uint ownerPid);
                if (ownerPid != pid || !IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero) return true;
                var name = new StringBuilder(64);
                bool unity = GetClassName(window, name, name.Capacity) != 0 && name.ToString() == "UnityWndClass";
                if (!GetClientRect(window, out Rect rect)) return true;
                long area = (long)(rect.right - rect.left) * (rect.bottom - rect.top);
                if (area > 0 && (unity && !unityWindow || unity == unityWindow && area > largestArea))
                { candidate = window; largestArea = area; unityWindow = unity; }
                return true;
            }, IntPtr.Zero);
            if (candidate == IntPtr.Zero) return false;
            GetWindowThreadProcessId(candidate, out uint candidatePid);
            if (candidatePid != pid) { LastOutcome = "window-changed"; return false; }
            if (IsIconic(candidate)) ShowWindowAsync(candidate, 9);
            uint currentThread = GetCurrentThreadId(), foregroundThread = 0;
            bool connected = false;
            LastOutcome = "pending";
            bool accepted = TryActivate(() => {
                GetWindowThreadProcessId(candidate, out uint currentPid);
                return currentPid == pid && SetForegroundWindow(candidate);
            }, () => {
                IntPtr foreground = GetForegroundWindow();
                foregroundThread = GetWindowThreadProcessId(foreground, out _);
                if (foreground == IntPtr.Zero || foregroundThread == 0 || foregroundThread == currentThread) return false;
                // Do not join an unresponsive window's queue. No titles, keyboard
                // states, synthetic input or persistent hooks are read or installed.
                if (SendMessageTimeout(foreground, 0, UIntPtr.Zero, IntPtr.Zero, 0x23, 100, out _) == IntPtr.Zero)
                { LastOutcome = "foreground-busy"; return false; }
                connected = AttachThreadInput(currentThread, foregroundThread, true);
                if (!connected) LastOutcome = "queue-unavailable";
                return connected;
            }, () => AttachThreadInput(currentThread, foregroundThread, false));
            if (accepted) { AcceptedRequests++; LastOutcome = connected ? "accepted-handoff" : "accepted"; }
            else if (connected) LastOutcome = "handoff-denied";
            else if (LastOutcome == "pending") LastOutcome = "denied";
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
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam,
            IntPtr lParam, uint flags, uint milliseconds, out UIntPtr result);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
#endif
    }
}
