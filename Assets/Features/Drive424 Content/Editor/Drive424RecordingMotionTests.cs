using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;

public sealed class Drive424RecordingMotionTests
{
    static Drive424RecordingData Fixture(params Drive424RecordingData.Frame[] frames)
    {
        var data=new Drive424RecordingData();
        var header=new Drive424RecordingData.Metadata {version=1,startedAt=100000,endedAt=160000,
            drivers=new[]{new Drive424RecordedDriver {id="a",slot=0},new Drive424RecordedDriver {id="b",slot=1}}};
        typeof(Drive424RecordingData).GetProperty("Header").GetSetMethod(true).Invoke(data,new object[]{header});
        typeof(Drive424RecordingData).GetProperty("Frames").GetSetMethod(true).Invoke(data,new object[]{frames});return data;
    }
    static Drive424RecordingData.Frame Frame(uint seq,int car,long receipt,double source,float rate=1)=>new Drive424RecordingData.Frame {
        car=car,at=100000+receipt,state=new Drive424PairProtocol.State {sequence=seq,sourceTime=source,simulationRate=rate,rotation=Quaternion.identity}
    };
    [Test] public void SourceCadenceSurvivesDelayedBatchReceiptsWhileRawFramesAndCarIdentityRemainIntact()
    {
        var raw=Enumerable.Range(0,8).Select(i=>Frame((uint)i+1,0,i<6?i*50:400,1+i*.05)).ToArray();
        var data=Fixture(raw);var motion=data.Motion;Assert.That(data.Motion,Is.SameAs(motion));
        Assert.That(data.Frames[6].at,Is.EqualTo(100400));Assert.That(data.Frames[7].at,Is.EqualTo(100400));
        for(int i=0;i<8;i++)Assert.That(motion.Frames[i].at,Is.EqualTo(100000+i*50));
        for(int i=0;i<7;i++)Assert.That(motion.Next(i).Value.state.sequence,Is.EqualTo(i+2));
        Assert.That(motion.Next(7),Is.Null);
    }
    [Test] public void RateAndSourceClockChangesHaveHardReceiptBoundariesAndNextNeverCrossesCars()
    {
        var data=Fixture(Frame(1,0,0,10),Frame(1,1,20,10),Frame(2,0,50,10.05),Frame(2,1,70,10.05),
            Frame(3,0,100,0),Frame(4,0,200,.05,.5f),Frame(5,0,300,.1,.5f));
        var m=data.Motion;
        Assert.That(m.Frames.Where(f=>f.car==0).Select(f=>f.at),Is.Ordered);
        Assert.That(m.Frames.Single(f=>f.car==0 && f.state.sequence==3).at,Is.GreaterThanOrEqualTo(100100));
        Assert.That(m.Frames.Single(f=>f.car==0 && f.state.sequence==4).at,Is.GreaterThanOrEqualTo(100200));
        for(int i=0;i<m.Frames.Length;i++)if(m.Next(i).HasValue)Assert.That(m.Next(i).Value.car,Is.EqualTo(m.Frames[i].car));
    }
    [Test] public void PoseAgeIsRemovedOnceAndMappedTimesStayInsideTheMinute()
    {
        var a=Frame(1,0,10,1);a.state.poseAge=.02f;var b=Frame(2,0,60,1.05);b.state.poseAge=.02f;
        var m=Fixture(a,b).Motion;Assert.That(m.Frames[0].at,Is.EqualTo(100000));Assert.That(m.Frames[1].at,Is.EqualTo(100040));
    }
    [Test] public void UnmappableExtremeSourceClockFallsBackToVerifiedReceiptsWithoutOverflow()
    {
        var data=Fixture(Frame(1,0,0,1,float.Epsilon),Frame(2,0,50,1e300,float.Epsilon));
        Assert.That(data.Motion.Frames.Select(f=>f.at),Is.EqualTo(new long[]{100000,100050}));
    }

}
