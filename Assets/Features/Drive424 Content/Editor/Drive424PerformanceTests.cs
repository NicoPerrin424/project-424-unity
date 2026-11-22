using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;

public sealed class Drive424PerformanceTests
{
    [Test]
    public void SixMinuteDeadlineRetainsTheBusyRaceFramesAndStopsWithoutRestarting()
    {
        var report = new Drive424PerformanceReport();
        Assert.That(report.Add(new Drive424PerformanceReport.Frame { seconds = 359.99, frameMs = 27.78 }), Is.True);
        Assert.That(report.Add(new Drive424PerformanceReport.Frame { seconds = 360 }), Is.False);
        Assert.That(report.Add(new Drive424PerformanceReport.Frame { seconds = 0 }), Is.False);
        Assert.That(report.Count, Is.EqualTo(1));
        Assert.That(report.StopReason, Is.EqualTo("six-minute limit"));
    }

    [Test]
    public void UnexpectedlyHighFrameRatesCannotGrowTheBufferWithoutBound()
    {
        var report = new Drive424PerformanceReport();
        for (int i = 0; i < Drive424PerformanceReport.MaximumFrames; i++)
            Assert.That(report.Add(new Drive424PerformanceReport.Frame()), Is.True);
        Assert.That(report.Add(new Drive424PerformanceReport.Frame()), Is.False);
        Assert.That(report.Count, Is.EqualTo(Drive424PerformanceReport.MaximumFrames));
        Assert.That(report.StopReason, Is.EqualTo("frame limit"));
    }

    [Test]
    public void BackgroundExportProducesOneShareableFileWithUnavailableMeasurementsAndCompletion()
    {
        string directory = Path.Combine(Path.GetTempPath(), "drive424-performance-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "performance.jsonl");
        var report = new Drive424PerformanceReport();
        report.Add(new Drive424PerformanceReport.Frame { seconds = 1, frameMs = 27.78, mainThreadMs = -1,
            renderThreadMs = -1, xrGpuMs = 4.2f, freshPeers = 9, timeScale = 1 });
        try {
            Task.Run(() => report.Write(path, "{\"type\":\"metadata\"}", "stopped by driver", 1)).GetAwaiter().GetResult();
            var lines = File.ReadAllLines(path);
            Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(1));
            Assert.That(lines.Length, Is.EqualTo(3));
            var frame = JsonUtility.FromJson<Drive424PerformanceReport.Frame>(lines[1]);
            Assert.That(frame.frameMs, Is.EqualTo(27.78).Within(.0001));
            Assert.That(frame.mainThreadMs, Is.EqualTo(-1));
            Assert.That(frame.xrGpuMs, Is.EqualTo(4.2f));
            Assert.That(frame.freshPeers, Is.EqualTo(9));
            Assert.That(lines[2], Does.Contain("\"complete\":true"));
            Assert.Throws<IOException>(() => report.Write(path, "{}", "test", 1), "Existing reports are never overwritten.");
        } finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
