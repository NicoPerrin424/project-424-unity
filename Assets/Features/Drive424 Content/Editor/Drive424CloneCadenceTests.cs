using NUnit.Framework;
using Perrinn.Drive424;
public sealed class Drive424CloneCadenceTests
{
    [Test] public void RunsAtOneHundredHertzWithoutCatchupAndResetsAfterRewind()
    {
        var cadence=new Drive424CloneCadence();int calls=0;
        for(int i=0;i<500;i++)if(cadence.Tick(i*.002,.002f,out _))calls++;
        Assert.That(calls,Is.EqualTo(100));Assert.That(cadence.Tick(10,.002f,out _),Is.True);
        Assert.That(cadence.Tick(10,.002f,out _),Is.False);Assert.That(cadence.Tick(0,.002f,out _),Is.True);
    }
    [Test] public void ExpiredPredictionCanRefreshEarlyForContactSafety()
    {
        var cadence=new Drive424CloneCadence();cadence.Tick(0,.002f,out _);
        Assert.That(cadence.Tick(.002,.002f,out _),Is.False);
        Assert.That(cadence.Tick(.002,.002f,out float elapsed,true),Is.True);
        Assert.That(elapsed,Is.EqualTo(.002f));Assert.That(cadence.Tick(.003,.002f,out _),Is.False);
    }
}
