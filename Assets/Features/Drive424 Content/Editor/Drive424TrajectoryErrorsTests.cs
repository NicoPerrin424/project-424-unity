using System.Collections.Generic;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;

public sealed class Drive424TrajectoryErrorsTests
{
    readonly List<RecordedLap> laps = new List<RecordedLap>();
    RecordedLap Lap(params Vector3[] points)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>(); laps.Add(lap);
        lap.frequency = 1; lap.lapTime = points.Length; lap.samples = new List<Sample>();
        foreach (var point in points) lap.samples.Add(new Sample { position = point, rotation = Quaternion.identity });
        return lap;
    }
    [TearDown] public void Dispose() { foreach (var lap in laps) Object.DestroyImmediate(lap); laps.Clear(); }
    RecordedLap Straight() => Lap(new Vector3(0, 3, 0), new Vector3(0, 3, 10), new Vector3(0, 3, 20), new Vector3(0, 3, 30));
    [TestCase(0, 0)] [TestCase(2, 1)] [TestCase(-2, -1)]
    public void SignedErrorsUseRecordedRootAndSeparateHorizontalFromVertical(float side, float height)
    {
        var trace = new Drive424TrajectoryErrors(Straight());
        Assert.That(trace.TryMeasure(new Vector3(side, 3 + height, 7), out var error), Is.True);
        Assert.That(error.x, Is.EqualTo(side).Within(.00001)); Assert.That(error.y, Is.EqualTo(height).Within(.00001));
    }
    [Test] public void SlopeHeightUsesHorizontalMatchRatherThanSlidingTheProjectionUphill()
    {
        var trace = new Drive424TrajectoryErrors(Lap(new Vector3(0, 0, 0), new Vector3(0, 10, 10), new Vector3(0, 20, 20)));
        Assert.That(trace.TryMeasure(new Vector3(2, 8, 5), out var error), Is.True);
        Assert.That(error, Is.EqualTo(new Vector2(2, 3)));
    }
    [Test] public void SignFollowsReferenceTravelDirectionRatherThanWorldXOrCloneHeading()
    {
        var trace = new Drive424TrajectoryErrors(Lap(Vector3.zero, new Vector3(10, 0, 0), new Vector3(20, 0, 0)));
        Assert.That(trace.TryMeasure(new Vector3(5, 0, -2), out var error), Is.True);
        Assert.That(error.x, Is.EqualTo(2));
    }
    [Test] public void PhysicsAndGraphicsCanBeMeasuredIndependentlyAtTheirOwnAlongTrackPositions()
    {
        var trace = new Drive424TrajectoryErrors(Straight());
        Assert.That(trace.TryMeasure(new Vector3(-.4f, 3.1f, 3), out var physics), Is.True);
        Assert.That(trace.TryMeasure(new Vector3(.2f, 2.9f, 17), out var graphics), Is.True);
        Assert.That(physics.x, Is.EqualTo(-.4f).Within(.00001)); Assert.That(physics.y, Is.EqualTo(.1f).Within(.00001));
        Assert.That(graphics.x, Is.EqualTo(.2f).Within(.00001)); Assert.That(graphics.y, Is.EqualTo(-.1f).Within(.00001));
    }
    [Test] public void ClosingSegmentPreservesSignedErrorAcrossLapSeam()
    {
        var trace = new Drive424TrajectoryErrors(Lap(Vector3.zero, new Vector3(10, 0, 0), new Vector3(10, 0, 10), new Vector3(0, 0, 10)));
        Assert.That(trace.TryMeasure(new Vector3(-1, .25f, 5), out var error), Is.True);
        Assert.That(error, Is.EqualTo(new Vector2(1, .25f)));
    }
    [Test] public void MissingFarAwayInvalidAndDiscontinuousReferencesDoNotReportZeroError()
    {
        Assert.That(new Drive424TrajectoryErrors(null).TryMeasure(Vector3.zero, out var missing), Is.False);
        Assert.That(float.IsNaN(missing.x), Is.True);
        var trace = new Drive424TrajectoryErrors(Straight());
        Assert.That(trace.TryMeasure(new Vector3(21, 3, 7), out _), Is.False);
        Assert.That(trace.TryMeasure(new Vector3(float.NaN, 0, 0), out _), Is.False);
        Assert.That(trace.TryMeasure(new Vector3(1e30f, 0, 0), out _), Is.False);
        trace = new Drive424TrajectoryErrors(Lap(Vector3.zero, new Vector3(100, 0, 0), new Vector3(200, 0, 0)));
        Assert.That(trace.Valid, Is.False);
    }
    [Test] public void AmbiguousCrossingLeavesAGap()
    {
        var points = new List<Vector3> { new Vector3(-5, 0, 0), new Vector3(5, 0, 0) };
        for (int i = 0; i < 10; i++) points.Add(new Vector3(50 + i, 0, 50));
        points.Add(new Vector3(0, 5, -5)); points.Add(new Vector3(0, 5, 5));
        for (int i = 0; i < 10; i++) points.Add(new Vector3(-50 - i, 0, -50));
        Assert.That(new Drive424TrajectoryErrors(Lap(points.ToArray())).TryMeasure(new Vector3(0, 1, 0), out _), Is.False);
    }
    [Test] public void DenseReferenceStopsAtCandidateBudgetRatherThanPublishingPartialNearestMatch()
    {
        var points = new Vector3[Drive424TrajectoryErrors.MaximumCandidates + 2];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector3(0, 0, i % 2);
        Assert.That(new Drive424TrajectoryErrors(Lap(points)).TryMeasure(new Vector3(1, 0, .5f), out _), Is.False);
    }
    [Test] public void HistoryIsFixedSizeHasNoCatchUpAndKeepsEachOverlayIndependent()
    {
        var history = new Drive424TrajectoryHistory();
        for (int i = 0; i < 1000; i++) history.Add(i * .11, new Vector2(-2, .01f), new Vector2(float.NaN, float.NaN));
        Assert.That(history.Count, Is.EqualTo(Drive424TrajectoryHistory.Capacity));
        int count = history.Count; history.Add(109.9, Vector2.zero, Vector2.zero); Assert.That(history.Count, Is.EqualTo(count));
        history.Add(200, new Vector2(-2, .01f), new Vector2(float.NaN, float.NaN));
        Assert.That(history.At(history.Count - 2).Time, Is.LessThan(110));
        Assert.That(float.IsNaN(history.At(history.Count - 1).Graphics.x), Is.True);
        Assert.That(history.Range(200, false), Is.EqualTo(2)); Assert.That(history.Range(200, true), Is.EqualTo(.01f));
        Assert.That(history.Range(221, false), Is.EqualTo(.01f));
        int previous = history.At(history.Count - 1).Segment;
        history.Break(); history.Add(222, Vector2.zero, Vector2.zero);
        Assert.That(history.At(history.Count - 1).Segment, Is.Not.EqualTo(previous));
        history.Clear(); Assert.That(history.Count, Is.Zero);
    }
    [Test] public void ExtremaUseOnlyVisibleFiniteSamplesForTheSelectedCloneAndAxis()
    {
        var history = new Drive424TrajectoryHistory();
        Assert.That(history.TryBounds(10, false, false, out _), Is.False);
        history.Add(0, new Vector2(-.23f, .01f), new Vector2(.04f, -.02f));
        history.Add(1, new Vector2(.14f, -.03f), new Vector2(.08f, .05f));
        history.Add(2, new Vector2(float.NaN, float.PositiveInfinity), new Vector2(float.NaN, float.NaN));
        history.Add(21, new Vector2(-100, 100), new Vector2(-100, 100));
        Assert.That(history.TryBounds(10, false, false, out var physics), Is.True);
        Assert.That(physics, Is.EqualTo(new Vector2(-.23f, .14f)));
        Assert.That(history.TryBounds(10, true, true, out var graphics), Is.True);
        Assert.That(graphics, Is.EqualTo(new Vector2(-.02f, .05f)));
        Assert.That(history.TryBounds(42, false, false, out _), Is.False);
    }
    [Test] public void BucketRetainsShortPeaksEvenWhenTheLastCapturedErrorReturnsToZero()
    {
        var history = new Drive424TrajectoryHistory();
        history.Add(0, Vector2.zero, Vector2.zero);
        history.Add(.01, new Vector2(-.4f, .08f), new Vector2(.3f, -.09f));
        history.Add(.02, Vector2.zero, Vector2.zero);
        Assert.That(history.Count, Is.EqualTo(1));
        var point = history.At(0);
        Assert.That(point.Physics, Is.EqualTo(Vector2.zero)); Assert.That(point.Graphics, Is.EqualTo(Vector2.zero));
        Assert.That(point.PhysicsMin.x, Is.EqualTo(-.4f)); Assert.That(point.PhysicsMax.y, Is.EqualTo(.08f));
        Assert.That(point.GraphicsMax.x, Is.EqualTo(.3f)); Assert.That(point.GraphicsMin.y, Is.EqualTo(-.09f));
        Assert.That(history.Range(.02, false), Is.GreaterThanOrEqualTo(.4f));
        Assert.That(history.Range(.02, true), Is.GreaterThanOrEqualTo(.09f));
        history.Add(.2, Vector2.one, Vector2.one);
        Assert.That(history.Count, Is.EqualTo(2));
        Assert.That(history.At(0).PhysicsMin.x, Is.EqualTo(-.4f));
        history.Break(); history.Add(.21, Vector2.zero, Vector2.zero);
        Assert.That(history.At(2).PhysicsMin, Is.EqualTo(Vector2.zero));
        Assert.That(history.Due(.211), Is.False, "Capture work must stay bounded to 120 Hz");
    }
    [Test] public void LongitudinalBucketsKeepIndependentExtremaWithoutBreakingOtherAxes()
    {
        var history = new Drive424TrajectoryHistory();
        history.Add(0, Vector2.zero, Vector2.zero, 0, 0);
        history.Add(.01, Vector2.zero, Vector2.zero, -.7f, .4f);
        history.Add(.02, Vector2.zero, Vector2.zero, 0, 0);
        Assert.That(history.Count, Is.EqualTo(1));
        var point = history.At(0);
        Assert.That(point.PhysicsLongitudinalMin, Is.EqualTo(-.7f));
        Assert.That(point.GraphicsLongitudinalMax, Is.EqualTo(.4f));
        Assert.That(history.Range(.02, 2), Is.GreaterThanOrEqualTo(.7f));
        Assert.That(history.TryBounds(.02, 2, false, out var bounds), Is.True);
        Assert.That(bounds, Is.EqualTo(new Vector2(-.7f, 0)));
        history.Add(.03, Vector2.zero, Vector2.zero);
        point = history.At(0);
        Assert.That(point.PhysicsLongitudinalGap, Is.True);
        Assert.That(point.PhysicsGap, Is.False); Assert.That(point.GraphicsGap, Is.False);
        Assert.That(history.Range(21, 2), Is.EqualTo(.01f));
    }
    [Test] public void ReferenceDirectionFollowsRecordedHorizontalTravelIncludingTheLapSeam()
    {
        var trace = new Drive424TrajectoryErrors(Lap(Vector3.zero, new Vector3(10, 5, 0), new Vector3(10, 5, 10), new Vector3(0, 0, 10)));
        Assert.That(trace.TryMeasure(new Vector3(5, 2.5f, 0), out _, out var forward), Is.True);
        Assert.That(forward, Is.EqualTo(Vector3.right));
        Assert.That(trace.TryMeasure(new Vector3(0, 0, 5), out _, out forward), Is.True);
        Assert.That(forward, Is.EqualTo(Vector3.back));
    }
    static void RotateReference(RecordedLap lap, Quaternion rotation)
    {
        for (int i = 0; i < lap.Count; i++) { var sample = lap.samples[i]; sample.rotation = rotation; lap.samples[i] = sample; }
    }
    [TestCase(0f)] [TestCase(90f)] [TestCase(179f)] [TestCase(-179f)]
    public void SignedAttitudeErrorsIgnoreHeadingAndUseDegrees(float heading)
    {
        var lap = Straight(); RotateReference(lap, Quaternion.Euler(-4, heading, -6));
        var trace = new Drive424TrajectoryErrors(lap);
        Assert.That(trace.TryMeasure(new Vector3(1, 3, 7), Quaternion.Euler(-7, heading + 120, -4),
            out var position, out var angles), Is.True);
        Assert.That(position.x, Is.EqualTo(1).Within(.00001));
        Assert.That(angles.x, Is.EqualTo(3).Within(.001));
        Assert.That(angles.y, Is.EqualTo(-2).Within(.001));
    }
    [Test] public void RecordedOrientationIsInterpolatedAtTheSameHorizontalMatchAsPosition()
    {
        var lap = Straight();
        var a = lap.samples[0]; a.rotation = Quaternion.Euler(-2, 359, -4); lap.samples[0] = a;
        var b = lap.samples[1]; b.rotation = Quaternion.Euler(-6, 1, -8); lap.samples[1] = b;
        var trace = new Drive424TrajectoryErrors(lap);
        var rotation = Quaternion.Lerp(a.rotation, b.rotation, .5f);
        Assert.That(trace.TryMeasure(new Vector3(2, 9, 5), rotation, out var position, out var angles), Is.True);
        Assert.That(position, Is.EqualTo(new Vector2(2, 6)));
        Assert.That(angles.magnitude, Is.LessThan(.001));
    }
    [Test] public void RollWrapsAcrossTheAngleSeamInsteadOfProducingAFullTurnSpike()
    {
        var lap = Straight(); RotateReference(lap, Quaternion.Euler(0, 179, -179));
        Assert.That(new Drive424TrajectoryErrors(lap).TryMeasure(new Vector3(0, 3, 5),
            Quaternion.Euler(0, -179, 179), out _, out var angles), Is.True);
        Assert.That(angles.x, Is.Zero.Within(.001)); Assert.That(angles.y, Is.EqualTo(2).Within(.001));
    }
    [Test] public void InvalidOrVerticalAttitudesDoNotEraseValidPositionErrors()
    {
        var lap = Straight(); var trace = new Drive424TrajectoryErrors(lap);
        foreach (var rotation in new[] { default(Quaternion), new Quaternion(float.NaN, 0, 0, 1), Quaternion.Euler(90, 0, 0) }) {
            Assert.That(trace.TryMeasure(new Vector3(1, 4, 5), rotation, out var position, out var angles), Is.True);
            Assert.That(position, Is.EqualTo(Vector2.one)); Assert.That(float.IsNaN(angles.x), Is.True);
        }
        RotateReference(lap, default); trace = new Drive424TrajectoryErrors(lap);
        Assert.That(trace.TryMeasure(new Vector3(1, 4, 5), Quaternion.identity, out _, out var missing), Is.True);
        Assert.That(float.IsNaN(missing.y), Is.True);
    }
    [Test] public void AttitudeBucketsPreserveIndependentPitchAndRollSpikesAndRanges()
    {
        var history = new Drive424TrajectoryHistory();
        history.Add(0, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, Vector2.zero);
        history.Add(.01, Vector2.zero, Vector2.zero, 0, 0, new Vector2(-3, 1), new Vector2(2, -4));
        history.Add(.02, Vector2.zero, Vector2.zero, 0, 0, Vector2.zero, Vector2.zero);
        Assert.That(history.Count, Is.EqualTo(1));
        Assert.That(history.TryBounds(.02, 3, false, out var pitch), Is.True);
        Assert.That(pitch, Is.EqualTo(new Vector2(-3, 0)));
        Assert.That(history.TryBounds(.02, 4, true, out var roll), Is.True);
        Assert.That(roll, Is.EqualTo(new Vector2(-4, 0)));
        Assert.That(history.Range(.02, 3), Is.EqualTo(3)); Assert.That(history.Range(.02, 4), Is.EqualTo(4));
        history.Add(.03, Vector2.zero, Vector2.zero);
        var point = history.At(0);
        Assert.That(point.PhysicsAnglesGap, Is.True); Assert.That(point.PhysicsGap, Is.False);
    }
    [Test] public void YawErrorWrapsAcrossNorthAndDoesNotBecomePitchOrRoll()
    {
        var lap = Straight(); RotateReference(lap, Quaternion.Euler(-4, 359, -6));
        var trace = new Drive424TrajectoryErrors(lap);
        Assert.That(trace.TryMeasure(new Vector3(0, 3, 5), Quaternion.Euler(-4, 1, -6), out _, out var angles), Is.True);
        Assert.That(angles.z, Is.EqualTo(2).Within(.001));
        Assert.That(Mathf.Abs(angles.x) + Mathf.Abs(angles.y), Is.LessThan(.001));
        var history = new Drive424TrajectoryHistory();
        history.Add(0, Vector2.zero, Vector2.zero, 0, 0, angles, new Vector3(0, 0, -3));
        Assert.That(history.TryBounds(0, 5, true, out var bounds), Is.True);
        Assert.That(bounds, Is.EqualTo(new Vector2(-3, -3)));
    }
    [Test] public void CurrentLeMansReferenceProjectsItsRecordedVehicleOriginWithNoHeightOffset()
    {
        var lap = UnityEditor.AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_reference.asset");
        var trace = new Drive424TrajectoryErrors(lap);
        Assert.That(trace.Valid, Is.True);
        for (int i = 100; i < lap.Count - 100; i += 500) {
            Assert.That(trace.TryMeasure(lap[i].position, out var error), Is.True, "sample " + i);
            Assert.That(error.magnitude, Is.LessThan(.0001f), "sample " + i);
            Assert.That(trace.TryMeasure(lap[i].position, lap[i].rotation, out _, out var angles), Is.True);
            Assert.That(angles.magnitude, Is.LessThan(.005f), "recorded attitude " + i);
        }
    }    [Test] public void OriginalPoseErrorsAreInvariantUnderACommonWorldRotationAndTranslation()
    {
        var reference=new Vector3(100,40,200);var rotation=Quaternion.Euler(-20,115,13);
        var position=reference+rotation*new Vector3(-2,3,-4);
        var attitude=rotation*Quaternion.Euler(-7,3,-5);
        Assert.That(Drive424TrajectoryErrors.TryMeasurePose(reference,rotation,position,attitude,out var error,out float longitudinal,out var angles),Is.True);
        Assert.That(error.x,Is.EqualTo(-2).Within(.001));Assert.That(error.y,Is.EqualTo(3).Within(.001));
        Assert.That(longitudinal,Is.EqualTo(-4).Within(.001));
        Assert.That(angles.x,Is.EqualTo(7).Within(.001));Assert.That(angles.y,Is.EqualTo(5).Within(.001));Assert.That(angles.z,Is.EqualTo(3).Within(.001));
    }
    [Test] public void OriginalPoseYawWrapAndInvalidInputDoNotProduceFalseSpikesOrZeroErrors()
    {
        Assert.That(Drive424TrajectoryErrors.TryMeasurePose(Vector3.zero,Quaternion.Euler(0,179,0),Vector3.zero,Quaternion.Euler(0,-179,0),out _,out _,out var angles),Is.True);
        Assert.That(angles.z,Is.EqualTo(2).Within(.001));
        Assert.That(Drive424TrajectoryErrors.TryMeasurePose(Vector3.zero,default,Vector3.one,Quaternion.identity,out var error,out float longitudinal,out angles),Is.False);
        Assert.That(float.IsNaN(error.x)&&float.IsNaN(longitudinal)&&float.IsNaN(angles.x),Is.True);
    }

}
