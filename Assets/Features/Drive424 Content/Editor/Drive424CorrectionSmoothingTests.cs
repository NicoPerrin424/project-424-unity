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
    [Test] public void ReturnedVelocitiesFollowTheSmoothedPoseBetweenPhysicsCorrections()
    {
        var filter=new Drive424CorrectionSmoothing();filter.Apply(Frame(0,1),true,100);
        filter.Apply(Frame(.01,2,.3f,12),true,100);
        var previous=filter.Apply(Frame(.049,2,.3f,12),true,100);
        var middle=filter.Apply(Frame(.05,2,.3f,12),true,100);
        var next=filter.Apply(Frame(.051,2,.3f,12),true,100);
        var measured=(next.position-previous.position)/.002f;
        Assert.That(Vector3.Distance(middle.velocity,measured),Is.LessThan(.01));
        var delta=next.rotation*Quaternion.Inverse(previous.rotation);delta.ToAngleAxis(out float degrees,out var axis);
        var angular=axis*(Mathf.DeltaAngle(0,degrees)*Mathf.Deg2Rad/.002f);
        Assert.That(Vector3.Distance(middle.angularVelocity,angular),Is.LessThan(.02),"Angular velocity includes the decaying orientation correction");
    }
    [Test] public void KnownFastSpinIsNotMistakenForExplosiveSolverMotion()
    {
        var target=new Drive424TrackingTarget {rotation=Quaternion.identity,angularVelocity=Vector3.right*25};
        Assert.That(Drive424CloneRecovery.Evaluate(Vector3.zero,Quaternion.identity,Vector3.zero,target.angularVelocity,target,
            new Drive424CloneRecoverySettings()),Is.EqualTo(Drive424CloneRecoveryAxes.None));
        Assert.That((Drive424CloneRecovery.Evaluate(Vector3.zero,Quaternion.identity,Vector3.zero,Vector3.right*1000,target,
            new Drive424CloneRecoverySettings())&Drive424CloneRecoveryAxes.Motion)!=0,Is.True);
    }
    [Test] public void DeterministicJitterTraceMeasuresVelocityMismatchBetweenConstraintTicks()
    {
        var filter=new Drive424CorrectionSmoothing();Drive424TrackingTarget previous=default;
        double positionSquared=0,rotationSquared=0;int count=0;
        var offsets=new[]{0f,.12f,-.08f,.2f,.04f,-.1f,.06f,.15f};
        for(int tick=0;tick<3000;tick++) {
            float offset=offsets[(tick/5)%offsets.Length];
            var frame=Frame(tick*.01,(uint)(tick/5+1),offset,offset*8);
            var pose=filter.Apply(frame,true,100);
            if(tick>=100) {
                var turn=previous.angularVelocity*.01f;
                var rotation=Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn.normalized)*previous.rotation;
                double position=Vector3.Distance(pose.position,previous.position+previous.velocity*.01f);
                double angle=Quaternion.Angle(pose.rotation,rotation);
                positionSquared+=position*position;rotationSquared+=angle*angle;count++;
            }
            previous=pose;
        }
        double linearRms=Math.Sqrt(positionSquared/count),angularRms=Math.Sqrt(rotationSquared/count);
        Assert.That(linearRms,Is.LessThan(.03));Assert.That(angularRms,Is.LessThan(1));
        var output=Environment.GetEnvironmentVariable("SHARED_MOTION_OUTPUT");
        if(!string.IsNullOrEmpty(output)) {
            System.IO.Directory.CreateDirectory(output);
            System.IO.File.WriteAllText(System.IO.Path.Combine(output,"smoothing-consistency.json"),
                "{\"samples\":"+count+",\"stepSeconds\":0.01,\"linearRmsMetres\":"+linearRms.ToString("R",System.Globalization.CultureInfo.InvariantCulture)
                +",\"angularRmsDegrees\":"+angularRms.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"}");
        }
    }

    [TestCase(.5f,40f)] [TestCase(1f,100f)] [TestCase(2f,200f)]
    public void NativeStepSamplesFollowThePositionDerivativeWithoutChangingTheCorrection(float rate,float response)
    {
        var filter=new Drive424CorrectionSmoothing();var first=Frame(0,1);
        first.SourceRateRatio=rate;first.Acceleration=Vector3.right*12;
        filter.Apply(first,true,response);
        var frame=Frame(.01,2,.2f);frame.SourceRateRatio=rate;frame.Acceleration=Vector3.right*12;
        filter.Apply(frame,true,response);
        Assert.That(filter.TrySample(.015,out var a),Is.True);
        Assert.That(filter.TrySample(.016,out var middle),Is.True);
        Assert.That(filter.TrySample(.017,out var b),Is.True);
        var velocity=(b.position-a.position)/(.002f*rate);
        Assert.That(Vector3.Distance(velocity,middle.velocity),Is.LessThan(.006),"Transport velocity is the derivative of the same displayed position");
        filter.TrySample(.012,out _);filter.TrySample(.016,out var repeated);
        Assert.That(repeated.position,Is.EqualTo(middle.position),"Sampling never consumes correction state");
        Assert.That(repeated.velocity,Is.EqualTo(middle.velocity));
        Assert.That(filter.TrySample(.009,out _),Is.False);
        Assert.That(filter.TrySample(.161,out _),Is.False);
        filter.Reset();Assert.That(filter.TrySample(.016,out _),Is.False);
    }
    [Test] public void NativeStepAngularVelocityMatchesItsChangingAxisRotation()
    {
        var filter=new Drive424CorrectionSmoothing();var frame=Frame(0,1);
        frame.Target.angularVelocity=new Vector3(3,4,5);frame.AngularAcceleration=new Vector3(-7,6,2);
        filter.Apply(frame,true,100);
        filter.TrySample(.018,out var a);filter.TrySample(.02,out var middle);filter.TrySample(.022,out var b);
        var delta=b.rotation*Quaternion.Inverse(a.rotation);delta.ToAngleAxis(out float angle,out var axis);
        var velocity=axis*(Mathf.DeltaAngle(0,angle)*Mathf.Deg2Rad/.004f);
        Assert.That(Vector3.Distance(velocity,middle.angularVelocity),Is.LessThan(.025));
    }

}
