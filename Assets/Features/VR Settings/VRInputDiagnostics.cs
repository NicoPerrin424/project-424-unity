using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using InputSystem = UnityEngine.InputSystem.InputSystem;
using Mouse = UnityEngine.InputSystem.Mouse;
#endif

namespace VehiclePhysics.UI
{
    // Bounded local evidence only. No coordinates, typed text, account data or uploads.
    public sealed class VRInputDiagnosticReport
    {
        public const int MaxRecords = 256, MaxBytes = 1024 * 1024;
        public const double Duration = 60;
        readonly StringBuilder lines = new StringBuilder();
        readonly double started;
        int bytes;
        public int Count { get; private set; }
        public VRInputDiagnosticReport(double now) { started = now; }
        public bool Complete(double now) => now - started >= Duration || Count >= MaxRecords || bytes >= MaxBytes;
        public bool Add(string json, double now)
        {
            if (Complete(now) || json == null || json.Length > 4095 || json.IndexOf('\n') >= 0 || json.IndexOf('\r') >= 0) return false;
            int size = Encoding.UTF8.GetByteCount(json) + 1;
            if (bytes + size > MaxBytes) { bytes = MaxBytes; return false; }
            lines.Append(json).Append('\n'); bytes += size; Count++;
            return true;
        }
        public override string ToString() => lines.ToString();
    }

    // The two files requested from a simulator run live together. Copies are
    // local only; existing engine logs are never moved, changed or uploaded.
    public static class VRInputDiagnosticFiles
    {
        public const int MaxPlayerBytes = 4 * 1024 * 1024;
        public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PERRINN", "Drive424", "Diagnostics");
        public static string PlayerPath => Path.Combine(DirectoryPath, "player-latest.log");

