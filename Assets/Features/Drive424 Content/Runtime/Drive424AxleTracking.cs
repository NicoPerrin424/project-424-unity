using UnityEngine;
using Perrinn424.AutopilotSystem;
namespace Perrinn.Drive424
{
    public struct Drive424TrackingTarget
    {
        public Vector3 position, velocity, angularVelocity;
        public Quaternion rotation;
    }
    // Shared normal controller. No admission, prediction clocks, teleport or collision policy here.
    public static class Drive424AxleTracking
    {
        public static Quaternion HeadingRotation(Quaternion current, float heading) =>
            Quaternion.AngleAxis(Mathf.DeltaAngle(current.eulerAngles.y, heading), Vector3.up) * current;
        public static void Apply(Rigidbody body, Vector3 scale, PositionCorrector front, PositionCorrector rear, Drive424TrackingTarget target, float controlStep = -1)
        {
            rear.enabled = front.enabled; rear.PlanarForceLimitsEnabled = front.PlanarForceLimitsEnabled;
            rear.kp = front.kp; rear.ki = front.ki; rear.kd = front.kd;
            rear.maxForceP = front.maxForceP; rear.maxForceD = front.maxForceD;
            rear.PlanarIntegralLimit = front.PlanarIntegralLimit; rear.max = front.max; rear.mode = front.mode;
            Correct(front, new Vector3(0, body.centerOfMass.y, 0), scale, target, controlStep);
            Correct(rear, new Vector3(0, body.centerOfMass.y, -3), scale, target, controlStep);
        }
        public static void Hold(Rigidbody body, PositionCorrector front, PositionCorrector rear)
        {
            front.HoldPlanarAtPoint(new Vector3(0, body.centerOfMass.y, 0));
            rear.HoldPlanarAtPoint(new Vector3(0, body.centerOfMass.y, -3));
        }
        static void Correct(PositionCorrector corrector, Vector3 point, Vector3 scale, Drive424TrackingTarget target, float controlStep)
        {
            Vector3 offset = target.rotation * Vector3.Scale(point, scale);
            corrector.CorrectPlanarAtPoint(target.position + offset,
                target.velocity + Vector3.Cross(target.angularVelocity, offset), point, controlStep < 0 ? Time.fixedDeltaTime : controlStep);
        }
    }
}
