using System;
using System.Collections.Generic;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Local playback ordering only. Original receipts, encoded bytes and persisted formats are unchanged.
    public sealed class Drive424RecordingMotion
    {
        public readonly Drive424RecordingData.Frame[] Frames;
        readonly int[] next;
        public Drive424RecordingMotion(Drive424RecordingData data)
        {
            Frames=(Drive424RecordingData.Frame[])data.Frames.Clone();
            var segments=new List<int>[data.Header.drivers.Length];
            var lower=new long[segments.Length];for(int car=0;car<lower.Length;car++)lower[car]=data.Header.startedAt;
            for(int i=0;i<Frames.Length;i++) {
                int car=Frames[i].car;
                if(segments[car]==null)segments[car]=new List<int>();
                var segment=segments[car];
                if(segment.Count>0) {
                    var a=Frames[segment[segment.Count-1]].state;var b=Frames[i].state;
                    if(b.sourceTime<=a.sourceTime || b.simulationRate!=a.simulationRate) {Align(segment,data.Header,lower[car],Frames[i].at);segment.Clear();lower[car]=Frames[i].at;}
                }
                segment.Add(i);
            }
            for(int car=0;car<segments.Length;car++)if(segments[car]!=null)Align(segments[car],data.Header,lower[car],data.Header.endedAt);
            Array.Sort(Frames,(a,b)=>a.at!=b.at?a.at.CompareTo(b.at):a.state.sequence.CompareTo(b.state.sequence));
            next=new int[Frames.Length];var latest=new int[data.Header.drivers.Length];
            for(int car=0;car<latest.Length;car++)latest[car]=-1;
            for(int i=Frames.Length-1;i>=0;i--){next[i]=latest[Frames[i].car];latest[Frames[i].car]=i;}
        }
        void Align(List<int> indices,Drive424RecordingData.Metadata header,long lower,long upper)
        {
            // At most 12,000 offsets across <=32 identities. Robust to delayed/batched arrivals.
            // Only relative source time is used, avoiding precision loss in long-running clocks.
            var first=Frames[indices[0]];double source=first.state.sourceTime,rate=first.state.simulationRate;
            double span=(Frames[indices[indices.Count-1]].state.sourceTime-source)/rate;
            if(double.IsNaN(span)||double.IsInfinity(span)||span>(header.endedAt-header.startedAt)*.001+.25)return;
            var offsets=new double[indices.Count];
            for(int i=0;i<indices.Count;i++) {
                var f=Frames[indices[i]];
                offsets[i]=(f.at-header.startedAt)-(f.state.sourceTime-source)*1000/rate-f.state.poseAge*1000;
            }
            Array.Sort(offsets);double offset=offsets[offsets.Length/2];
            for(int i=0;i<indices.Count;i++) {
                var f=Frames[indices[i]];
                long mapped=header.startedAt+(long)Math.Round((f.state.sourceTime-source)*1000/rate+offset);
                // Never move a frame into another minute or across an explicit rate/reset boundary.
                f.at=Math.Max(lower,Math.Min(upper,mapped));Frames[indices[i]]=f;
            }
        }
        public Drive424RecordingData.Frame? Next(int index)=>index>=0 && index<next.Length && next[index]>=0?Frames[next[index]]:(Drive424RecordingData.Frame?)null;
    }
}
