using System;
using System.Reflection;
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