        public static void WriteCapture(string path, string startup, string current)
        {
            if (Encoding.UTF8.GetByteCount(startup) > VRInputDiagnosticReport.MaxBytes
                || Encoding.UTF8.GetByteCount(current) > VRInputDiagnosticReport.MaxBytes)
                throw new InvalidDataException("VR diagnostic capture exceeds its byte budget.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, startup + current, new UTF8Encoding(false));
        }

        public static void CopyPlayerTail(string source, string destination, int maxBytes = MaxPlayerBytes)
        {
            if (maxBytes < 1 || maxBytes > MaxPlayerBytes) throw new ArgumentOutOfRangeException(nameof(maxBytes));
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, input.Length - maxBytes);
                input.Position = start;
                var buffer = new byte[Math.Min(input.Length, maxBytes)];
                int count = 0;
                for (int attempt = 0; attempt < 128 && count < buffer.Length; attempt++)
                {
                    int read = input.Read(buffer, count, buffer.Length - count);
                    if (read == 0) break;
                    count += read;
                }
                int offset = 0;
                if (start > 0)
                    for (int i = 0; i < count; i++) if (buffer[i] == (byte)'\n') { offset = i + 1; break; }
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.Read))
                    output.Write(buffer, offset, count - offset);
            }
        }

        [Serializable] sealed class TransferReady
        {
            public string id, sha256;
            public int revision, size;
            public bool complete;
        }
        public static void WriteTransfer(string text, int revision, bool complete)
        {
            if (Application.isEditor) return;
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 128) return;
            string path = null, run = null, data = null;
            for (int i = 0; i + 1 < args.Length; i++) {
                if (args[i] == "-drive424DiagnosticsPath") path = args[i + 1];
                if (args[i] == "-drive424DiagnosticsRun") run = args[i + 1];
                if (args[i] == "-drive424DataPath") data = args[i + 1];
            }
            TryWriteTransfer(path, data, run, text, revision, complete);
        }
        public static bool TryWriteTransfer(string path, string data, string run, string text, int revision, bool complete)
        {
            if (revision != 1 && revision != 2) return false;
            if (string.IsNullOrEmpty(path) || path.Length > 2048 || string.IsNullOrEmpty(data) || string.IsNullOrEmpty(run)
                || !Regex.IsMatch(run, "^[a-f0-9]{32}$")) return false;
            var comparison = Application.platform == RuntimePlatform.WindowsPlayer ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string expected = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(data)), "diagnostics-transfer.jsonl");
            if (!string.Equals(Path.GetFullPath(path), expected, comparison)) return false;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > 2 * VRInputDiagnosticReport.MaxBytes) return false;
            File.WriteAllBytes(path, bytes);
            using (var sha = SHA256.Create()) {
                var marker = new TransferReady { id = run, revision = revision, complete = complete, size = bytes.Length,
                    sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() };
                File.WriteAllText(Path.ChangeExtension(path, ".ready"), JsonUtility.ToJson(marker), new UTF8Encoding(false));
            }
            return true;
        }

        public static void SavePlayerLog()
        {
            if (Application.isEditor) return;
            try { CopyPlayerTail(Application.consoleLogPath, PlayerPath); }
            catch (Exception) { Debug.LogWarning("Drive 424 could not copy its player log to Diagnostics."); }
        }
    }

    internal sealed class VRInputDiagnostics
    {
        [Serializable] sealed class Header
        {
            public string type = "metadata", format = "drive424-vr-input-v1";
            public string unity, application, loader, runtime, runtimeVersion, startupSelection, startupAttempts;
            public string capture, utc, buildGuid, graphicsDevice, graphicsVersion, stereoMode;
            public bool startupFallback, startupReady;
            public int durationSeconds = 60, sampleHz = 4, maxRecords = VRInputDiagnosticReport.MaxRecords, maxInputSystemDevices = 32;
            public string notes = "Technical diagnostics only. No poses/coordinates, typed text, identities or window titles. Raw engine logs stay local. Periodic samples can miss brief presses; mouse/focus events also request a sample. -1 means unavailable. Diagnostics do not establish end-to-end input latency.";
        }
        [Serializable] sealed class Hand
        {
            public bool valid, hasTracked, tracked, hasGripPosition, hasGripRotation, hasAimPosition, hasAimRotation;
            public bool hasTriggerButton, triggerButton, hasTrigger;
            public float trigger;
            public bool inputSystemPresent, inputSystemEnabled, inputSystemTracked, inputSystemAimTracked;
            public bool inputSystemHasGrip, inputSystemHasAim, inputSystemTrigger;
            public bool inputSystemHasTriggerButton, inputSystemScanLimited;
            public float inputSystemTriggerValue;
            public string inputSystemLayout;
        }
        [Serializable] sealed class Sample
        {
            public string type = "sample", reason, cursorLock, startupAttempts;
            public bool startupReady;
            public double seconds;
            public bool focused, cursorVisible, xrActive, menuPaused, pointerVisible, controllerRayVisible;
            public int windowsForeground = -1, pointerSource, windowFocusRequests, windowFocusAccepted;
            public bool compatibilityMouseHeld, compatibilityMouseDown, compatibilityMouseUp;
            public bool inputSystemMouseHeld, assignmentCapture, assignmentEditing;
            public VersionCompatibility.UnityInput.KeyboardDiagnostic keyboard;
            public Perrinn424.UI.CarSetupAssignments.InputDiagnostic assignment;
            public Drive424DiagnosticCapture.ErrorCounters errors;
            public Hand left, right;
        }
        static bool attempted, assignmentRequested, assignmentAttempted;
        static string startupEvidence = "";
        public static VRInputDiagnostics Current { get; private set; }
        readonly double started = Time.realtimeSinceStartupAsDouble;
        readonly VRInputDiagnosticReport report;
        double next, nextSave;
        readonly bool assignmentCapture;
        bool finished;
        public static string FilePath => Path.Combine(VRInputDiagnosticFiles.DirectoryPath, "vr-input-latest.jsonl");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetAttempt() { attempted = assignmentRequested = assignmentAttempted = false; startupEvidence = ""; Current = null; }

        public static VRInputDiagnostics Begin()
        {
            if (Application.isEditor) return null;
            if (attempted) return Current;
            attempted = true;
            try { return Current = new VRInputDiagnostics(false); }
            catch (Exception) { Debug.LogWarning("Drive 424 could not start the local VR input diagnostic."); return null; }
        }

        public static void RequestCarSetupCapture() { if (!assignmentAttempted) assignmentRequested = true; }

        public static VRInputDiagnostics BeginRequested(VRInputDiagnostics previous)
        {
            if (Application.isEditor || !assignmentRequested || assignmentAttempted) return previous;
            assignmentRequested = false; assignmentAttempted = true;
            previous?.Finish();
            try { return Current = new VRInputDiagnostics(true); }
            catch (Exception) { Debug.LogWarning("Drive 424 could not start the car setup input diagnostic."); return previous; }
        }

        VRInputDiagnostics(bool assignment)
        {
            assignmentCapture = assignment;
            report = new VRInputDiagnosticReport(started);
            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            bool openXR = loader is OpenXRLoader;
            report.Add(JsonUtility.ToJson(new Header { unity = Application.unityVersion, application = Application.version,
                capture = assignment ? "car-setup" : "startup", utc = DateTime.UtcNow.ToString("o"), buildGuid = Application.buildGUID,
                graphicsDevice = SystemInfo.graphicsDeviceName, graphicsVersion = SystemInfo.graphicsDeviceVersion, stereoMode = XRSettings.stereoRenderingMode.ToString(),
                loader = loader ? loader.GetType().Name : "none",
                startupAttempts = VRRuntimeSelection.LastAttempts, startupSelection = VRRuntimeSelection.LastSelection, startupFallback = VRRuntimeSelection.LastFallback, startupReady = VRRuntimeSelection.LastReady,
                runtime = openXR ? OpenXRRuntime.name : "not OpenXR",
                runtimeVersion = openXR ? OpenXRRuntime.version : "" }), started);
            SaveSnapshot();
        }

        public void Tick(string reason, bool paused, int source, bool pointer, bool ray, bool held, bool down, bool up)
        {
            if (finished) return;
            try { SampleInput(reason, paused, source, pointer, ray, held, down, up); }
            catch (Exception) { Finish(); }
        }

        void SampleInput(string reason, bool paused, int source, bool pointer, bool ray, bool held, bool down, bool up)
        {
            if (finished) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (report.Complete(now)) { Finish(); return; }
            if (reason == "periodic" && now < next && !down && !up) return;
            next = now + .25;
            var sample = new Sample { reason = reason, startupReady = VRRuntimeSelection.LastReady, startupAttempts = VRRuntimeSelection.LastAttempts, seconds = Math.Round(now - started, 3),
                focused = Application.isFocused, windowsForeground = WindowsForeground(),
                windowFocusRequests = VRWindowFocus.Requests, windowFocusAccepted = VRWindowFocus.AcceptedRequests,
                cursorLock = Cursor.lockState.ToString(), cursorVisible = Cursor.visible, xrActive = XRSettings.isDeviceActive,
                menuPaused = paused, pointerSource = source, pointerVisible = pointer, controllerRayVisible = ray,
                compatibilityMouseHeld = held, compatibilityMouseDown = down, compatibilityMouseUp = up,
                left = Read(XRNode.LeftHand), right = Read(XRNode.RightHand),
                keyboard = VersionCompatibility.UnityInput.GetKeyboardDiagnostic(),
                assignmentCapture = Perrinn.Drive424.Drive424InputBindings.Capturing,
                assignmentEditing = Perrinn.Drive424.Drive424InputBindings.Editing,
                assignment = Perrinn424.UI.CarSetupAssignments.GetInputDiagnostic(), errors = Drive424DiagnosticCapture.ReadErrors() };
#if ENABLE_INPUT_SYSTEM
            sample.inputSystemMouseHeld = Mouse.current != null && Mouse.current.leftButton.isPressed;
#endif
            report.Add(JsonUtility.ToJson(sample), now);
            if (now >= nextSave) { nextSave = now + 5; SaveSnapshot(); }
            if (report.Complete(now)) Finish();
        }

        static Hand Read(XRNode node)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            var hand = new Hand { valid = device.isValid };
            hand.hasTracked = device.TryGetFeatureValue(CommonUsages.isTracked, out hand.tracked);
            hand.hasGripPosition = device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 _);
            hand.hasGripRotation = device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion _);
            hand.hasAimPosition = device.TryGetFeatureValue(new InputFeatureUsage<Vector3>("PointerPosition"), out Vector3 _);
            hand.hasAimRotation = device.TryGetFeatureValue(new InputFeatureUsage<Quaternion>("PointerRotation"), out Quaternion _);
            hand.hasTriggerButton = device.TryGetFeatureValue(CommonUsages.triggerButton, out hand.triggerButton);
            hand.hasTrigger = device.TryGetFeatureValue(CommonUsages.trigger, out hand.trigger);
