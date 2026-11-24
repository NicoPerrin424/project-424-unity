using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object=UnityEngine.Object;
public sealed class Drive424ClonePredictionTests
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static Drive424PairClient Peer(out double now)
    {
        var peer=(Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient),true);now=Drive424PairClient.Now;
        for(uint seq=1;seq<=4;seq++) {
            var state=new Drive424PairProtocol.State{sequence=seq,slot=1,timed=true,sentAt=now,sourceTime=10+seq*.05,
                simulationRate=1,position=new Vector3(1000,1000,1000+seq*3),rotation=Quaternion.Euler(-2,seq,3),
                velocity=Vector3.forward*60,angularVelocity=new Vector3(.05f,.3f,-.02f)};
            typeof(Drive424PairClient).GetMethod("Accept",Hidden).Invoke(peer,new object[]{state,now,0d});
        }
        var anchor=new Drive424PairTimeAnchor{valid=true,sequence=peer.TrackingState.sequence,fixedTime=Time.fixedTimeAsDouble,wallAge=.08,localRate=1};
        typeof(Drive424PairClient).GetField("<TrackingTimeAnchor>k__BackingField",Hidden).SetValue(peer,anchor);
        return peer;
    }
    static Drive424TrackingTarget Predict(Drive424PairClient peer,double now,Quaternion local)
    {
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer,Drive424PairClockMode.PhysicsStepTime,now,Time.fixedTimeAsDouble,out var target,out _,out _,out _,out _),Is.True);
        return target;
    }
    [Test] public void SameForecastIsIndependentOfTheConsumerOrItsCurrentBodyAttitude()
    {
        using var peer=Peer(out double now);
        var a=Predict(peer,now,Quaternion.identity);var b=Predict(peer,now,Quaternion.Euler(15,120,20));
        Assert.That(a.position,Is.EqualTo(b.position));Assert.That(a.rotation,Is.EqualTo(b.rotation));
        Assert.That(a.velocity,Is.EqualTo(b.velocity));Assert.That(a.angularVelocity,Is.EqualTo(b.angularVelocity));
        Assert.That(a.position.x,Is.GreaterThan(peer.TrackingState.position.x),"Shared turn arc must curve the forecast");
    }
    [Test] public void RejectedSnapshotsCannotChangeTheSharedMotionModel()
    {
        using var peer=Peer(out double now);var before=Predict(peer,now,Quaternion.identity);
        uint accepted=peer.TrackingState.sequence;var bad=peer.Latest;bad.sequence++;bad.sourceTime+=.05;bad.position.x+=1000;
        typeof(Drive424PairClient).GetMethod("Accept",Hidden).Invoke(peer,new object[]{bad,now,0d});
        Assert.That(peer.TrackingState.sequence,Is.EqualTo(accepted));
        var after=Predict(peer,now,Quaternion.identity);Assert.That(after.position,Is.EqualTo(before.position));
    }

    [Test] public void PositionPinPreservesSuspensionGeometryAndFreeVerticalMotionAcrossPlanarCorrections()
    {
        var go=new GameObject("Inactive position pin rig");go.SetActive(false);
        var wheelObject=new GameObject("Independent unsprung actor");wheelObject.transform.SetParent(go.transform);
        try {
            var body=go.AddComponent<Rigidbody>();body.centerOfMass=new Vector3(0,.6f,-1);
            body.position=new Vector3(10,20,30);body.rotation=Quaternion.Euler(7,15,9);
            body.velocity=new Vector3(2,3,4);body.angularVelocity=new Vector3(.2f,.3f,.4f);
            var wheel=wheelObject.AddComponent<Rigidbody>();wheel.position=body.position+new Vector3(1,-.3f,2);
            wheel.rotation=Quaternion.Euler(5,6,7);wheel.velocity=body.velocity+Vector3.up*.7f;wheel.angularVelocity=Vector3.right*8;
            var rotation=body.rotation;var omega=body.angularVelocity;var wheelRotation=wheel.rotation;var wheelOmega=wheel.angularVelocity;
            var bodyVelocity=body.velocity;var bodyPosition=body.position;var rootVelocity=body.GetPointVelocity(body.position);
            var wheelPosition=wheel.position;var wheelVelocity=wheel.velocity;var wheelCenter=wheel.worldCenterOfMass;
            var relativeWheelVelocity=wheelVelocity-rootVelocity-Vector3.Cross(omega,wheelCenter-bodyPosition);
            var input=go.AddComponent<Drive424PairInput>();
            var target=new Drive424TrackingTarget{position=new Vector3(50,40,60),velocity=new Vector3(11,12,13),
                rotation=Quaternion.Euler(-20,90,-30),angularVelocity=Vector3.one*10};
            typeof(Drive424PairInput).GetMethod("PinPosition",Hidden).Invoke(input,new object[]{target});
            Assert.That(body.position.x,Is.EqualTo(target.position.x));Assert.That(body.position.z,Is.EqualTo(target.position.z));
            Assert.That(body.position.y,Is.EqualTo(20),"Physical heave must ignore predicted Y");
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.y,target.rotation.eulerAngles.y),Is.Zero.Within(.001));
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.x,rotation.eulerAngles.x),Is.Zero.Within(.001));
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.z,rotation.eulerAngles.z),Is.Zero.Within(.001));
            var turn=body.rotation*Quaternion.Inverse(rotation);
            var oldHeading=Quaternion.Euler(0,rotation.eulerAngles.y,0);var heading=Quaternion.Euler(0,target.rotation.eulerAngles.y,0);
            var physicalRates=Quaternion.Inverse(oldHeading)*omega;
            var actualRates=Quaternion.Inverse(heading)*body.angularVelocity;
            var wantedRates=Quaternion.Inverse(heading)*target.angularVelocity;
            Assert.That(actualRates.x,Is.EqualTo(physicalRates.x).Within(.0001));
            Assert.That(actualRates.z,Is.EqualTo(physicalRates.z).Within(.0001));
            Assert.That(actualRates.y,Is.EqualTo(wantedRates.y).Within(.0001));
            var actualVelocity=body.GetPointVelocity(body.position);
            Assert.That(actualVelocity.x,Is.EqualTo(target.velocity.x).Within(.0001));
            Assert.That(actualVelocity.z,Is.EqualTo(target.velocity.z).Within(.0001));
            Assert.That(actualVelocity.y,Is.EqualTo(rootVelocity.y).Within(.0001));
            Assert.That(body.velocity.y,Is.EqualTo(bodyVelocity.y).Within(.0001),"Planar correction must not inject chassis vertical velocity");
            Assert.That(wheel.velocity.y,Is.EqualTo(wheelVelocity.y).Within(.0001),"Planar correction must not inject wheel vertical velocity");
            Assert.That(Vector3.Distance(wheel.position,body.position+turn*(wheelPosition-bodyPosition)),Is.LessThan(.0001),"Transport the wheel with the chassis without changing suspension travel");
            Assert.That(Quaternion.Angle(wheel.rotation,turn*wheelRotation),Is.LessThan(.01));
            Assert.That(Vector3.Distance(wheel.angularVelocity-body.angularVelocity,turn*(wheelOmega-omega)),Is.LessThan(.0001));
            var expectedWheelVelocity=actualVelocity+Vector3.Cross(body.angularVelocity,wheel.worldCenterOfMass-body.position)+turn*relativeWheelVelocity;
            Assert.That(Vector3.Distance(wheel.velocity,expectedWheelVelocity),Is.LessThan(.0001),"Preserve physical suspension velocity relative to the moving chassis");
            Assert.That(body.isKinematic||wheel.isKinematic,Is.False);
        } finally{Object.DestroyImmediate(go);}
    }
    [Test] public void CloneSkipsInterveningPhysicsStepsAndStaleTargetsCannotMoveTheBody()
    {
        using var peer=Peer(out double now);var go=new GameObject("Inactive pin control");go.SetActive(false);
        try {
            var body=go.AddComponent<Rigidbody>();var input=go.AddComponent<Drive424PairInput>();input.Client=peer;
            var target=Predict(peer,now,Quaternion.identity);body.position=target.position+Vector3.up*.25f;
            var step=typeof(Drive424PairInput).GetMethod("StepPositionPin",Hidden);
            step.Invoke(input,new object[]{now,.002f});
            Assert.That(input.PositionUpdates,Is.EqualTo(1));
            Assert.That(Vector2.Distance(new Vector2(body.position.x,body.position.z),new Vector2(target.position.x,target.position.z)),Is.LessThan(.001));
            Assert.That(body.position.y,Is.EqualTo(target.position.y+.25f));
            step.Invoke(input,new object[]{now+.002,.002f});
            Assert.That(input.PositionUpdates,Is.EqualTo(1),"The fixed 100 Hz cadence skips intervening physics steps");
            body.position+=Vector3.right;var held=body.position;
            step.Invoke(input,new object[]{now+1,.002f});
            Assert.That(input.PositionUpdates,Is.EqualTo(1));Assert.That(body.position,Is.EqualTo(held));
        } finally{Object.DestroyImmediate(go);}
    }
    [Test] public void ConfirmedSourceRelocationStartsANewCloneEpochAndDiscardsOldForecastHistory()
    {
        using var peer=Peer(out double now);uint epoch=peer.ReferenceEpoch;
        var accept=typeof(Drive424PairClient).GetMethod("Accept",Hidden);
        var jump=peer.Latest;jump.sequence++;jump.sourceTime+=.05;jump.position+=Vector3.up*12+Vector3.right*100;
        accept.Invoke(peer,new object[]{jump,now,0d});
        Assert.That(peer.ReferenceEpoch,Is.EqualTo(epoch),"One outlier must not replace a car");
        jump.sequence++;jump.sourceTime+=.05;jump.position+=jump.velocity*.05f;
        accept.Invoke(peer,new object[]{jump,now,0d});
        Assert.That(peer.ReferenceEpoch,Is.EqualTo(epoch+1),"Confirmed relocation recreates physical Y through the normal spawn path");
        Assert.That(peer.TrackingState.position,Is.EqualTo(jump.position));
        var anchor=new Drive424PairTimeAnchor{valid=true,sequence=jump.sequence,fixedTime=Time.fixedTimeAsDouble,wallAge=.02,localRate=1};
        typeof(Drive424PairClient).GetField("<TrackingTimeAnchor>k__BackingField",Hidden).SetValue(peer,anchor);
        var target=Predict(peer,now,Quaternion.identity);
        Assert.That(Vector3.Distance(target.position,jump.position),Is.LessThan(3),"No extrapolation across the relocation");
    }

    [Test] public void PlanarConstraintPreservesPhysicalHeightTiltAndRelativeWheelMotion()
    {
        var go=new GameObject("Inactive planar constraint rig");go.SetActive(false);
        try {
            var body=go.AddComponent<Rigidbody>();body.position=new Vector3(10,20,30);
            body.rotation=Quaternion.Euler(7,15,9);body.velocity=new Vector3(2,3,4);
            body.angularVelocity=new Vector3(.2f,.3f,.4f);
            var input=go.AddComponent<Drive424PairInput>();
            var predicted=new Drive424TrackingTarget{position=new Vector3(50,40,60),rotation=Quaternion.Euler(-20,125,-30),
                velocity=new Vector3(11,12,13),angularVelocity=new Vector3(.7f,.8f,.9f)};
            var beforeAngles=body.rotation.eulerAngles;var beforeOmega=body.angularVelocity;
            var rates=Quaternion.Inverse(Quaternion.Euler(0,beforeAngles.y,0))*beforeOmega;
            typeof(Drive424PairInput).GetMethod("PinPosition",Hidden).Invoke(input,new object[]{predicted});
            Assert.That(body.position.x,Is.EqualTo(50).Within(.0001));
            Assert.That(body.position.z,Is.EqualTo(60).Within(.0001));
            Assert.That(body.position.y,Is.EqualTo(20).Within(.0001));
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.x,beforeAngles.x),Is.Zero.Within(.001));
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.z,beforeAngles.z),Is.Zero.Within(.001));
            Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.y,125),Is.Zero.Within(.001));
            Assert.That(body.velocity.y,Is.EqualTo(3).Within(.0001));
            var velocity=body.GetPointVelocity(body.position);
            Assert.That(velocity.x,Is.EqualTo(11).Within(.0001));Assert.That(velocity.z,Is.EqualTo(13).Within(.0001));
            var result=Quaternion.Inverse(Quaternion.Euler(0,125,0))*body.angularVelocity;
            Assert.That(result.x,Is.EqualTo(rates.x).Within(.0001));Assert.That(result.z,Is.EqualTo(rates.z).Within(.0001));
        } finally {Object.DestroyImmediate(go);}
    }
    [Test] public void CachedTargetDeadlineUsesTheSameAgeLimitAsThePredictor()
    {
        using var peer = Peer(out double now);
        double advance = Drive424PairPredictionTime.MaximumAgeSeconds - .10;
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer, Drive424PairClockMode.PhysicsStepTime,
            now + advance, Time.fixedTimeAsDouble + advance, out _, out _, out double until, out _, out _), Is.True);
        Assert.That(until - (now + advance), Is.EqualTo(.02).Within(.00001));
        Assert.That(Drive424PairTargetPrediction.TryPredict(peer, Drive424PairClockMode.PhysicsStepTime,
            now + advance + .021, Time.fixedTimeAsDouble + advance + .021,
            out _, out _, out _, out _, out var failure), Is.False);
        Assert.That(failure, Is.EqualTo(Drive424PairPredictionFailure.AgeTooOld));
    }

}
