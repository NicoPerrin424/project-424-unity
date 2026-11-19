using UnityEngine;
namespace Perrinn.Drive424
{
    public struct Drive424TrackingTarget
    {
        public Vector3 position,velocity,angularVelocity;
        public Quaternion rotation;
    }
    public static class Drive424ClonePose
    {
        public static Quaternion HeadingRotation(Quaternion current,float heading) =>
            Quaternion.AngleAxis(Mathf.DeltaAngle(current.eulerAngles.y,heading),Vector3.up)*current;
    }
}
