using System;
using System.Collections.Generic;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;

public sealed class Drive424TrafficTests
{
    [Test] public void SignsAndFinishLineWrappingDescribeNearbyTraffic() {
        Assert.That(Drive424TrafficTrace.Gap(20, 21, 100), Is.EqualTo(-1));
        Assert.That(Drive424TrafficTrace.Gap(20, 18, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.Gap(99, 1, 100), Is.EqualTo(-2));
        Assert.That(Drive424TrafficTrace.Gap(1, 99, 100), Is.EqualTo(2));
        Assert.That(Drive424TrafficTrace.FormatGap(-.01f), Is.EqualTo("0.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(-1), Is.EqualTo("−1.0 s"));
        Assert.That(Drive424TrafficTrace.FormatGap(2), Is.EqualTo("+2.0 s"));
    }
    [Test] public void FourRowsSelectTwoNearestOnEachSideRegardlessOfRegistrationOrder() {
        var selection = new Drive424TrafficSelection();
        foreach (float gap in new[] { 20f, -12, 2, -1, -3, 5, -6 })
            selection.Consider(new Drive424TrafficEntry { Gap = gap });
        Assert.That(selection.Rows[0].Value.Gap, Is.EqualTo(-3));
        Assert.That(selection.Rows[1].Value.Gap, Is.EqualTo(-1));
        Assert.That(selection.Rows[2].Value.Gap, Is.EqualTo(2));
        Assert.That(selection.Rows[3].Value.Gap, Is.EqualTo(5));
        selection.Clear(); Assert.That(selection.Rows, Is.All.Null);
    }
    [Test] public void ProjectionUsesMeasuredTimingRejectsOffTrackAndSeparatesBridgeHeights() {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 1; lap.lapTime = 12;
            lap.samples = new List<Sample> {
                new Sample { position = new Vector3(0, 0, 0) }, new Sample { position = new Vector3(10, 0, 0) },
                new Sample { position = new Vector3(10, 8, 0) }, new Sample { position = new Vector3(0, 8, 0) }
            };
            lap.sampleTimes = new List<float> { 0, 2, 6, 10 };
            var trace = new Drive424TrafficTrace(lap);
            Assert.That(trace.TryTime(new Vector3(5, 0, 0), out float low), Is.True); Assert.That(low, Is.EqualTo(1).Within(.001));
            Assert.That(trace.TryTime(new Vector3(5, 8, 0), out float high), Is.True); Assert.That(high, Is.EqualTo(8).Within(.001));
            Assert.That(trace.TryTime(new Vector3(500, 0, 0), out _), Is.False);
            Assert.That(trace.TryTime(new Vector3(float.NaN, 0, 0), out _), Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(lap); }
    }
    [Test] public void AvatarUrlsAndEncodedDimensionsAreBoundedBeforeImageDecoding() {
        Assert.That(Drive424TrafficDisplay.SafeAvatar("https://storage.googleapis.com/project/photo.png"), Is.True);
        foreach (var url in new[] { "http://storage.googleapis.com/a", "https://localhost/a", "https://storage.googleapis.com.evil.test/a", "https://user@storage.googleapis.com/a", "file:///a" })
            Assert.That(Drive424TrafficDisplay.SafeAvatar(url), Is.False);
        var png = new byte[24]; png[0] = 137; png[1] = 80; png[2] = 78; png[3] = 71; png[19] = 64; png[23] = 64;
        Assert.That(Drive424TrafficDisplay.SmallImage(png), Is.True);
        png[16] = 1; Assert.That(Drive424TrafficDisplay.SmallImage(png), Is.False);
        Assert.That(Drive424TrafficDisplay.Initials("Alex Driver"), Is.EqualTo("AD"));
    }
}
