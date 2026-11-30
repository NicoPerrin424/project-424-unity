using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object=UnityEngine.Object;

public sealed class Drive424MotionHistoryTests
{
    static Drive424PairProtocol.State State(uint sequence,double time,Vector3 position,Vector3 velocity)=>new Drive424PairProtocol.State {
        timed=true,sequence=sequence,sourceTime=time,simulationRate=1,position=position,velocity=velocity,rotation=Quaternion.identity
    };
    [Test] public void KnownFutureAndAcceptedHistoryUseTheSamePositionAndOrientationInterpolation()
    {
        var a=State(1,10,Vector3.zero,Vector3.zero);
        var b=State(2,10.1,Vector3.right*.5f,Vector3.right*10);b.rotation=Quaternion.Euler(0,0,20);b.angularVelocity=Vector3.forward*4;
        var future=new Drive424MotionHistory();future.Push(a,0);Assert.That(future.OfferFuture(b,0),Is.True);
        var received=new Drive424MotionHistory();received.Push(a,0);received.Push(b,0);
        for(int i=0;i<=10;i++) {
            Assert.That(future.TrySample(10+i*.01,out var f,out _,out _),Is.True);
            Assert.That(received.TrySample(10+i*.01,out var r,out _,out _),Is.True);
            Assert.That(Vector3.Distance(f.position,r.position),Is.LessThan(.0001));
            Assert.That(Quaternion.Angle(f.rotation,r.rotation),Is.LessThan(.1));
        }
        future.TrySample(10.05,out var mid,out _,out _);
        Assert.That(mid.position.x,Is.EqualTo(.125f).Within(.0001));Assert.That(mid.velocity.x,Is.EqualTo(5).Within(.001));
        Assert.That(Quaternion.Angle(mid.rotation,Quaternion.Euler(0,0,10)),Is.LessThan(.1));
    }
    [Test] public void FutureCannotBridgeLongGapsRelocationsRateChangesOrInvalidMotion()
    {
        var a=State(1,10,Vector3.zero,Vector3.right*10);var history=new Drive424MotionHistory();history.Push(a,2);
        Assert.That(history.OfferFuture(State(2,10.251,Vector3.right*2.51f,Vector3.right*10),2),Is.False);
        Assert.That(history.OfferFuture(State(2,10.05,Vector3.right*100,Vector3.right*10),2),Is.False);
        Assert.That(history.OfferFuture(State(2,10.05,Vector3.right*.5f,Vector3.right*10),3),Is.False);
        var bad=State(2,10.05,Vector3.right*.5f,Vector3.right*10);bad.simulationRate=.5f;
        Assert.That(history.OfferFuture(bad,2),Is.False);bad.simulationRate=1;bad.rotation=new Quaternion(0,0,0,0);
        Assert.That(history.OfferFuture(bad,2),Is.False);bad.rotation=Quaternion.identity;bad.velocity.x=float.NaN;
        Assert.That(history.OfferFuture(bad,2),Is.False);Assert.That(history.TrySample(10.02,out _,out _,out _),Is.False);
    }
    [Test] public void OvershootingEndpointVelocitiesFallBackToTheBoundedSegment()
    {
        var a=State(1,1,Vector3.zero,Vector3.right*100);var b=State(2,1.1,Vector3.zero,Vector3.left*100);
        var history=new Drive424MotionHistory();history.Push(a,0);Assert.That(history.OfferFuture(b,0),Is.True);
        Assert.That(history.TrySample(1.05,out var pose,out _,out _),Is.True);
        Assert.That(pose.position,Is.EqualTo(Vector3.zero));Assert.That(pose.velocity,Is.EqualTo(Vector3.zero));
    }
    [Test] public void AcceptedHistoryIsBoundedAndEpochChangesDiscardEveryOldSpan()
    {
        var history=new Drive424MotionHistory();
        for(uint i=0;i<100;i++)history.Push(State(i+1,1+i*.05,Vector3.right*i*.5f,Vector3.right*10),0);
        Assert.That(history.TrySample(1.025,out _,out _,out _),Is.False);
        Assert.That(history.TrySample(5.925,out _,out _,out _),Is.True);
        history.Push(State(101,6,Vector3.right*100,Vector3.zero),1);
        Assert.That(history.TrySample(5.925,out _,out _,out _),Is.False);
    }
    [Test] public void RolloverRemainsOneReferenceDespiteEulerHeadingFlipsAndContactRateChanges()
    {
        var filter=new Drive424TrackingFilter();
        for(uint i=0;i<80;i++) {
            var state=State(i+1,1+i*.05,Vector3.forward*i*.5f,Vector3.forward*10);
            state.rotation=Quaternion.AngleAxis(i*.4f*Mathf.Rad2Deg,Vector3.right);state.angularVelocity=Vector3.right*8;
            Assert.That(filter.Push(Drive424TrackingReference.FromPair(state),state.sourceTime,1),Is.True);
            Assert.That(filter.Relocated,Is.False,"A tumble is motion, not a respawn");
        }
    }
    [Test] public void FutureDoesNotAcceptAReferenceOrAlterItsFreshnessAndExpiredPredictionStillFailsClosed()
    {
        float old=Time.timeScale;Time.timeScale=1;
        using var peer=Drive424PairClient.CreateRecordingPeer();
        try {
            double now=Drive424PairClient.Now;
            Assert.That(peer.AcceptRecording(State(1,10,Vector3.one*1000,Vector3.right*10),now,.02),Is.True);
            Assert.That(peer.AcceptRecording(State(2,10.05,Vector3.one*1000+Vector3.right*.5f,Vector3.right*10),now,.02),Is.True);
            Assert.That(peer.ClonePrediction.OfferFuture(State(3,10.1,Vector3.one*1000+Vector3.right,Vector3.right*10),peer.ReferenceEpoch),Is.True);
            Assert.That(peer.Latest.sequence,Is.EqualTo(2));Assert.That(peer.AcceptedCount,Is.EqualTo(2));Assert.That(peer.ReceivedAt,Is.EqualTo(now));
            Assert.That(Drive424PairTargetPrediction.TryPredict(peer,Drive424PairClockMode.PhysicsStepTime,now+.3,Time.fixedTimeAsDouble+.3,
                out _,out _,out _,out _,out _),Is.False);
        } finally {Time.timeScale=old;}
    }
    [Test] public void ContactProbesBoundPlanarTrackingWhilePhysicalHeaveRemainsFree()
    {
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero,Quaternion.identity,.5f,Vector3.one,
            Vector3.up*.5f,Quaternion.identity),Is.Zero.Within(.0001));
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero,Quaternion.identity,.5f,Vector3.one,
            Vector3.right*.5f,Quaternion.identity),Is.GreaterThan(Drive424PairCollisions.MaximumPredictionError));
        Assert.That(Drive424PairInput.PlanarPredictionError(Vector3.zero,Quaternion.identity,.5f,Vector3.one,
            Vector3.zero,Quaternion.Euler(0,20,0)),Is.GreaterThan(Drive424PairCollisions.MaximumPredictionError));
        Assert.That(Drive424PairCollisions.MaximumPredictionError,Is.EqualTo(.4f));
    }
    [Test] public void TransientPhysicalHeightAndTiltDisagreementDoesNotRebuildPhysics()
    {
        var root=new GameObject("Inactive shared recovery fixture");root.SetActive(false);
        try {
            var body=root.AddComponent<Rigidbody>();body.position=Vector3.up*2;body.rotation=Quaternion.Euler(80,0,90);
            var input=root.AddComponent<Drive424PairInput>();int calls=0;input.PhysicsRecovery=t=>{calls++;return true;};
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(Drive424PairInput).GetField("body",flags).SetValue(input,body);
            typeof(Drive424PairInput).GetMethod("RecoverPhysics",flags).Invoke(input,new object[]{10d,new Drive424TrackingTarget{rotation=Quaternion.identity}});
            Assert.That(calls,Is.Zero);Assert.That(input.PhysicsRecoveryCount,Is.Zero);
        } finally {Object.DestroyImmediate(root);}
    }
    [Test] public void PersistentPoseFailureStillRebuildsButAGapCannotCompleteItsConfirmationWindow()
    {
        var root=new GameObject("Inactive sustained recovery fixture");root.SetActive(false);
        try {
            var body=root.AddComponent<Rigidbody>();body.position=Vector3.up*2;
            var input=root.AddComponent<Drive424PairInput>();int calls=0;input.PhysicsRecovery=t=>{calls++;return true;};
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(Drive424PairInput).GetField("body",flags).SetValue(input,body);
            var method=typeof(Drive424PairInput).GetMethod("RecoverPhysics",flags);
            var target=new Drive424TrackingTarget{rotation=Quaternion.identity};
            for(int tick=0;tick<25;tick++)method.Invoke(input,new object[]{10+tick*.01,target});
            Assert.That(calls,Is.Zero);
            method.Invoke(input,new object[]{10.25,target});Assert.That(calls,Is.EqualTo(1));
            method.Invoke(input,new object[]{11d,target});Assert.That(calls,Is.EqualTo(1),"A stall starts a new confirmation window");
            for(int tick=1;tick<=26;tick++)method.Invoke(input,new object[]{11+tick*.01,target});
            Assert.That(calls,Is.EqualTo(2),"Persistent solver failure still uses bounded hard recovery");
        } finally {Object.DestroyImmediate(root);}
    }

    [Test] public void AcceptedHistoryRepresentsTheFractionalTickBeforeTheNewestReceipt()
    {
        using var peer=Drive424PairClient.CreateRecordingPeer();double now=Drive424PairClient.Now;
        Assert.That(peer.AcceptRecording(State(1,10,Vector3.one*1000,Vector3.forward*80),now,0),Is.True);
        Assert.That(peer.AcceptRecording(State(2,10.05,Vector3.one*1000+Vector3.forward*4,Vector3.forward*80),now,0),Is.True);
        var anchor=new Drive424PairTimeAnchor {valid=true,sequence=2,fixedTime=Time.fixedTimeAsDouble,wallAge=-.001,localRate=1};
        typeof(Drive424PairClient).GetField("<TrackingTimeAnchor>k__BackingField",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(peer,anchor);
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer,Drive424PairClockMode.PhysicsStepTime,now,anchor.fixedTime,
            out var target,out float age,out _,out _,out _),Is.True);
        Assert.That(target.position.z,Is.EqualTo(1003.92f).Within(.0002),"Do not jump 8 cm forward just because the render receipt precedes a physics sample");
        Assert.That(age,Is.Zero,"The public nonnegative age contract remains unchanged");
    }

}
