using System;
using System.Reflection;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using VehiclePhysics.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
#endif

public class Perrinn424VrInputDiagnosticTests
{
    [Serializable] sealed class TransferMarker { public string id, sha256; public int revision, size; public bool complete; }
    [Test]
    public void NativeTransferStaysInsideTheOwnedDataDirectoryAndHasAContentHash()
    {
        string directory = Path.Combine(Path.GetTempPath(), "drive424-transfer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "diagnostics-transfer.jsonl"), data = Path.Combine(directory, "Player"), run = new string('a', 32);
        try {
            Assert.That(VRInputDiagnosticFiles.TryWriteTransfer(path, data, run, "{}\n", 1, true), Is.True);
            var marker = JsonUtility.FromJson<TransferMarker>(File.ReadAllText(Path.ChangeExtension(path, ".ready")));
            Assert.That(marker.id, Is.EqualTo(run)); Assert.That(marker.revision, Is.EqualTo(1)); Assert.That(marker.complete, Is.True);
            Assert.That(marker.size, Is.EqualTo(3));
            using (var sha = System.Security.Cryptography.SHA256.Create())
                Assert.That(marker.sha256, Is.EqualTo(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant()));
            Assert.That(VRInputDiagnosticFiles.TryWriteTransfer(Path.Combine(directory, "another-file"), data, run, "{}\n", 2, true), Is.False);
            Assert.That(File.Exists(Path.Combine(directory, "another-file")), Is.False);
            Assert.That(VRInputDiagnosticFiles.TryWriteTransfer(path, data, run, new string('x', 2 * VRInputDiagnosticReport.MaxBytes + 1), 2, true), Is.False);
            Assert.That(File.ReadAllText(path), Is.EqualTo("{}\n"));
        } finally { Directory.Delete(directory, true); }
    }

    [Test]
    public void StartupAndLaterAssignmentEvidenceStayTogetherAndRejectOversizedReplacements()
    {
        string directory = Path.Combine(Path.GetTempPath(), "drive424-diagnostic-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "vr-input-latest.jsonl");
        try {
            const string startup = "{\"capture\":\"startup\"}\n", assignment = "{\"capture\":\"car-setup\"}\n";
            VRInputDiagnosticFiles.WriteCapture(path, "", startup);
            VRInputDiagnosticFiles.WriteCapture(path, startup, assignment);
            Assert.That(File.ReadAllText(path), Is.EqualTo(startup + assignment));
            Assert.Throws<InvalidDataException>(() => VRInputDiagnosticFiles.WriteCapture(path, startup, new string('x', VRInputDiagnosticReport.MaxBytes + 1)));
            Assert.That(File.ReadAllText(path), Is.EqualTo(startup + assignment));
        } finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Test]
    public void PlayerCopyIncludesRecentCompleteLinesWithABoundedReadAndLeavesOriginalUntouched()
    {
        string directory = Path.Combine(Path.GetTempPath(), "drive424-player-copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string source = Path.Combine(directory, "original.log"), destination = Path.Combine(directory, "Diagnostics", "player-latest.log");
        string text = new string('x', 1024) + "\nPrevious message\nLatest message\n";
        try {
            File.WriteAllText(source, text);
            using (var writer = new FileStream(source, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                VRInputDiagnosticFiles.CopyPlayerTail(source, destination, 64);
            Assert.That(new FileInfo(destination).Length, Is.LessThanOrEqualTo(64));
            Assert.That(File.ReadAllText(destination), Is.EqualTo("Previous message\nLatest message\n"));
            Assert.That(File.ReadAllText(source), Is.EqualTo(text));
            Assert.Throws<ArgumentOutOfRangeException>(() => VRInputDiagnosticFiles.CopyPlayerTail(source, destination, VRInputDiagnosticFiles.MaxPlayerBytes + 1));
        } finally { Directory.Delete(directory, true); }
    }

    [Test]
    public void CaptureExpiresAfterSixtySecondsEvenWhenTheSimulationIsPaused()
    {
        var report = new VRInputDiagnosticReport(100);
        float previous = Time.timeScale;
        try {
            Time.timeScale = 0;
            Assert.That(report.Add("{\"type\":\"sample\"}", 159.9), Is.True);
            Assert.That(report.Complete(160), Is.True);
            Assert.That(report.Add("{}", 160), Is.False);
            Assert.That(report.Count, Is.EqualTo(1));
        } finally { Time.timeScale = previous; }
    }

    [Test]
    public void RepeatedFocusEventsCannotExceedTheRecordOrByteBudget()
    {
        var report = new VRInputDiagnosticReport(0);
        string sample = "{\"reason\":\"focus-lost\",\"padding\":\"" + new string('x', 3900) + "\"}";
        for (int i = 0; i < 1000; i++) report.Add(sample, 1);
        Assert.That(report.Count, Is.EqualTo(VRInputDiagnosticReport.MaxRecords));
        Assert.That(Encoding.UTF8.GetByteCount(report.ToString()), Is.LessThanOrEqualTo(VRInputDiagnosticReport.MaxBytes));
        Assert.That(report.Complete(1), Is.True);
        Assert.That(report.Add("{}", 1), Is.False);
    }

    [Test]
    public void RecordsRejectMultilineAndOversizedPayloadsAndBoundUtf8Bytes()
    {
        var report = new VRInputDiagnosticReport(0);
        Assert.That(report.Add("{}\n{}", 1), Is.False);
        Assert.That(report.Add(new string('x', 4096), 1), Is.False);
        string sample = "{\"padding\":\"" + new string('\u4e00', 3800) + "\"}";
        for (int i = 0; i < 256; i++) report.Add(sample, 1);
        Assert.That(report.Count, Is.LessThan(256));
        Assert.That(Encoding.UTF8.GetByteCount(report.ToString()), Is.LessThanOrEqualTo(VRInputDiagnosticReport.MaxBytes));
        Assert.That(report.Complete(1), Is.True);
    }

#if ENABLE_INPUT_SYSTEM
    [Test]
    public void DiagnosticReadsTheInputSystemControllerWithoutChangingItsState()
    {
        const string layout = "Drive424DiagnosticTestController";
        InputSystem.RegisterLayout("{\"name\":\"" + layout + "\",\"extend\":\"XRController\",\"controls\":["
            + "{\"name\":\"triggerPressed\",\"layout\":\"Button\"},"
            + "{\"name\":\"trigger\",\"layout\":\"Axis\"},"
            + "{\"name\":\"pointer\",\"layout\":\"Pose\"}]}");
        var device = InputSystem.AddDevice(layout);
        try {
            InputSystem.SetDeviceUsage(device, UnityEngine.InputSystem.CommonUsages.RightHand);
            using (StateEvent.From(device, out var state)) {
                device.GetChildControl<ButtonControl>("isTracked").WriteValueIntoEvent(1f, state);
                device.GetChildControl<AxisControl>("trigger").WriteValueIntoEvent(.9f, state);
                InputState.Change(device, state);
            }
            var type = typeof(VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRInputDiagnostics");
            object sample = type.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { UnityEngine.XR.XRNode.RightHand });
            var json = JsonUtility.ToJson(sample);
            StringAssert.Contains("\"inputSystemPresent\":true", json);
            StringAssert.Contains("\"inputSystemTracked\":true", json);
            StringAssert.Contains("\"inputSystemHasAim\":true", json);
            Assert.That((float)sample.GetType().GetField("inputSystemTriggerValue").GetValue(sample), Is.EqualTo(.9f).Within(.001));
            Assert.That(device.GetChildControl<AxisControl>("trigger").ReadValue(), Is.EqualTo(.9f).Within(.001));
            Assert.That(device.added, Is.True);
        } finally {
            InputSystem.RemoveDevice(device);
            InputSystem.RemoveLayout(layout);
        }
    }
#endif
}
