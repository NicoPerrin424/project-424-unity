using System;
namespace Perrinn.Drive424
{
    // Fixed candidate cadence, shared by Editor and player; the physics solver keeps its authored step.
    public sealed class Drive424CloneCadence
    {
        public const int Hertz=100;
        readonly double interval;
        double previous,next;
        bool initialized;
        public Drive424CloneCadence(){interval=1d/Hertz;}
        public void Reset(){initialized=false;previous=next=0;}
        public bool Tick(double time,float step,out float elapsed,bool force=false)
        {
            elapsed=step;
            if(initialized && time<previous)Reset();
            if(initialized && !force && time+1e-7<next)return false;
            if(initialized)elapsed=(float)Math.Min(.15,Math.Max(step,time-previous));
            previous=time;next=time+interval;initialized=true;
            return true; // No replay of missed ticks; expiry refresh may run early for collision safety.
        }
    }
}
