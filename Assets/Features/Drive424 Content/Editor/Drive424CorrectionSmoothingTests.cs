using System;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424CorrectionSmoothingTests
{
    static Drive424CorrectionSmoothing.Frame Frame(double time, uint sequence, float jump = 0, float yawJump = 0)
    {
        float t = (float)time;
        return new Drive424CorrectionSmoothing.Frame {
            MotionTime = time, RenderTime = time, SourceRateRatio = 1, ReferenceSequence = sequence, PoseSequence = sequence,
            Target = new Drive424TrackingTarget { position = new Vector3(60 * t + jump, 0, 0),
                velocity = Vector3.right * 60, rotation = Quaternion.Euler(3, 30 * t + yawJump, 2),
                angularVelocity = Vector3.up * (30 * Mathf.Deg2Rad) }
        };
    }
    [TestCase(30)] [TestCase(60)] [TestCase(144)]
    public void OrdinaryMotionAndPacketCadenceDoNotIntroduceSteadySpeedLag(int hz)
    {
        var filter = new Drive424CorrectionSmoothing();
        for (int n = 0; n <= hz * 3; n++) {
            var frame = Frame((double)n / hz, (uint)(n * 20 / hz + 1));
            var shown = filter.Apply(frame, true, 40);
            Assert.That(Vector3.Distance(shown.position, frame.Target.position), Is.LessThan(.0001));
            Assert.That(Quaternion.Angle(shown.rotation, frame.Target.rotation), Is.LessThan(.03));
        }
    }
    [TestCase(0)] [TestCase(1)] [TestCase(2)]
    public void FullPoseMotionAndCorrectionBehaveTheSameOnEveryAxis(int axis) {
        var direction = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
        var filter = new Drive424CorrectionSmoothing();
        for (int i = 0; i < 6; i++) {
            float t = i * .02f;
            var frame = new Drive424CorrectionSmoothing.Frame {
                Target = new Drive424TrackingTarget { position = direction * t * 10, velocity = direction * 10,
                    rotation = Quaternion.AngleAxis(t * 30, direction), angularVelocity = direction * (30 * Mathf.Deg2Rad) },
                MotionTime = t, RenderTime = t, SourceRateRatio = 1, ReferenceSequence = (uint)(i + 1), PoseSequence = (uint)(i + 1)
            };
            var shown = filter.Apply(frame, true, 100);
            Assert.That(Vector3.Distance(shown.position, frame.Target.position), Is.LessThan(.00001));
            Assert.That(Quaternion.Angle(shown.rotation, frame.Target.rotation), Is.LessThan(.01));
        }
        var correction = new Drive424CorrectionSmoothing.Frame {
            Target = new Drive424TrackingTarget { position = direction * 1.7f, velocity = direction * 10,
                rotation = Quaternion.AngleAxis(13.6f, direction), angularVelocity = direction * (30 * Mathf.Deg2Rad) },
            MotionTime = .12, RenderTime = .12, SourceRateRatio = 1, ReferenceSequence = 7, PoseSequence = 7
        };
        var corrected = filter.Apply(correction, true, 100);
        Assert.That(Vector3.Distance(corrected.position, direction * 1.2f), Is.LessThan(.0001));
        Assert.That(Quaternion.Angle(corrected.rotation, Quaternion.AngleAxis(3.6f, direction)), Is.LessThan(.01));
    }

    [Test] public void AccelerationAndYawAccelerationContinueWithoutFilteringTheTrajectory()
    {
        var filter = new Drive424CorrectionSmoothing();
        for (int n = 0; n <= 120; n++) {
            var frame = Frame(n / 120d, (uint)(n / 6 + 1)); float t = (float)frame.MotionTime;
            frame.Acceleration = Vector3.right * 10; frame.AngularAcceleration = Vector3.up * (20 * Mathf.Deg2Rad);
            frame.Target.position += Vector3.right * (5 * t * t); frame.Target.velocity += Vector3.right * (10 * t);
            frame.Target.rotation = Quaternion.Euler(3, 30 * t + 10 * t * t, 2);
            frame.Target.angularVelocity += Vector3.up * (20 * Mathf.Deg2Rad * t);
            var shown = filter.Apply(frame, true, 40);
            Assert.That(Vector3.Distance(shown.position, frame.Target.position), Is.LessThan(.0001));
            Assert.That(Quaternion.Angle(shown.rotation, frame.Target.rotation), Is.LessThan(.03));
        }
    }
    [Test] public void PacketCorrectionsAreContinuousAndSettleWithTheFortyMillisecondSpring()
    {
        var filter = new Drive424CorrectionSmoothing(); filter.Apply(Frame(0, 1), true, 40);
        var changed = Frame(.01, 2, .2f, 12);
        var shown = filter.Apply(changed, true, 40);
        Assert.That(shown.position.x, Is.EqualTo(.6f).Within(.00001));
        Assert.That(Quaternion.Angle(shown.rotation, Frame(.01, 1).Target.rotation), Is.LessThan(.03));
        shown = filter.Apply(Frame(.05, 2, .2f, 12), true, 40);
        // Analytic critically damped residual after one smooth-time: (1 + 2) exp(-2).
        Assert.That(3.2f - shown.position.x, Is.EqualTo(.2f * 3 * Mathf.Exp(-2)).Within(.00001));
        shown = filter.Apply(Frame(.13, 2, .2f, 12), true, 40);
        Assert.That(Mathf.Abs(8 - shown.position.x), Is.LessThan(.004));
        Assert.That(Quaternion.Angle(shown.rotation, Frame(.13, 2, .2f, 12).Target.rotation), Is.LessThan(.3));
    }
    [TestCase(30)] [TestCase(60)] [TestCase(144)]
    public void CorrectionDecayIsIndependentOfRenderFrameRate(int hz)
    {
        var filter = new Drive424CorrectionSmoothing(); filter.Apply(Frame(0, 1), true, 40);
        filter.Apply(Frame(.01, 2, .2f, 12), true, 40);
        double time = .01;
        Drive424TrackingTarget shown = default;
        while (time < .21 - .00000001) {
            time = Math.Min(.21, time + 1d / hz);
            shown = filter.Apply(Frame(time, 2, .2f, 12), true, 40);
        }
        Assert.That(Mathf.Abs(12.8f - shown.position.x), Is.LessThan(.0002));
        Assert.That(Quaternion.Angle(shown.rotation, Frame(.21, 2, .2f, 12).Target.rotation), Is.LessThan(.03));
    }
    [Test] public void OffResetEpochGapAndRelocationNeverAnimateAcrossUnrelatedStates()
    {
        var filter = new Drive424CorrectionSmoothing(); filter.Apply(Frame(0, 1), true, 40);
        filter.Apply(Frame(.01, 2, .2f), true, 40);
        var off = Frame(.02, 2, .2f); var result = filter.Apply(off, false, 40);
        Assert.That(result.position, Is.EqualTo(off.Target.position));
        filter.Apply(Frame(.03, 2, .2f), true, 40);
        var epoch = Frame(.04, 3, .4f); epoch.Epoch = 1;
        Assert.That(filter.Apply(epoch, true, 40).position, Is.EqualTo(epoch.Target.position));
        var gap = Frame(.5, 4, .6f); gap.Epoch = 1;
        Assert.That(filter.Apply(gap, true, 40).position, Is.EqualTo(gap.Target.position));
        var teleport = Frame(.51, 5, 50); teleport.Epoch = 1;
        Assert.That(filter.Apply(teleport, true, 40).position, Is.EqualTo(teleport.Target.position));
        var turn = Frame(.52, 6, 50, 90); turn.Epoch = 1;
        Assert.That(Quaternion.Angle(filter.Apply(turn, true, 40).rotation, turn.Target.rotation), Is.LessThan(.001));
        filter.Reset(); var fresh = Frame(.53, 7, 51);
        Assert.That(filter.Apply(fresh, true, 40).position, Is.EqualTo(fresh.Target.position));
    }
    [Test] public void VelocityCorrectionIsEasedWithoutCancellingForwardMotion()
    {
        var filter = new Drive424CorrectionSmoothing(); filter.Apply(Frame(0, 1), true, 40);
        var changed = Frame(.01, 2); changed.Target.velocity = Vector3.right * 50;
        Assert.That(filter.Apply(changed, true, 40).position.x, Is.EqualTo(.6f).Within(.00001));
        var next = Frame(.02, 2); next.Target.position.x = 1.1f; next.Target.velocity = Vector3.right * 50;
        float shown = filter.Apply(next, true, 40).position.x;
        Assert.That(shown, Is.GreaterThan(1.1f)); Assert.That(shown, Is.LessThan(1.2f));
        var settled = Frame(.14, 2); settled.Target.position.x = 7.1f; settled.Target.velocity = Vector3.right * 50;
        Assert.That(filter.Apply(settled, true, 40).position.x, Is.EqualTo(7.1f).Within(.003));
    }
    [Test] public void RotationCorrectionsChooseTheShortPathAcrossHeadingWrap()
    {
        var filter = new Drive424CorrectionSmoothing(); var first = Frame(0, 1, 0, 179);
        filter.Apply(first, true, 40);
        var changed = Frame(0, 2, 0, -179); changed.RenderTime = .01;
        var shown = filter.Apply(changed, true, 40);
        Assert.That(Quaternion.Angle(shown.rotation, first.Target.rotation), Is.LessThan(.03));
        changed.MotionTime = .04; changed.RenderTime = .05; shown = filter.Apply(changed, true, 40);
        Assert.That(Quaternion.Angle(shown.rotation, first.Target.rotation), Is.InRange(.5f, 1.8f));
        Assert.That(Quaternion.Angle(shown.rotation, changed.Target.rotation), Is.LessThan(1.2f));
    }
    [Test] public void NetworkAgeReanchoringBecomesACorrectionWhileRenderMotionContinues()
    {
        var filter = new Drive424CorrectionSmoothing(); filter.Apply(Frame(1, 1), true, 200);
        // The network target jumps backwards, while local render/simulation time advances.
        var jittered = Frame(1.016, 2); jittered.Target.position.x = 59.88f;
        var shown = filter.Apply(jittered, true, 200);
        Assert.That(shown.position.x, Is.EqualTo(60.96f).Within(.0001));
        Assert.That(shown.position.x - jittered.Target.position.x, Is.GreaterThan(1));
        var next = Frame(1.032, 2); next.Target.position.x = 60.84f;
        shown = filter.Apply(next, true, 200);
        Assert.That(shown.position.x, Is.GreaterThan(next.Target.position.x + 1));
        var off = filter.Apply(next, false, 200);
        Assert.That(off.position, Is.EqualTo(next.Target.position));
    }
    [Test] public void CloneResponseIsFixed()
    {
        var root = new GameObject("Inactive smoothing settings"); root.SetActive(false);
        try {
            var runtime = root.AddComponent<Drive424LiveRuntime>();
            Assert.That(runtime.EditorSmoothingEnabled, Is.True);
            Assert.That(runtime.EditorSmoothingMilliseconds, Is.EqualTo(100));
            Assert.That(runtime.EditorSmoothingEnabled, Is.True);
            Assert.That(runtime.EditorSmoothingMilliseconds, Is.EqualTo(100));
            Assert.That(Drive424CorrectionSmoothing.Response(999),Is.EqualTo(200));
            Assert.That(Drive424CorrectionSmoothing.Response(-1),Is.EqualTo(5));
            Assert.That(Drive424CorrectionSmoothing.Response(float.NaN),Is.EqualTo(100));
        } finally { Object.DestroyImmediate(root); }
    }

    [TestCase(.1f)] [TestCase(.3f)] [TestCase(1f)] [TestCase(2f)] [TestCase(5f)] [TestCase(10f)]
    public void CorrectionPoseAndVelocitySettleInSourceSimulationTime(float rate)
    {
        var baseline = new Drive424CorrectionSmoothing();
        var scaled = new Drive424CorrectionSmoothing();
        for (int i = 0; i <= 100; i++) {
            double time = i * .002;
            var frame = Frame(time, i == 0 ? 1u : 2u, i == 0 ? 0 : .5f, i == 0 ? 0 : 10);
            if (i > 0) {
                frame.Target.velocity -= Vector3.right * 2;
                frame.Target.position.x -= 2 * (float)(time - .002);
                frame.Target.angularVelocity -= Vector3.up * (5 * Mathf.Deg2Rad);
                frame.Target.rotation = Quaternion.Euler(3, 30 * (float)time + 10 - 5 * (float)(time - .002), 2);
            }
            var expected = baseline.Apply(frame, true, 100);
            frame.RenderTime = time / rate;
            var actual = scaled.Apply(frame, true, 100);
            Assert.That(Vector3.Distance(actual.position, expected.position), Is.LessThan(.00001), "Position at simulation time " + time);
            Assert.That(Quaternion.Angle(actual.rotation, expected.rotation), Is.LessThan(.03), "Rotation at simulation time " + time);
        }
    }
    [TestCase(.1f)] [TestCase(.3f)] [TestCase(2f)]
    public void ObserverAndSourceRatesUseTheSourceClockForCorrectionDecay(float ratio)
    {
        var baseline = new Drive424CorrectionSmoothing();
        var observed = new Drive424CorrectionSmoothing();
        for (int i = 0; i <= 80; i++) {
            var frame = Frame(i * .002, i == 0 ? 1u : 2u, i == 0 ? 0 : .5f, i == 0 ? 0 : 10);
            var expected = baseline.Apply(frame, true, 100);
            frame.MotionTime /= ratio; frame.RenderTime /= ratio; frame.SourceRateRatio = ratio;
            var actual = observed.Apply(frame, true, 100);
            Assert.That(Vector3.Distance(actual.position, expected.position), Is.LessThan(.00001));
            Assert.That(Quaternion.Angle(actual.rotation, expected.rotation), Is.LessThan(.03));
        }
    }
    [Test] public void CorrectionDoesNotSettleWhileSimulationIsPaused()
    {
        var filter = new Drive424CorrectionSmoothing();
        filter.Apply(Frame(0, 1), true, 100);
        var correction = Frame(.01, 2, .5f, 10);
        var before = filter.Apply(correction, true, 100);
        correction.RenderTime += .1;
        var paused = filter.Apply(correction, true, 100);
        Assert.That(paused.position, Is.EqualTo(before.position));
        Assert.That(Quaternion.Angle(paused.rotation, before.rotation), Is.LessThan(.001));
    }


    [Test] public void FastPlaybackDoesNotResetACorrectionAtAnOrdinaryRenderInterval()
    {
        var filter = new Drive424CorrectionSmoothing();
        var frame = new Drive424CorrectionSmoothing.Frame {
            Target = new Drive424TrackingTarget { rotation = Quaternion.identity }, SourceRateRatio = 1,
            ReferenceSequence = 1, PoseSequence = 1
        };
        filter.Apply(frame, true, 100);
        frame.ReferenceSequence = frame.PoseSequence = 2;
        frame.Target.position = Vector3.right * .5f;
        filter.Apply(frame, true, 100);
        frame.MotionTime = .3; frame.RenderTime = .03; // One 30 ms render interval at 10x.
        var result = filter.Apply(frame, true, 100);
        Assert.That(.5f - result.position.x, Is.EqualTo(.5f * 7 * Mathf.Exp(-6)).Within(.00001));
    }
}
