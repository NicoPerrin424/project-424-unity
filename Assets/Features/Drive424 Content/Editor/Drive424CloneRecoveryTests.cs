using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
public sealed class Drive424CloneRecoveryTests
{
    static readonly Drive424CloneRecoverySettings Settings=new Drive424CloneRecoverySettings();
    static Drive424TrackingTarget Target=>new Drive424TrackingTarget {
        position=new Vector3(10,2,20),rotation=Quaternion.Euler(2,45,3),velocity=new Vector3(20,.1f,30),
        angularVelocity=Quaternion.Euler(0,45,0)*new Vector3(.1f,.2f,.3f)
    };
    static Drive424CloneRecoveryAxes Axes(float y,float pitch,float roll,Vector3? velocity=null,Vector3? angular=null)
        =>Drive424CloneRecovery.Evaluate(new Vector3(10,y,20),Quaternion.Euler(pitch,45,roll),velocity??new Vector3(8,2,9),
            angular??Quaternion.Euler(0,45,0)*new Vector3(.5f,.7f,.9f),Target,Settings);
    [Test] public void OrdinaryHeavePitchAndRollDoNotTriggerRecovery()
        =>Assert.That(Axes(2.5f,10,8),Is.EqualTo(Drive424CloneRecoveryAxes.None));
    [Test] public void ExcessHeightRequestsTheSharedPhysicsRespawn()
        =>Assert.That(Axes(4,10,8),Is.EqualTo(Drive424CloneRecoveryAxes.Height));
    [TestCase(true)] [TestCase(false)] public void ExcessTiltIdentifiesTheAxisThatRequiresRespawn(bool pitch)
        =>Assert.That(Axes(2.2f,pitch?65:10,pitch?8:80),Is.EqualTo(pitch?Drive424CloneRecoveryAxes.Pitch:Drive424CloneRecoveryAxes.Roll));
    [Test] public void WrappedAnglesAndThresholdBoundariesDoNotCreateFalseResets()
    {
        var target=Target;target.rotation=Quaternion.Euler(1,45,1);
        Assert.That(Drive424CloneRecovery.Evaluate(new Vector3(10,3,20),Quaternion.Euler(359,45,359),Vector3.zero,Vector3.zero,target,Settings),Is.EqualTo(Drive424CloneRecoveryAxes.None));
    }
    [Test] public void PredictionVelocityDisagreementAloneCannotRespawnAHealthyPose()
    {
        var predicted=Target;predicted.velocity.y=-21;predicted.angularVelocity=new Vector3(12,0,12);
        Assert.That(Drive424CloneRecovery.Evaluate(predicted.position,predicted.rotation,
            new Vector3(20,.5f,30),Vector3.zero,predicted,Settings),Is.EqualTo(Drive424CloneRecoveryAxes.None));
    }
    [Test] public void ExplosiveMotionRequestsAFullPhysicsRespawn()
        =>Assert.That((Axes(2,10,8,Vector3.forward*1000)&Drive424CloneRecoveryAxes.Motion)!=0,Is.True);
    [Test] public void InvalidPredictionsCannotBeUsedForRecoveryAndInvalidSettingsStayBounded()
    {
        var bad=Target;bad.position.y=float.NaN;
        Assert.That(Drive424CloneRecovery.Evaluate(Vector3.zero,Quaternion.identity,Vector3.zero,Vector3.zero,bad,Settings),Is.EqualTo(Drive424CloneRecoveryAxes.None));
        var settings=new Drive424CloneRecoverySettings{MaximumHeightError=float.NaN,MaximumTiltError=float.PositiveInfinity};
        Assert.That(settings.HeightLimit,Is.EqualTo(1));Assert.That(settings.TiltLimit,Is.EqualTo(30));
    }
    [Test] public void ExplosiveMotionAcrossDifferentAxesSharesOneRecoveryWindow()
    {
        var go=new GameObject("Inactive recovery limiter rig");go.SetActive(false);
        try {
            var body=go.AddComponent<Rigidbody>();var input=go.AddComponent<Drive424PairInput>();
            const System.Reflection.BindingFlags hidden=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            typeof(Drive424PairInput).GetField("body",hidden).SetValue(input,body);
            int calls=0;input.PhysicsRecovery=target=>{calls++;return true;};
            var recover=typeof(Drive424PairInput).GetMethod("RecoverPhysics",hidden);
            var predicted=new Drive424TrackingTarget{rotation=Quaternion.identity};
            body.position=Vector3.up*2;body.velocity=Vector3.right*1000;
            recover.Invoke(input,new object[]{10d,predicted});
            body.position=Vector3.zero;body.velocity=Vector3.zero;body.angularVelocity=Vector3.right*30;body.rotation=Quaternion.Euler(80,0,0);
            recover.Invoke(input,new object[]{10.1d,predicted});
            body.angularVelocity=Vector3.forward*30;body.rotation=Quaternion.Euler(0,0,80);
            recover.Invoke(input,new object[]{10.249d,predicted});
            Assert.That(calls,Is.EqualTo(1),"Changing the failing axis must not bypass the recovery limit");
            recover.Invoke(input,new object[]{10.25d,predicted});
            Assert.That(calls,Is.EqualTo(2));Assert.That(input.PhysicsRecoveryCount,Is.EqualTo(2));
        } finally {Object.DestroyImmediate(go);}
    }

}
