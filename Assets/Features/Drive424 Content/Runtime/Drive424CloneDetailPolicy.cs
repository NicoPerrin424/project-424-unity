using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    public enum Drive424CloneDetailLevel { Physics, Predicted, Hidden }
    [Serializable]
    public sealed class Drive424CloneDetailSettings
    {
        public float PhysicsDistance = 50, VisibilityDistance = 200;
        public float PhysicsAheadSeconds=1f, PhysicsBehindSeconds=.5f;
        public float HideAheadSeconds=5, HideBehindSeconds=2;
        static float Number(float value,float fallback,float min,float max) => Mathf.Clamp(float.IsNaN(value)||float.IsInfinity(value)?fallback:value,min,max);
        public float NearDistance => Number(PhysicsDistance,50,5,200);
        public float FarDistance => Number(VisibilityDistance,200,NearDistance+25,2000);
        public Drive424CloneDetailLevel Select(float distance,Drive424CloneDetailLevel current,float gap=float.NaN,bool testGap=false)
        {
            if (float.IsNaN(distance) || float.IsInfinity(distance) || distance<0) return Drive424CloneDetailLevel.Hidden;
            // HUD convention: a negative gap is ahead; positive is behind.
            if(!float.IsNaN(gap) && !float.IsInfinity(gap)) {
                if(!testGap && distance<=NearDistance)return Drive424CloneDetailLevel.Physics;
                float nearGap=gap<=0?Number(PhysicsAheadSeconds,1f,.1f,10):Number(PhysicsBehindSeconds,.5f,.1f,10);
                float farGap=gap<=0?Number(HideAheadSeconds,5,nearGap+.5f,60):Number(HideBehindSeconds,2,nearGap+.5f,60);
                float magnitude=Mathf.Abs(gap);
                if(magnitude <= nearGap*(current==Drive424CloneDetailLevel.Physics?1:.85f))return Drive424CloneDetailLevel.Physics;
                if(magnitude>farGap || (current==Drive424CloneDetailLevel.Hidden && magnitude>=farGap*.85f))return Drive424CloneDetailLevel.Hidden;
                return Drive424CloneDetailLevel.Predicted;
            }
            if (float.IsNaN(distance) || float.IsInfinity(distance) || distance<0) return Drive424CloneDetailLevel.Hidden;
            float near=NearDistance,far=FarDistance;
            if (current==Drive424CloneDetailLevel.Physics && distance<=near) return Drive424CloneDetailLevel.Physics;
            if (distance<near*.9f) return Drive424CloneDetailLevel.Physics;
            if (distance>far || (current==Drive424CloneDetailLevel.Hidden && distance>=far*.9f)) return Drive424CloneDetailLevel.Hidden;
            return Drive424CloneDetailLevel.Predicted;
        }
    }
}
