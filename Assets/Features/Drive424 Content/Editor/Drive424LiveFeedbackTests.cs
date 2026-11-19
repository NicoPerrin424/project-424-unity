using System;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;

public sealed class Drive424LiveFeedbackTests
{
    static void Frames(Drive424FpsHistory history, ref double now, int count, double seconds, Drive424CloneDetailLevel mode)
    {
        for (int i = 0; i < count; i++) { now += seconds; history.Observe(now, seconds, mode); }
    }
    [Test] public void MovingAverageCountsFramesOverTimeRatherThanAveragingReciprocals()
    {
        var history = new Drive424FpsHistory(); double now = 0;
        history.Observe(now, .01, Drive424CloneDetailLevel.Predicted);
        Frames(history, ref now, 210, .01, Drive424CloneDetailLevel.Predicted);
        Assert.That(history.Average, Is.EqualTo(100).Within(.01));
        Frames(history, ref now, 25, .04, Drive424CloneDetailLevel.Predicted);
        Assert.That(history.Average, Is.EqualTo(62.5).Within(3));
        Assert.That(history.Fps, Is.EqualTo(25).Within(.01));
    }
    [Test] public void ModeChangesPreserveGraphButResetAverageAndExcludeSettlingFrames()
    {
        var history = new Drive424FpsHistory(); double now = 0;
        Frames(history, ref now, 300, .01, Drive424CloneDetailLevel.Physics);
        int oldCount = history.Count;
        Frames(history, ref now, 1, .02, Drive424CloneDetailLevel.Predicted);
        Assert.That(float.IsNaN(history.Average), Is.True);
        Assert.That(history.Count, Is.EqualTo(oldCount));
        Frames(history, ref now, 60, .02, Drive424CloneDetailLevel.Predicted);
        Assert.That(history.Average, Is.EqualTo(50).Within(.01));
        bool marked = false;
        for (int i = 1; i < history.Count; i++) if (history.At(i).Segment != history.At(i - 1).Segment) marked = true;
        Assert.That(marked, Is.True);
        history.Break(now, Drive424CloneDetailLevel.Predicted);
        Assert.That(float.IsNaN(history.Average), Is.True);
    }
    [Test] public void FrameGraphUsesFixedStorageAndDoesNotCatchUpAfterAHitch()
    {
        var history = new Drive424FpsHistory(); double now = 0;
        Frames(history, ref now, 3000, .02, Drive424CloneDetailLevel.Physics);
        Assert.That(history.Count, Is.EqualTo(Drive424FpsHistory.Capacity));
        var prior = history.At(history.Count - 1);
        now += 2; history.Observe(now, 2, Drive424CloneDetailLevel.Physics);
        Assert.That(history.At(history.Count - 2).Time, Is.EqualTo(prior.Time));
        Assert.That(history.At(history.Count - 1).Fps, Is.LessThan(5));
        Assert.That(history.At(history.Count - 1).Frames, Is.LessThan(8));
    }
    [TestCase(320, 240)] [TestCase(800, 600)] [TestCase(1920, 1080)]
    public void DraggedPanelRemainsInsideTheScaledViewport(float width, float height)
    {
        float scale = Mathf.Min(width / 404, height / 402);
        var result = Drive424LiveFeedback.ClampPanel(new Rect(9999, -9999, 388, 386), width / scale, height / scale);
        Assert.That(result.xMin, Is.GreaterThanOrEqualTo(8)); Assert.That(result.yMin, Is.GreaterThanOrEqualTo(8));
        Assert.That(result.xMax, Is.LessThanOrEqualTo(width / scale - 8 + .001));
        Assert.That(result.yMax, Is.LessThanOrEqualTo(height / scale - 8 + .001));
    }
}
