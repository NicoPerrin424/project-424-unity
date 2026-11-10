#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424.Editor;

public sealed class Drive424ReferenceMotionTests
{
    static Drive424InputProtocol.State Sample(uint sequence, float x, float heading = 0)
        => new Drive424InputProtocol.State { sequence = sequence, position = Vector3.right * x, heading = Mathf.DeltaAngle(0, heading) };

    [Test]
    public void UnequalSampleIntervalsPredictConstantAccelerationAndWrappedYawAtTheSameTime()
    {
        var filter = new Drive424ReferenceFilter();
        float[] times = { 0, .05f, .12f };
        for (int i = 0; i < times.Length; i++) {
            float t = times[i];
            Assert.That(filter.Push(Sample((uint)i + 1, 40 * t - 15 * t * t, 175 + 40 * t + 50 * t * t), t), Is.True);
        }
        Assert.That(filter.HasAcceleration, Is.True);
        Assert.That(filter.Acceleration.x, Is.EqualTo(-30).Within(.01));
        Assert.That(filter.YawAcceleration, Is.EqualTo(100).Within(.1));
        filter.PredictMotion(.1f, out var position, out var velocity, out float heading, out float yawRate);
        Assert.That(position.x, Is.EqualTo(40 * .22f - 15 * .22f * .22f).Within(.001));
        Assert.That(velocity.x, Is.EqualTo(40 - 30 * .22f).Within(.001));
        Assert.That(heading, Is.EqualTo(Mathf.DeltaAngle(0, 175 + 40 * .22f + 50 * .22f * .22f)).Within(.01));
        Assert.That(yawRate, Is.EqualTo(62).Within(.01));
    }

    [Test]
    public void TwoSamplesUseConstantVelocityUntilAccelerationCanBeMeasured()
    {
        var filter = new Drive424ReferenceFilter(); filter.Push(Sample(1, 0), 0); filter.Push(Sample(2, 5), .05);
        Assert.That(filter.HasAcceleration, Is.False);
        filter.PredictMotion(.1f, out var position, out var velocity, out _, out _);
        Assert.That(position.x, Is.EqualTo(15).Within(.001));
        Assert.That(velocity.x, Is.EqualTo(100).Within(.001));
    }

    [Test]
    public void AccelerationAndHorizonRemainBoundedForAbruptButAcceptedMotion()
    {
        var filter = new Drive424ReferenceFilter(); filter.Push(Sample(1, 0), 0);
        filter.Push(Sample(2, 1, .5f), .05); filter.Push(Sample(3, 2.4f, 3), .1);
        Assert.That(filter.Acceleration.magnitude, Is.LessThanOrEqualTo(Drive424ReferenceFilter.MaximumAcceleration + .001));
        Assert.That(Mathf.Abs(filter.YawAcceleration), Is.LessThanOrEqualTo(Drive424ReferenceFilter.MaximumYawAcceleration));
        filter.PredictMotion(.15f, out var expected, out var expectedVelocity, out float expectedHeading, out float expectedYawRate);
        filter.PredictMotion(float.PositiveInfinity, out var capped, out var velocity, out float heading, out float yawRate);
        Assert.That(capped, Is.EqualTo(expected)); Assert.That(velocity, Is.EqualTo(expectedVelocity));
        Assert.That(heading, Is.EqualTo(expectedHeading)); Assert.That(yawRate, Is.EqualTo(expectedYawRate));
        Assert.That(velocity.magnitude, Is.LessThanOrEqualTo(150)); Assert.That(Mathf.Abs(yawRate), Is.LessThanOrEqualTo(360));
        filter.PredictMotion(float.NaN, out var unchanged, out _, out _, out _);
        Assert.That(unchanged, Is.EqualTo(filter.Reference.position));
    }