#if ENABLE_INPUT_SYSTEM
            var usage = node == XRNode.LeftHand ? UnityEngine.InputSystem.CommonUsages.LeftHand : UnityEngine.InputSystem.CommonUsages.RightHand;
            int inspected = 0;
            foreach (var candidate in InputSystem.devices)
            {
                if (inspected++ >= 32) { hand.inputSystemScanLimited = true; break; }
                if (!(candidate is XRController controller)) continue;
                bool matches = false;
                foreach (var value in controller.usages) if (value == usage) { matches = true; break; }
                if (!matches) continue;
                hand.inputSystemPresent = true; hand.inputSystemEnabled = controller.enabled;
                hand.inputSystemLayout = controller.layout;
                hand.inputSystemTracked = controller.isTracked.isPressed;
                var gripPosition = controller.TryGetChildControl<Vector3Control>("devicePosition");
                var gripRotation = controller.TryGetChildControl<QuaternionControl>("deviceRotation");
                hand.inputSystemHasGrip = gripPosition != null && gripRotation != null;
                var aim = controller.TryGetChildControl<UnityEngine.InputSystem.InputControl>("pointer");
                hand.inputSystemHasAim = aim != null;
                var aimTracked = aim?.TryGetChildControl<ButtonControl>("isTracked");
                hand.inputSystemAimTracked = aimTracked != null && aimTracked.isPressed;
                var trigger = controller.TryGetChildControl<ButtonControl>("triggerPressed");
                var analog = controller.TryGetChildControl<AxisControl>("trigger");
                hand.inputSystemHasTriggerButton = trigger != null;
                hand.inputSystemTriggerValue = analog != null ? analog.ReadValue() : -1;
                hand.inputSystemTrigger = trigger != null ? trigger.isPressed : analog != null && analog.ReadValue() >= .75f;
                break;
            }
