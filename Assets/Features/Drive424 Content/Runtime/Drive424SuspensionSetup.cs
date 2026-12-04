using System;
using System.IO;
using UnityEngine;
using VehiclePhysics;
namespace Perrinn.Drive424
{
    // Public setup units are mm, N/mm and N/mm². VPP stores metres, N/m and N/m².
    [Serializable] public class Drive424SuspensionSetup
    {
        // Positive shims raise the chassis; VPP offset increases in the lowering direction.
        // Reflect around the authored 40/55 mm defaults to retain the original stance.
        public static float PushrodOffset(float shims,bool front)=>(2*(front?40f:55f)-shims)/1000f;
        public static float PushrodMillimetres(float offset,bool front) {
            float mm=2*(front?40f:55f)-offset*1000f,whole=Mathf.Round(mm);
            return Mathf.Abs(mm-whole)<.0001f?whole:mm;
        }
        public float travelFront=65,travelRear=90,springFront=230,springRear=200;
        public float bumpStopFront=40,bumpStopRear=40,bumpRateFront=2,bumpRateRear=2;
        public static readonly string[] Ids={"travelFront","travelRear","springFront","springRear","bumpStopFront","bumpStopRear","bumpRateFront","bumpRateRear"};
        public float[] SuspensionValues()=>new[]{travelFront,travelRear,springFront,springRear,bumpStopFront,bumpStopRear,bumpRateFront,bumpRateRear};
        public void ValidateSuspension() {
            Check(travelFront,55,150,true);Check(travelRear,70,150,true);
            Check(springFront,100,400);Check(springRear,100,400);
            Check(bumpStopFront,0,55,true);Check(bumpStopRear,0,70,true);
            Check(bumpRateFront,0,10);Check(bumpRateRear,0,10);
        }
        static void Check(float v,float min,float max,bool integer=false) {
            if(float.IsNaN(v)||float.IsInfinity(v)||v<min||v>max||integer&&v%1!=0)
                throw new InvalidDataException("Suspension setup is outside its permitted range.");
        }
        public void CaptureSuspension(Drive424SetupReader r) {
            travelFront=Millimetres(r.FrontLeft.suspensionTravel.distance);travelRear=Millimetres(r.RearLeft.suspensionTravel.distance);
            springFront=r.FrontLeft.suspensionDamper.springRate/1000;springRear=r.RearLeft.suspensionDamper.springRate/1000;
            bumpStopFront=Millimetres(r.FrontLeft.suspensionTravel.bumpStop);bumpStopRear=Millimetres(r.RearLeft.suspensionTravel.bumpStop);
            bumpRateFront=r.FrontLeft.suspensionDamper.bumpStopRate/1000000;bumpRateRear=r.RearLeft.suspensionDamper.bumpStopRate/1000000;
        }
        public static float Millimetres(float metres) {
            float mm=metres*1000,whole=Mathf.Round(mm);
            return Mathf.Abs(mm-whole)<.0001f?whole:mm;
        }
        public void WriteSuspension(Perrinn424CarController car) {
            Write(car.frontAxle.leftWheel as VPKinematicWheelCollider,true);Write(car.frontAxle.rightWheel as VPKinematicWheelCollider,true);
            Write(car.rearAxle.leftWheel as VPKinematicWheelCollider,false);Write(car.rearAxle.rightWheel as VPKinematicWheelCollider,false);
        }
        void Write(VPKinematicWheelCollider wheel,bool front) {
            wheel.suspensionTravel.distance=(front?travelFront:travelRear)/1000;
            wheel.suspensionTravel.bumpStop=(front?bumpStopFront:bumpStopRear)/1000;
            wheel.suspensionDamper.springRate=(front?springFront:springRear)*1000;
            wheel.suspensionDamper.bumpStopRate=(front?bumpRateFront:bumpRateRear)*1000000;
        }
        public bool SuspensionMatches(Perrinn424CarController car)=>car
            && Matches(car.frontAxle.leftWheel as VPKinematicWheelCollider,true)&&Matches(car.frontAxle.rightWheel as VPKinematicWheelCollider,true)
            && Matches(car.rearAxle.leftWheel as VPKinematicWheelCollider,false)&&Matches(car.rearAxle.rightWheel as VPKinematicWheelCollider,false);
        bool Matches(VPKinematicWheelCollider wheel,bool front)=>wheel
            && Near(wheel.suspensionTravel.distance,(front?travelFront:travelRear)/1000)
            && Near(wheel.suspensionTravel.bumpStop,(front?bumpStopFront:bumpStopRear)/1000)
            && Near(wheel.suspensionDamper.springRate,(front?springFront:springRear)*1000)
            && Near(wheel.suspensionDamper.bumpStopRate,(front?bumpRateFront:bumpRateRear)*1000000);
        static bool Near(float a,float b)=>!float.IsNaN(a)&&!float.IsInfinity(a)&&Mathf.Abs(a-b)<=Mathf.Max(.00000001f,Mathf.Abs(b)*.00000024f);
        // Per-corner restoration retains even asymmetric Inspector values; writes always mirror an axle.
        public sealed class State
        {
            readonly VPKinematicWheelCollider[] wheels;readonly float[,] values=new float[4,5];
            public State(VPKinematicWheelCollider[] source) {
                wheels=source;
                for(int i=0;i<4;i++) {var w=wheels[i];values[i,0]=w.suspensionTravel.distance;values[i,1]=w.suspensionTravel.offset;
                    values[i,2]=w.suspensionTravel.bumpStop;values[i,3]=w.suspensionDamper.springRate;values[i,4]=w.suspensionDamper.bumpStopRate;}
            }
            public void Restore() {
                for(int i=0;i<4;i++)if(wheels[i]) {var w=wheels[i];w.suspensionTravel.distance=values[i,0];w.suspensionTravel.offset=values[i,1];
                    w.suspensionTravel.bumpStop=values[i,2];w.suspensionDamper.springRate=values[i,3];w.suspensionDamper.bumpStopRate=values[i,4];}
            }
        }
    }
}
