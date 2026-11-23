using UnityEngine;

namespace Perrinn424
{
    // Reconstruct the road normal in CAR coordinates from the channels consumed by
    // aerodynamics. No raycasts, forces or changes to the published values.
    public static class RideHeightTrackFrame
    {
        public static bool TryRelativeUp(Vector3 frontSensorCentre, Vector3 rearSensorCentre,
            int frontHeightMm, int rearHeightMm, int frontRollMilliDegrees, int rearRollMilliDegrees,
            float rideHeightRange, out Vector3 normal)
        {
            normal = Vector3.up;
            float frontHeight = frontHeightMm / 1000f;
            float rearHeight = rearHeightMm / 1000f;
            if (rideHeightRange <= 0f || frontHeight >= rideHeightRange || rearHeight >= rideHeightRange) return false;
            var bodyUp = Vector3.up;
            var frontGround = frontSensorCentre - bodyUp * frontHeight;
            var rearGround = rearSensorCentre - bodyUp * rearHeight;
            // GroundTracker's roll is body-relative: undo it to recover each
            // sampled axle's road-right direction in car coordinates.
            var frontRight = Quaternion.AngleAxis(-frontRollMilliDegrees / 1000f, Vector3.forward) * Vector3.right;
            var rearRight = Quaternion.AngleAxis(-rearRollMilliDegrees / 1000f, Vector3.forward) * Vector3.right;
            var candidate = Vector3.Cross(frontGround - rearGround, frontRight + rearRight);
            float square = candidate.sqrMagnitude;
            if (!(square > 0.000001f) || float.IsInfinity(square)) return false;
            normal = candidate.normalized;
            if (Vector3.Dot(normal, Vector3.up) < 0f) normal = -normal;
            return true;
        }
    }
}
