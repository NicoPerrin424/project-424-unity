using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;

public sealed class Drive424PlanarPredictionTests
{
    static Drive424PairProtocol.State State(uint sequence, double time, Vector3 position, Vector3 velocity, float yaw = 0)
        => new Drive424PairProtocol.State { sequence = sequence, sourceTime = time, position = position,
            velocity = velocity, angularVelocity = Vector3.up * yaw, rotation = Quaternion.identity };
    static Drive424TrackingTarget Original(Drive424PairProtocol.State state, float age) => new Drive424TrackingTarget {
        position = state.position + state.velocity * age, velocity = state.velocity,
        rotation = Quaternion.Euler(4, 17, 2), angularVelocity = state.angularVelocity
    };
    static bool Predict(Drive424PlanarPrediction model, Drive424PairProtocol.State state, float age,
        out Drive424TrackingTarget result, uint epoch = 0) =>
        model.TryPredict(state, epoch, age, Original(state, age), new Vector3(0, 7, 0), out result, out _);

    [Test] public void UnequalIntervalsPreserveConstantAccelerationWithoutPlaybackLagOrVerticalChanges()
    {
        var model = new Drive424PlanarPrediction(); Drive424TrackingTarget result = default;
        double[] times = { 0, .04, .09, .15 };
        for (int i = 0; i < times.Length; i++) {
            float t = (float)times[i]; var state = State((uint)i+1, t, new Vector3(0, 7, 10*t+1.5f*t*t), new Vector3(0, .4f, 10+3*t));
            bool valid = Predict(model,state,.1f,out result);
            Assert.That(valid,Is.EqualTo(i==3));
            if (valid) {
                Assert.That(result.position.z,Is.EqualTo(state.position.z+state.velocity.z*.1f+.5f*3*.01f).Within(.0001));
                Assert.That(result.position.y,Is.EqualTo(Original(state,.1f).position.y));
                Assert.That(result.velocity.y,Is.EqualTo(.4f));
                Assert.That(Quaternion.Angle(result.rotation,Original(state,.1f).rotation),Is.LessThan(.0001));
            }
        }
    }
    [Test] public void NoisyInstantaneousSideVelocityIsReducedUsingTheObservedPoseTrend()
    {
        var model = new Drive424PlanarPrediction(); Drive424TrackingTarget result = default;
        for (int i=0;i<4;i++) {
            float time=i*.05f;var state=State((uint)i+1,time,new Vector3(0,0,10*time),new Vector3(i%2==0?-1:1,0,10));
            Predict(model,state,.1f,out result);
        }
        Assert.That(Mathf.Abs(result.position.x),Is.LessThan(.027f),"Raw velocity alone predicts 10 cm of spurious lateral motion");
        Assert.That(result.position.z,Is.GreaterThan(2.49f));
    }
    [Test] public void ConstantTurnFollowsTheArcInsteadOfAnOldFixedWorldAcceleration()
    {
        var model=new Drive424PlanarPrediction();Drive424TrackingTarget result=default;
        const float speed=30,turn=.5f,radius=speed/turn;
        for(int i=0;i<4;i++) {
            float t=(i-3)*.05f,q=turn*t;
            var state=State((uint)i+1,t,new Vector3(radius*(1-Mathf.Cos(q)),0,radius*Mathf.Sin(q)),
                new Vector3(speed*Mathf.Sin(q),0,speed*Mathf.Cos(q)),turn);
            Predict(model,state,.1f,out result);
        }
        var expected=new Vector3(radius*(1-Mathf.Cos(turn*.1f)),0,radius*Mathf.Sin(turn*.1f));
        Assert.That(Vector3.Distance(result.position,expected),Is.LessThan(.003f));
        Assert.That(result.position.x,Is.GreaterThan(.07f));
    }
    [Test] public void SamePacketCannotManufactureAFitAndEpochOrGapImmediatelyDropsOldHistory()
    {
        var model=new Drive424PlanarPrediction();var state=State(1,0,Vector3.zero,Vector3.forward*10);
        for(int i=0;i<20;i++) Assert.That(Predict(model,state,.1f,out _),Is.False);
        for(int i=1;i<4;i++) {state=State((uint)i+1,i*.05,new Vector3(0,0,i*.5f),Vector3.forward*10);Predict(model,state,.1f,out _);}
        Assert.That(Predict(model,state,.1f,out _),Is.True);
        Assert.That(Predict(model,state,.1f,out var result,1),Is.False);Assert.That(result.position,Is.EqualTo(Original(state,.1f).position));
        state=State(5,.6,Vector3.forward*6,Vector3.forward*10);
        Assert.That(Predict(model,state,.1f,out _),Is.False);
    }
    [Test] public void TeleportAndTimeRewindNeverDeriveMotionAcrossTheDiscontinuity()
    {
        var model=new Drive424PlanarPrediction();
        for(int i=0;i<4;i++)Predict(model,State((uint)i+1,i*.05,new Vector3(0,0,i*.5f),Vector3.forward*10),.1f,out _);
        var relocated=State(5,.2,new Vector3(100,0,2),Vector3.forward*10);
        Assert.That(Predict(model,relocated,.1f,out var result),Is.False);Assert.That(result.position,Is.EqualTo(Original(relocated,.1f).position));
        relocated.sequence++;relocated.sourceTime=.1;
        Assert.That(Predict(model,relocated,.1f,out _),Is.False);
    }
    [Test] public void BrakingPredictionStopsWithoutInventingReverseMotion()
    {
        var model=new Drive424PlanarPrediction();Drive424TrackingTarget result=default;
        for(int i=0;i<4;i++) {
            float t=(i-3)*.05f;Predict(model,State((uint)i+1,t,new Vector3(0,0,2*t-5*t*t),new Vector3(0,0,2-10*t)),.3f,out result);
        }
        Assert.That(result.position.z,Is.EqualTo(.2f).Within(.0001));Assert.That(result.velocity.z,Is.Zero.Within(.0001));
    }
    [Test] public void ReverseTravelRetainsItsDirection()
    {
        var model=new Drive424PlanarPrediction();Drive424TrackingTarget result=default;
        for(int i=0;i<4;i++)Predict(model,State((uint)i+1,i*.05,new Vector3(0,0,-i*.5f),Vector3.back*10),.1f,out result);
        Assert.That(result.position.z,Is.EqualTo(-2.5f).Within(.0001));Assert.That(result.velocity.z,Is.EqualTo(-10).Within(.0001));
    }

