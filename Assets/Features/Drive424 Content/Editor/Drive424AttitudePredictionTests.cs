using System;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424AttitudePredictionTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static float Heading(Quaternion q) { var f=q*Vector3.forward; return Mathf.Atan2(f.x,f.z)*Mathf.Rad2Deg; }
    static Drive424PairProtocol.State State => new Drive424PairProtocol.State {
        rotation=Quaternion.Euler(-2,15,-1),angularVelocity=new Vector3(2,.4f,-1)
    };
    static Drive424TrackingTarget Target => new Drive424TrackingTarget {
        position=new Vector3(10,2,20),rotation=Quaternion.Euler(-20,75,30),
        velocity=new Vector3(1,2,60),angularVelocity=new Vector3(4,.6f,-3)
    };
    [TestCase(.02f)] [TestCase(.08f)] [TestCase(.15f)]
    public void GroundedTiltForecastIsBoundedWhileYawAndTranslationRemainUnchanged(float age)
    {
        var original=Target;
        Assert.That(Drive424AttitudePrediction.TryPredict(State,age,original,new Vector3(8,.3f,5),out var target,out var acceleration),Is.True);
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(Heading(original.rotation),Heading(target.rotation))),Is.LessThan(.001));
        Assert.That(target.position,Is.EqualTo(original.position)); Assert.That(target.velocity,Is.EqualTo(original.velocity));
        Assert.That(target.angularVelocity.y,Is.EqualTo(original.angularVelocity.y).Within(.000001));
        Assert.That(acceleration.y,Is.EqualTo(.3f).Within(.000001));
        // The transient transverse rate must decay instead of persisting through the delay.
        Assert.That(new Vector2(target.angularVelocity.x,target.angularVelocity.z).magnitude,Is.LessThan(State.angularVelocity.magnitude));
    }
    [Test] public void ZeroHorizonMatchesReceivedAttitudeAndRateWithoutAnInitialJump()
    {
        var original=Target;original.rotation=State.rotation;original.angularVelocity=State.angularVelocity;
        Assert.That(Drive424AttitudePrediction.TryPredict(State,0,original,Vector3.zero,out var target,out _),Is.True);
        Assert.That(Quaternion.Angle(target.rotation,State.rotation),Is.LessThan(.001));
        Assert.That(Vector3.Distance(target.angularVelocity,State.angularVelocity),Is.LessThan(.0001));
    }
    [TestCase(-.01f)] [TestCase(.31f)] [TestCase(float.NaN)]
    public void InvalidHorizonKeepsTheExistingForecast(float age)
    {
        var original=Target;
        Assert.That(Drive424AttitudePrediction.TryPredict(State,age,original,Vector3.one,out var target,out var alpha),Is.False);
        Assert.That(target.rotation,Is.EqualTo(original.rotation));Assert.That(alpha,Is.EqualTo(Vector3.one));
    }
    [TestCase(80f)] [TestCase(180f)]
    public void LargeReceivedTiltKeepsTheFullMotionFallback(float roll)
    {
        var state=State;state.rotation=Quaternion.Euler(0,0,roll);
        Assert.That(Drive424AttitudePrediction.TryPredict(state,.08f,Target,Vector3.zero,out var target,out _),Is.False);
        Assert.That(target.rotation,Is.EqualTo(Target.rotation));
    }
    [Test] public void InvalidAngularInputCannotCorruptAValidOriginalTarget()
    {
        var state=State;state.angularVelocity.x=float.NaN;
        Assert.That(Drive424AttitudePrediction.TryPredict(state,.08f,Target,Vector3.zero,out var target,out _),Is.False);
        Assert.That(target.rotation,Is.EqualTo(Target.rotation));
    }

}
