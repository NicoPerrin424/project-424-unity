using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public sealed class Drive424PairTimingTests
{
    static Drive424PairProtocol.State Exchange(Drive424PairClock clock, uint sequence, double send, double offset, double outbound, double inbound, double dwell = .02)
    {
        clock.Record(sequence, send);
        var state = new Drive424PairProtocol.State { timed = true, ackSequence = sequence,
            ackReceivedAt = send + outbound + offset, sentAt = send + outbound + offset + dwell,
            simulationRate = 1, rotation = Quaternion.identity };
        Assert.That(clock.Observe(state, send + outbound + dwell + inbound), Is.True);
        return state;
    }
    [TestCase(10000)] [TestCase(-10000)]
    public void IndependentClocksMeasureTransitWithoutCountingPeerDwell(double offset)
    {
        var clock = new Drive424PairClock();
        Drive424PairProtocol.State state = default;
        for (uint i = 1; i <= 3; i++) state = Exchange(clock, i, 100 + (i - 3d) * .3 + .15, offset, .025, .025, .04);
        Assert.That(clock.Ready, Is.True);
        Assert.That(clock.Offset, Is.EqualTo(offset).Within(1e-8));
        Assert.That(clock.RoundTrip, Is.EqualTo(.05).Within(1e-8));
        state.poseAge = .004;
        Assert.That(clock.TryAge(state, 100 + 3 * .05 + .025 + .04 + .025, out var age), Is.True);
        Assert.That(age, Is.EqualTo(.029).Within(1e-6));
    }
    [Test]
    public void QueueJitterDoesNotReplaceTheBestClockSampleAndSilenceExpiresIt()
    {
        var clock = new Drive424PairClock();
        for (uint i = 1; i <= 3; i++) Exchange(clock, i, 20 + (i - 3d) * .3 + .15, 500, .02, .02);
        var delayed = Exchange(clock, 4, 20.2, 500, .02, .08);
        Assert.That(clock.Offset, Is.EqualTo(500).Within(1e-8));
        Assert.That(clock.TryAge(delayed, 20.32, out var age), Is.True);
        Assert.That(age, Is.EqualTo(.08).Within(1e-6));
        Assert.That(clock.TryAge(delayed, 20.5, out age), Is.False, "Do not pull toward a prediction capped in the past");
        Assert.That(clock.TryAge(delayed, 23, out age), Is.False);
        Assert.That(clock.Ready, Is.False);
        clock.Reset(); Assert.That(clock.Ready, Is.False);
    }
    [Test]
    public void UnknownDuplicateReplayedAndImpossibleAcknowledgementsCannotSetTheClock()
    {
        var clock = new Drive424PairClock();
        var state = new Drive424PairProtocol.State { timed = true, ackSequence = 12, ackReceivedAt = 500, sentAt = 500.02 };
        Assert.That(clock.Observe(state, 1), Is.False);
        clock.Record(12, 1); state.ackReceivedAt = 500.03;
        Assert.That(clock.Observe(state, 1.1), Is.False);
        state = Exchange(clock, 13, 1.1, 500, .02, .02);
        Assert.That(clock.Observe(state, 1.2), Is.False);
        Assert.That(clock.Ready, Is.False);
        state.ackSequence = 12; Assert.That(clock.Observe(state, 1.2), Is.False);
    }
    [Test]
    public void TimingExtensionIsAuthenticatedAndLegacyPacketsRemainDecodable()
    {
        var key = Enumerable.Repeat((byte)8, 32).ToArray();
        foreach (bool timed in new[] { false, true }) {
            var state = new Drive424PairProtocol.State { timed = timed, sequence = 2, slot = 1, rotation = Quaternion.identity,
                simulationRate = .5f, ackSequence = 1, ackReceivedAt = 100, sentAt = 100.04, poseAge = .004 };
            var packet = Drive424PairProtocol.Encode(state, new byte[0], key, 1);
            Assert.That(packet.Length, Is.EqualTo((timed ? Drive424PairProtocol.TimedHeader : Drive424PairProtocol.Header) + 32));
            Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out var result), Is.True);
            Assert.That(result.timed, Is.EqualTo(timed));
            if (timed) {
                Assert.That(result.ackReceivedAt, Is.EqualTo(100));
                packet[100] ^= 1; Assert.That(Drive424PairProtocol.Decode(packet, key, 0, out result), Is.False);
            }
        }
    }
    [Test]
    public void AccelerationPredictionAdvancesPositionAndVelocityToTheSameInstant()
    {
        var predictor = new Drive424PairPrediction();
        for (uint i = 1; i <= 3; i++) {
            float t = i * .05f;
            predictor.Push(new Drive424PairProtocol.State { sequence = i, sourceTime = t,
                position = Vector3.forward * (60 * t - 5 * t * t), velocity = Vector3.forward * (60 - 10 * t),
                rotation = Quaternion.identity });
        }
        predictor.Predict(.05f, out var position, out var rotation, out var velocity, out var omega);
        Assert.That(position.z, Is.EqualTo(11.8f).Within(.0001));
        Assert.That(velocity.z, Is.EqualTo(58).Within(.0001));
        Assert.That(rotation, Is.EqualTo(Quaternion.identity));
    }
    [Test]
    public void TwoIndependentClientsStayAlignedUnderDelayJitterAndLoss()
    {
        var clocks = new[] { new Drive424PairClock(), new Drive424PairClock() };
        var predictors = new[] { new Drive424PairPrediction(), new Drive424PairPrediction() };
        double[] offsets = { 6000, -6000 };
        for (uint i = 1; i <= 100; i++) {
            double send = 100 + i * .05;
            for (int client = 0; client < 2; client++) {
                if (i % 7 == 0) continue; // Lost packet, no retry.
                double inbound = .025 + (i % 5 == 0 ? .035 : 0);
                var state = Exchange(clocks[client], i, send, offsets[client], .025, inbound);
                double sourceInstant = send + .025 + .02;
                float t = (float)(sourceInstant - 100);
                state.sequence = i; state.sourceTime = t;
                state.position = Vector3.forward * (60 * t - 2 * t * t + client * 12);
                state.velocity = Vector3.forward * (60 - 4 * t);
                predictors[client].Push(state);
                if (!clocks[client].Ready) continue;
                Assert.That(clocks[client].TryAge(state, sourceInstant + inbound, out var age), Is.True);
                predictors[client].Predict(age, out var position, out var rotation, out var velocity, out var omega);
                float now = t + (float)inbound;
                Assert.That(Mathf.Abs(position.z - (60 * now - 2 * now * now + client * 12)), Is.LessThan(.001f));
                // Receipt-only extrapolation misses at least one metre at this pace.
                Assert.That(Mathf.Abs(state.position.z - position.z), Is.GreaterThan(.9f));
            }
        }
    }
    [Test]
    public void SlowMotionScalesTheSourceAgeAndRelocationDoesNotCreateAcceleration()
    {
        var clock = new Drive424PairClock();
        Drive424PairProtocol.State state = default;
        for (uint i = 1; i <= 3; i++) state = Exchange(clock, i, 10 + (i - 3d) * .3 + .15, 1000, .02, .02);
        state.simulationRate = .5f; state.poseAge = .004;
        Assert.That(clock.TryAge(state, 10.21, out var age), Is.True);
        Assert.That(age, Is.EqualTo(.012).Within(.000001));
        var predictor = new Drive424PairPrediction();
        state.sequence = 1; state.sourceTime = 1; state.position = Vector3.zero; state.velocity = Vector3.forward;
        predictor.Push(state);
        state.sequence = 2; state.sourceTime = 1.05; state.position = Vector3.forward * 100; state.velocity = Vector3.forward * 50;
        predictor.Push(state);
        predictor.Predict(.1f, out var position, out _, out var velocity, out _);
        Assert.That(position.z, Is.EqualTo(105).Within(.0001));
        Assert.That(velocity.z, Is.EqualTo(50));
    }

    [Test]
    public void ReplacingBestTimingSampleCannotJumpPublishedClockOffset()
    {
        var clock = new Drive424PairClock();
        for (uint n = 1; n <= 3; n++) Exchange(clock, n, 100 + (n - 3d) * .3 + .15, 0, .02, .02);
        double previous = clock.Offset, previousTime = 100 + 3 * .05 + .06;
        bool rawChanged = false;
        for (uint n = 4; n <= 80; n++) {
            double send = 100 + n * .05, received = send + .08;
            Exchange(clock, n, send, .024, .03, .03);
            Assert.That(clock.Ready, Is.True);
            Assert.That(Math.Abs(clock.Offset - previous), Is.LessThanOrEqualTo(.002 * (received - previousTime) + .00000001));
            if (Math.Abs(clock.RawOffset - .024) < .000001) {
                rawChanged = true; Assert.That(clock.Offset, Is.LessThan(.01), "24 ms raw replacement must not move the target immediately");
            }
            previous = clock.Offset; previousTime = received;
        }
        Assert.That(rawChanged, Is.True);
        Assert.That(clock.Offset, Is.GreaterThan(0));
    }
    [Test]
    public void PredictionFailureDistinguishesExpiredAndFutureSamples()
    {
        var clock = new Drive424PairClock();
        Drive424PairProtocol.State state = default;
        for (uint n = 1; n <= 3; n++) state = Exchange(clock, n, 10 + (n - 3d) * .3 + .15, 500, .02, .02);
        Assert.That(clock.TryAge(state, 10.5, out _, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.AgeTooOld));
        state.sentAt += 1;
        Assert.That(clock.TryAge(state, 10.22, out _, out failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.AgeNegative));
        clock.Reset(); Assert.That(clock.RawOffset, Is.Zero);
        Assert.That(clock.TryAge(state, 10.22, out _, out failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.ClockNotReady));
    }


    [TestCase(.1f)] [TestCase(.3f)] [TestCase(1f)] [TestCase(2f)] [TestCase(5f)] [TestCase(10f)]
    public void TwentyHertzPacketsRetainPhysicalAccelerationAtEveryPlaybackRate(float rate)
    {
        var predictor = new Drive424PairPrediction();
        var tracking = new Drive424TrackingFilter();
        for (uint i = 0; i < 5; i++) {
            double time = i * .05 * rate;
            float t = (float)time;
            var state = new Drive424PairProtocol.State {
                sequence = i + 1, sourceTime = time, simulationRate = rate, timed = true,
                position = Vector3.forward * (20 * t + t * t), velocity = Vector3.forward * (20 + 2 * t),
                rotation = Quaternion.identity, angularVelocity = Vector3.up * (.1f * t)
            };
            predictor.Push(state);
            Assert.That(tracking.Push(Drive424TrackingReference.FromPair(state), time, rate), Is.True);
        }
        Assert.That(predictor.Acceleration.z, Is.EqualTo(2).Within(.001));
        Assert.That(predictor.AngularAcceleration.y, Is.EqualTo(.1f).Within(.001));
        Assert.That(tracking.HasAcceleration, Is.True);
        Assert.That(tracking.Acceleration.z, Is.EqualTo(2).Within(.001));
    }
    [TestCase(.1f)] [TestCase(2f)] [TestCase(10f)]
    public void PredictionStillRejectsLongWallGapsAtEveryPlaybackRate(float rate)
    {
        var predictor = new Drive424PairPrediction();
        predictor.Push(new Drive424PairProtocol.State { sequence = 1, simulationRate = rate,
            rotation = Quaternion.identity, velocity = Vector3.forward * 20 });
        float elapsed = .2f * rate;
        predictor.Push(new Drive424PairProtocol.State { sequence = 2, simulationRate = rate, sourceTime = elapsed,
            rotation = Quaternion.identity, position = Vector3.forward * (20 * elapsed + elapsed * elapsed),
            velocity = Vector3.forward * (20 + 2 * elapsed) });
        Assert.That(predictor.Acceleration, Is.EqualTo(Vector3.zero));
    }


    [TestCase(.1f)] [TestCase(.3f)] [TestCase(1f)] [TestCase(2f)]
    public void AcceptedPeerSnapshotsForwardTheirPlaybackRateToTracking(float rate)
    {
        using var peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        var accept = typeof(Drive424PairClient).GetMethod("Accept", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        double now = Drive424PairClient.Now;
        for (uint i = 0; i < 5; i++) {
            float t = (float)(i * .05 * rate);
            var state = new Drive424PairProtocol.State {
                sequence = i + 1, sourceTime = t, simulationRate = rate, timed = true,
                sentAt = now + i * .05, slot = 1,
                position = Vector3.forward * (20 * t + t * t), velocity = Vector3.forward * (20 + 2 * t),
                rotation = Quaternion.identity
            };
            Assert.That(accept.Invoke(peer, new object[] { state, now + i * .05, .05d }), Is.True);
        }
        Assert.That(peer.Tracking.HasAcceleration, Is.True);
        Assert.That(peer.Tracking.Acceleration.z, Is.EqualTo(2).Within(.001));
    }
    [TestCase(.5f)] [TestCase(1f)] [TestCase(2f)]
    public void BothClocksShareThePredictionAgeBoundaryAtEverySupportedRate(float rate)
    {
        var clock = new Drive424PairClock();
        Drive424PairProtocol.State state = default;
        for (uint n = 1; n <= 3; n++) state = Exchange(clock, n, 10 + (n - 3d) * .3 + .15, 500, .02, .02);
        state.sequence = 3; state.simulationRate = rate;
        double localSent = state.sentAt - clock.Offset;
        double before = Drive424PairPredictionTime.MaximumAgeSeconds - .001;
        double after = Drive424PairPredictionTime.MaximumAgeSeconds + .001;
        Assert.That(clock.TryAge(state, localSent + before, out float age), Is.True);
        Assert.That(age, Is.EqualTo(before * rate).Within(.00001));
        Assert.That(clock.TryAge(state, localSent + after, out _, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.AgeTooOld));
        var anchor = Drive424PairPredictionTime.Capture(clock, state, localSent + .1, 7, 1);
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, clock, state,
            localSent + before, 7 + before - .1, anchor, out age), Is.True);
        Assert.That(age, Is.EqualTo(before * rate).Within(.00001));
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, clock, state,
            localSent + after, 7 + after - .1, anchor, out _, out failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.AgeTooOld));
    }

    [TestCase(.5f,1f)] [TestCase(1f,1f)] [TestCase(2f,.5f)] [TestCase(1f,2f)]
    public void ReceiptPhaseCannotCreateFalseSpeedCorrections(float localRate,float sourceRate)
    {
        var smoother=new Drive424CorrectionSmoothing();
        for(int i=0;i<50;i++) {
            double physics=i*.05*localRate,phase=(.0001+i%5*.0004)*localRate;
            var state=new Drive424PairProtocol.State {sequence=(uint)i+1,sourceTime=20+i*.05*sourceRate,simulationRate=sourceRate};
            var anchor=Drive424PairPredictionTime.AtReceipt(state.sequence,.075+phase/localRate,physics+phase,physics,localRate);
            Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime,null,state,0,physics,anchor,out float age),Is.True);
            Assert.That(age,Is.EqualTo(.075f*sourceRate).Within(.000001));
            var target=new Drive424TrackingTarget {position=Vector3.forward*(float)((state.sourceTime+age)*80),velocity=Vector3.forward*80,rotation=Quaternion.identity};
            var shown=smoother.Apply(new Drive424CorrectionSmoothing.Frame {Target=target,MotionTime=physics,RenderTime=i*.05,
                ReferenceSequence=state.sequence,PoseSequence=state.sequence,SourceRateRatio=sourceRate/localRate},true,100);
            Assert.That(Vector3.Distance(shown.velocity,target.velocity),Is.LessThan(.01),"Render/physics phase must not turn constant source speed into a correction pulse");
        }
    }
    [Test] public void ReceiptAnchoringRejectsRewoundOrNonFiniteClocks()
    {
        Assert.That(Drive424PairPredictionTime.AtReceipt(1,.1,.99,1,1).valid,Is.False);
        Assert.That(Drive424PairPredictionTime.AtReceipt(1,.1,double.NaN,1,1).valid,Is.False);
        Assert.That(Drive424PairPredictionTime.AtReceipt(1,.1,1,1,0).valid,Is.False);
        var anchor=Drive424PairPredictionTime.AtReceipt(1,.1,1.001,1,1);
        var state=new Drive424PairProtocol.State {sequence=1,simulationRate=1};
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime,null,state,0,.999,anchor,out _),Is.False,
            "Anchoring never permits physics-clock rewind");
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime,null,state,0,1.152,anchor,out _),Is.False,
            "Original prediction-age ceiling remains enforced");
    }

    [Test] public void AcquisitionSelectsLowerTransitSamplesBeforeExposingTheClock()
    {
        var clock=new Drive424PairClock();
        for(uint seq=1;seq<=15;seq++) {
            double sent=100+seq*.05;
            Exchange(clock,seq,sent,17,.05,seq<=3?.09:.05,.005);
            if(seq<=10)Assert.That(clock.Ready,Is.False,"Do not expose a startup queue bias");
        }
        Assert.That(clock.Ready,Is.True);
        Assert.That(clock.Offset,Is.EqualTo(17).Within(1e-8));
        var state=new Drive424PairProtocol.State {timed=true,sentAt=117.9,simulationRate=1};
        Assert.That(clock.TryAge(state,104,out _),Is.False);
        for(uint seq=16;seq<=18;seq++)Exchange(clock,seq,104+(seq-16)*.05,17,.05,.05);
        Assert.That(clock.Ready,Is.False,"Reacquisition needs a new observation window");
        for(uint seq=19;seq<=29;seq++)Exchange(clock,seq,104+(seq-16)*.05,17,.05,.05);
        Assert.That(clock.Ready,Is.True);
    }

}