    [TestCase(.1f)] [TestCase(.3f)] [TestCase(1f)] [TestCase(2f)] [TestCase(5f)] [TestCase(10f)]
    public void TwentyHertzPacketsFitTheSamePhysicalAccelerationAtEveryPlaybackRate(float rate)
    {
        var model = new Drive424PlanarPrediction();
        Drive424PairProtocol.State latest = default;
        for (uint i = 0; i < 4; i++) {
            float t = (float)((i - 3d) * .05 * rate);
            latest = State(i + 1, t, Vector3.forward * (20 * t + t * t), Vector3.forward * (20 + 2 * t));
            latest.simulationRate = rate;
            model.Push(latest, 0);
        }
        Assert.That(Predict(model, latest, .1f * rate, out var result), Is.True);
        float age = .1f * rate;
        Assert.That(result.position.z, Is.EqualTo(20 * age + age * age).Within(.001));
        Assert.That(result.velocity.z, Is.EqualTo(20 + 2 * age).Within(.001));
        latest.sequence++; latest.sourceTime += .2 * rate;
        latest.position = Vector3.forward * (20 * (float)latest.sourceTime + (float)(latest.sourceTime * latest.sourceTime));
        latest.velocity = Vector3.forward * (20 + 2 * (float)latest.sourceTime);
        Assert.That(Predict(model, latest, .01f, out _), Is.False, "A 200 ms wall gap still clears the fit.");
    }

}
