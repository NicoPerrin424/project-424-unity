using System;
using UnityEngine;
using VersionCompatibility;

namespace VehiclePhysics.UI
{
    // Owns desktop sampling and the process exit flush. VR owns its existing
    // pointer-aware samples; both use the same two bounded capture windows.
    public sealed class Drive424DiagnosticCapture : MonoBehaviour
    {
        [Serializable] public sealed class ErrorCounters
        {
            public int errors, exceptions, asserts, inputErrors, xrErrors, graphicsErrors;
            public bool truncated;
        }
        static ErrorCounters errors = new ErrorCounters();
        double readyAt, logUntil;
        bool listening;
        public static ErrorCounters ReadErrors() => errors;

        public static void Install(GameObject owner)
        {
            if (!Application.isEditor && !owner.GetComponent<Drive424DiagnosticCapture>()) owner.AddComponent<Drive424DiagnosticCapture>();
        }
        void Awake()
        {
            errors = new ErrorCounters();
            readyAt = Time.realtimeSinceStartupAsDouble + 3;
            logUntil = Time.realtimeSinceStartupAsDouble + 4 * 3600;
            Application.logMessageReceived += ReadLog;
            listening = true;
        }
        void ReadLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (type == LogType.Exception) errors.exceptions++;
            else if (type == LogType.Assert) errors.asserts++;
            else errors.errors++;
            if (message.IndexOf("input", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("keyboard", StringComparison.OrdinalIgnoreCase) >= 0) errors.inputErrors++;
            if (message.IndexOf("XR", StringComparison.OrdinalIgnoreCase) >= 0) errors.xrErrors++;
            if (message.IndexOf("graphics", StringComparison.OrdinalIgnoreCase) >= 0 || message.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0) errors.graphicsErrors++;
            if (errors.errors + errors.exceptions + errors.asserts >= 128) { errors.truncated = true; StopLog(); }
        }
        void StopLog()
        {
            if (listening) Application.logMessageReceived -= ReadLog;
            listening = false;
        }
        void Update()
        {
            if (Time.realtimeSinceStartupAsDouble >= logUntil) StopLog();
            if (Time.realtimeSinceStartupAsDouble < readyAt || VRCamera.IsVRActive() || VRRuntimeSelection.IsStarting) return;
            var report = VRInputDiagnostics.BeginRequested(VRInputDiagnostics.Begin());
            report?.Tick("periodic", Time.timeScale == 0, 0, false, false,
                UnityInput.GetMouseButton(0), UnityInput.GetMouseButtonDown(0), UnityInput.GetMouseButtonUp(0));
        }
        void OnApplicationQuit()
        {
            VRInputDiagnostics.Current?.Finish();
            VRInputDiagnosticFiles.SavePlayerLog();
        }
        void OnDestroy() { StopLog(); }
    }
}