    [Test]
    public void GapAndConfirmedRespawnNeverReuseAccelerationFromTheOldTrajectory()
    {
        var filter = new Drive424ReferenceFilter();
        filter.Push(Sample(1, 0), 0); filter.Push(Sample(2, 1), .05); filter.Push(Sample(3, 2.1f), .1);
        Assert.That(filter.HasAcceleration, Is.True);
        Assert.That(filter.Push(Sample(4, 100), .15), Is.False);
        Assert.That(filter.Push(Sample(5, 101), .2), Is.True);
        Assert.That(filter.HasAcceleration, Is.False); Assert.That(filter.Acceleration, Is.EqualTo(Vector3.zero));
        Assert.That(filter.Push(Sample(6, 106), .45), Is.True);
        Assert.That(filter.HasAcceleration, Is.False); Assert.That(filter.Acceleration, Is.EqualTo(Vector3.zero));
        filter.Push(Sample(7, 107), .5); Assert.That(filter.HasAcceleration, Is.False);
        filter.Push(Sample(8, 108), .55); Assert.That(filter.HasAcceleration, Is.True);
        Assert.That(filter.Acceleration.magnitude, Is.LessThan(.001));
        filter.Push(Sample(9, 0), .01);
        Assert.That(filter.HasVelocity, Is.False); Assert.That(filter.HasAcceleration, Is.False);
    }

    [Test]
    public void ReorderedInvalidAndNoisySamplesDoNotPoisonTheMotionEstimate()
    {
        var filter = new Drive424ReferenceFilter(); double time = 0;
        for (uint i = 1; i <= 100; i++) {
            time += i % 2 == 0 ? .04 : .06;
            float noise = i % 3 == 0 ? .0002f : -.0002f;
            Assert.That(filter.Push(Sample(i, (float)time * 80 + noise), time), Is.True);
            if (i < 5) continue;
            filter.PredictMotion(.12f, out _, out var velocity, out _, out _);
            Assert.That(Mathf.Abs(velocity.x - 80), Is.LessThan(.15));
        }
        Vector3 previous = filter.Acceleration;
        Assert.That(filter.Push(Sample(99, 0), time + .05), Is.False);
        Assert.That(filter.Push(Sample(101, float.NaN), time + .05), Is.False);
        Assert.That(filter.Acceleration, Is.EqualTo(previous));
        filter.Reset(); Assert.That(filter.HasAcceleration, Is.False); Assert.That(filter.Acceleration, Is.EqualTo(Vector3.zero));
    }
    [Test]
    public void EchoedHorizontalVelocityIsAtReferenceTimeAndAccelerationComesFromTwoSamples()
    {
        var f = new Drive424ReferenceFilter();
        var a = Sample(1, 0); a.hasHorizontalVelocity = true; a.horizontalVelocity = new Vector2(10, 0);
        var b = Sample(2, 1.1f); b.position.y = .2f; b.hasHorizontalVelocity = true; b.horizontalVelocity = new Vector2(12, 0);
        f.Push(a, 0); f.Push(b, .1);
        Assert.That(f.HasAcceleration, Is.True); Assert.That(f.Acceleration.x, Is.EqualTo(20).Within(.001));
        f.PredictMotion(.1f, out var position, out var velocity, out _, out _);
        Assert.That(position.x, Is.EqualTo(2.4f).Within(.001));
        Assert.That(velocity.x, Is.EqualTo(14).Within(.001));
        Assert.That(position.y, Is.EqualTo(.4f).Within(.001), "Vertical motion remains position-derived");
        var bad = b; bad.sequence = 3; bad.horizontalVelocity.x = float.NaN;
        Assert.That(f.Push(bad, .15), Is.False);
        f.Reset(); Assert.That(f.HasVelocity, Is.False); Assert.That(f.HasAcceleration, Is.False);
    }
    [Test]
    public void VelocityFormatTransitionsDoNotDifferentiateEndpointAgainstIntervalVelocity()
    {
        var f = new Drive424ReferenceFilter();
        for (uint i = 0; i < 5; i++) {
            float t = i * .05f; var state = Sample(i + 1, 10*t + 10*t*t);
            state.hasHorizontalVelocity = i < 3; state.horizontalVelocity = new Vector2(10+20*t, 0);
            Assert.That(f.Push(state, t), Is.True);
        }
        Assert.That(f.Acceleration.x, Is.EqualTo(20).Within(.01));
        f.PredictMotion(.1f, out var p, out var v, out _, out _);
        Assert.That(p.x, Is.EqualTo(3.9).Within(.001)); Assert.That(v.x, Is.EqualTo(16).Within(.01));
    }

}
#endif
