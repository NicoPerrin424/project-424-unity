using System;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Flags] public enum Drive424CloneRecoveryAxes {None=0,Height=1,Pitch=2,Roll=4,Motion=8}
    [Serializable] public sealed class Drive424CloneRecoverySettings
    {
        public float MaximumHeightError=1,MaximumTiltError=30;
        public float HeightLimit=>Number(MaximumHeightError,1,.25f,10);
        public float TiltLimit=>Number(MaximumTiltError,30,5,85);
        static float Number(float x,float fallback,float min,float max)=>float.IsNaN(x)||float.IsInfinity(x)?fallback:Mathf.Clamp(x,min,max);
    }
    // Detection only. Reinitialization belongs to the existing physics LOD suspend/resume path.
    public static class Drive424CloneRecovery
    {
        public static Drive424CloneRecoveryAxes Evaluate(Vector3 position,Quaternion rotation,Vector3 rootVelocity,Vector3 angularVelocity,
            Drive424TrackingTarget predicted,Drive424CloneRecoverySettings settings)
        {
            if(!Finite(predicted.position)||!Finite(predicted.velocity)||!Finite(predicted.angularVelocity)||!Valid(predicted.rotation))return Drive424CloneRecoveryAxes.None;
            float angularLimit=Mathf.Max(20,predicted.angularVelocity.magnitude+10);
            if(!Finite(position)||!Valid(rotation)||!Finite(rootVelocity)||!Finite(angularVelocity)
                || rootVelocity.sqrMagnitude>200*200 || angularVelocity.sqrMagnitude>angularLimit*angularLimit)
                return Drive424CloneRecoveryAxes.Height|Drive424CloneRecoveryAxes.Pitch|Drive424CloneRecoveryAxes.Roll|Drive424CloneRecoveryAxes.Motion;
            Vector3 wanted=predicted.rotation.eulerAngles,current=rotation.eulerAngles;
            var axes=Drive424CloneRecoveryAxes.None;
            if(Mathf.Abs(position.y-predicted.position.y)>settings.HeightLimit)
                axes|=Drive424CloneRecoveryAxes.Height;
            if(Mathf.Abs(Mathf.DeltaAngle(current.x,wanted.x))>settings.TiltLimit)
                axes|=Drive424CloneRecoveryAxes.Pitch;
            if(Mathf.Abs(Mathf.DeltaAngle(current.z,wanted.z))>settings.TiltLimit)
                axes|=Drive424CloneRecoveryAxes.Roll;
            return axes;
        }
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        static bool Finite(Vector3 p)=>Finite(p.x)&&Finite(p.y)&&Finite(p.z);
        static bool Valid(Quaternion q)
        {
            float magnitude=q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w;
            return Finite(magnitude)&&magnitude>.000001f;
        }
    }
}
