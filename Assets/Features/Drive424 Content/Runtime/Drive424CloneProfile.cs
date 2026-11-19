#if UNITY_EDITOR
using System;
using System.Diagnostics;
using Unity.Profiling;
namespace Perrinn.Drive424
{
    // Aggregate main-thread CPU counters. Inclusive nested timings must not be added.
    public static class Drive424CloneProfile
    {
        public sealed class Counter
        {
            public readonly ProfilerMarker Marker;
            public long Ticks,Calls;
            public double Milliseconds => Ticks*1000d/Stopwatch.Frequency;
            public Counter(string name){Marker=new ProfilerMarker("Drive424.Clone."+name);}
            public Scope Measure()=>new Scope(this);
        }
        public struct Scope:IDisposable
        {
            readonly Counter counter;readonly long start;
            public Scope(Counter counter){this.counter=counter;counter.Marker.Begin();start=Stopwatch.GetTimestamp();}
            public void Dispose(){counter.Ticks+=Stopwatch.GetTimestamp()-start;counter.Calls++;counter.Marker.End();}
        }
        public static readonly Counter Prediction=new Counter("Prediction"),Road=new Counter("RoadSupport"),
            Constraint=new Counter("PoseConstraint"),Transport=new Counter("RigidTransport"),
            Detail=new Counter("Detail");
    }
}
#endif
