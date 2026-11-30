using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Eight accepted poses and one optional known future pose. No clock, body or transport authority.
    public sealed class Drive424MotionHistory
    {
        public const int Capacity=8;
        readonly Drive424PairProtocol.State[] samples=new Drive424PairProtocol.State[Capacity];
        int count;
        uint epoch;
        Drive424PairProtocol.State future;
        bool hasFuture;
        public void Reset(){count=0;hasFuture=false;}
        public void Push(Drive424PairProtocol.State state,uint referenceEpoch)
        {
            if(count>0 && (epoch!=referenceEpoch || state.sourceTime<=samples[count-1].sourceTime
                || state.simulationRate!=samples[count-1].simulationRate))Reset();
            epoch=referenceEpoch;
            if(count==Capacity){Array.Copy(samples,1,samples,0,Capacity-1);count--;}
            samples[count++]=state;hasFuture=false;
        }
        public bool OfferFuture(Drive424PairProtocol.State state,uint referenceEpoch)
        {
            hasFuture=false;
            if(count==0 || referenceEpoch!=epoch)return false;
            var latest=samples[count-1];double interval=state.sourceTime-latest.sourceTime;
            if(state.sequence<=latest.sequence || state.simulationRate!=latest.simulationRate
                || !Usable(interval,state.simulationRate)
                || !Drive424TrackingFilter.Valid(Drive424TrackingReference.FromPair(state)))return false;
            // Do not interpolate through a relocation; this look-ahead cannot accept a reference or revive freshness.
            if(!Drive424TrackingFilter.Plausible(Drive424TrackingReference.FromPair(state),state.sourceTime,
                Drive424TrackingReference.FromPair(latest),latest.sourceTime,latest.velocity,latest.angularVelocity.y,true))return false;
            future=state;hasFuture=true;return true;
        }
        static bool Usable(double interval,float rate)=>interval>0 && rate>0 &&
            Drive424MotionInterval.WallSeconds(interval,rate)>=.01-1e-8 && Drive424MotionInterval.WallSeconds(interval,rate)<=.25+1e-8;
        public bool TrySample(double sourceTime,out Drive424TrackingTarget target,out Vector3 acceleration,out Vector3 angularAcceleration)
        {
            target=default;acceleration=angularAcceleration=Vector3.zero;
            if(double.IsNaN(sourceTime)||double.IsInfinity(sourceTime))return false;
            for(int i=0;i<count;i++) {
                var a=samples[i];
                var b=i+1<count?samples[i+1]:hasFuture?future:a;
                if(sourceTime<a.sourceTime || sourceTime>b.sourceTime || b.sourceTime<=a.sourceTime
                    || !Usable(b.sourceTime-a.sourceTime,b.simulationRate))continue;
                float dt=(float)(b.sourceTime-a.sourceTime),t=(float)((sourceTime-a.sourceTime)/dt),t2=t*t,t3=t2*t;
                var linear=Vector3.Lerp(a.position,b.position,t);
                var position=(2*t3-3*t2+1)*a.position+(t3-2*t2+t)*dt*a.velocity
                    +(-2*t3+3*t2)*b.position+(t3-t2)*dt*b.velocity;
                var velocity=((6*t2-6*t)*a.position+(-6*t2+6*t)*b.position)/dt
                    +(3*t2-4*t+1)*a.velocity+(3*t2-2*t)*b.velocity;
                var curveAcceleration=((12*t-6)*a.position+(-12*t+6)*b.position)/(dt*dt)
                    +((6*t-4)*a.velocity+(6*t-2)*b.velocity)/dt;
                // Endpoint velocities must not create a loop/overshoot around an impact or stop.
                if(Vector3.Distance(position,linear)>.25f || velocity.sqrMagnitude>22500) {
                    position=linear;velocity=(b.position-a.position)/dt;curveAcceleration=Vector3.zero;
                }
                target=new Drive424TrackingTarget {position=position,rotation=Quaternion.Slerp(a.rotation,b.rotation,t),
                    velocity=velocity,angularVelocity=Vector3.Lerp(a.angularVelocity,b.angularVelocity,t)};
                acceleration=Vector3.ClampMagnitude(curveAcceleration,100);
                angularAcceleration=Vector3.ClampMagnitude((b.angularVelocity-a.angularVelocity)/dt,720*Mathf.Deg2Rad);
                return true;
            }
            return false;
        }
    }
}