#endif
            return hand;
        }

        static int WindowsForeground()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                return pid == GetCurrentProcessId() ? 1 : 0;
            } catch (Exception) { return -1; }
#else
            return -1;
#endif
        }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
#endif

        bool SaveSnapshot(bool complete = false)
        {
            try {
                string prefix = assignmentCapture ? startupEvidence : "", current = report.ToString();
                VRInputDiagnosticFiles.WriteCapture(FilePath, prefix, current);
                try { VRInputDiagnosticFiles.WriteTransfer(prefix + current, assignmentCapture ? 2 : 1, complete); }
                catch (Exception) { /* Local evidence survives a transfer-file failure. */ }
                return true;
            }
            catch (Exception) { return false; } // Keep bounded evidence for the final save.
        }

        public void Finish()
        {
            if (finished) return;
            finished = true;
            try {
                bool saved = SaveSnapshot(true);
                if (!assignmentCapture) startupEvidence = report.ToString();
                VRInputDiagnosticFiles.SavePlayerLog();
                if (saved) Debug.Log("Drive 424 VR input diagnostic saved: " + FilePath);
                else Debug.LogWarning("Drive 424 could not save the local VR input diagnostic.");
            } catch (Exception) { Debug.LogWarning("Drive 424 could not save the local VR input diagnostic."); }
        }
    }
}
