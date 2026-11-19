using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using Object=UnityEngine.Object;
public sealed class Drive424GapCacheTests
{
    [Test] public void NumericGapCacheRefreshesAtFiveHertzWithoutFollowingTheUiLayoutRate()
    {
        var owner=new GameObject("Inactive gap owner");owner.SetActive(false);
        var other=new GameObject("Gap target");var lap=ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency=1;lap.lapTime=4;lap.samples=new List<Sample>();
            for(int i=0;i<4;i++)lap.samples.Add(new Sample{position=new Vector3(0,1000,i*10),rotation=Quaternion.identity});
            owner.transform.position=new Vector3(0,1000,0);other.transform.position=new Vector3(0,1000,10);
            owner.AddComponent<Autopilot>().recordedLap=lap;
            var display=owner.AddComponent<Drive424TrafficDisplay>();display.Initialize(owner.transform);
            bool fresh=true;display.Register("peer",other.transform,new Drive424TrafficDriver{displayName="Test"},()=>fresh);
            var refresh=typeof(Drive424TrafficDisplay).GetMethod("RefreshGaps",BindingFlags.Instance|BindingFlags.NonPublic);
            refresh.Invoke(display,new object[]{10d});Assert.That(display.TryGetGap("peer",10,out float initial),Is.True);
            Assert.That(initial,Is.EqualTo(-1).Within(.001));
            other.transform.position=new Vector3(0,1000,11);
            refresh.Invoke(display,new object[]{10.19});display.TryGetGap("peer",10.19,out float held);Assert.That(held,Is.EqualTo(initial));
            refresh.Invoke(display,new object[]{10.21});display.TryGetGap("peer",10.21,out float updated);Assert.That(updated,Is.EqualTo(-1.1f).Within(.001));
            Assert.That(display.TryGetGap("peer",10.7,out _),Is.False,"Old gaps must never choose physics tiers");
            fresh=false;Assert.That(display.TryGetGap("peer",10.21,out _),Is.False);
        } finally{Object.DestroyImmediate(owner);Object.DestroyImmediate(other);Object.DestroyImmediate(lap);}
    }
}
