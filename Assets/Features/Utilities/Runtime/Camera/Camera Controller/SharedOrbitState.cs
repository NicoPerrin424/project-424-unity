using System;
using UnityEngine;

namespace Perrinn424.CameraSystem
{
    [Serializable]
    public sealed class OrbitCameraSettings
    {
        [Min(0.01f)] public float rotationDegreesPerPixel = 0.2f;
        [Range(0.01f, 0.5f)] public float zoomPerScrollStep = 0.06f;
        // Retained for serialized-scene compatibility; the final pose has one filter.
        [HideInInspector] public float zoomResponse = 20f;
        [Range(1f, 89f)] public float pitchLimit = 85f;
    }

    // One stored orbit, with no reference offsets, auto-aim or intermediate filters.
    public sealed class SharedOrbitState
    {
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public float Distance { get; private set; }
        public Vector3 Pan { get; private set; }
        public Quaternion Heading { get; private set; } = Quaternion.identity;
        public Vector3 SurfaceUp { get; private set; } = Vector3.up;
        float focusHeight;
        Vector3 trackUpInCar = Vector3.up;

        public void Initialize(float authoredDistance, float authoredHeight, float minDistance, float maxDistance)
        {
            float behind = Mathf.Max(0.5f, authoredDistance * 0.8f);
            float above = Mathf.Max(0f, authoredHeight * 0.8f);
            focusHeight = above * 0.4f;
            Pitch = Mathf.Atan2(above - focusHeight, behind) * Mathf.Rad2Deg;
            Distance = Mathf.Clamp(Mathf.Sqrt(behind * behind + (above - focusHeight) * (above - focusHeight)), minDistance, maxDistance);
            Yaw = 0f;
            Pan = Vector3.zero;
            trackUpInCar = Vector3.up;
            SurfaceUp = Vector3.up;
        }

        public void FollowCar(float aeroYawDegrees, Quaternion carRotation, Vector3 measuredTrackUpInCar)
        {
            float square = measuredTrackUpInCar.sqrMagnitude;
            // Keep the measured correction in CAR coordinates, never a cached
            // world plane. This also follows the interpolated render pose.
            if (square > 0.000001f && !float.IsInfinity(square))
                trackUpInCar = measuredTrackUpInCar.normalized;
            SurfaceUp = carRotation * trackUpInCar;
            var forward = Vector3.ProjectOnPlane(carRotation * Vector3.forward, SurfaceUp).normalized;
            // Use the aerodynamic yaw channel directly, including its low-speed
            // zeroing, instead of deriving a second slip from world velocity.
            Heading = Quaternion.LookRotation(Quaternion.AngleAxis(aeroYawDegrees, SurfaceUp) * forward, SurfaceUp);
        }

        public void Rotate(Vector2 degrees, float minPitch, float maxPitch)
        {
            Yaw = Mathf.Repeat(Yaw + degrees.x + 180f, 360f) - 180f;
            Pitch = Mathf.Clamp(Pitch + degrees.y, minPitch, maxPitch);
        }

        public void PanBy(Vector3 localDisplacement, Vector3 bounds)
        {
            var next = Pan + localDisplacement;
            Pan = new Vector3(Mathf.Clamp(next.x, -Mathf.Abs(bounds.x), Mathf.Abs(bounds.x)),
                Mathf.Clamp(next.y, -Mathf.Abs(bounds.y), Mathf.Abs(bounds.y)),
                Mathf.Clamp(next.z, -Mathf.Abs(bounds.z), Mathf.Abs(bounds.z)));
        }

        public void Zoom(float scroll, float rate, float minDistance, float maxDistance)
        {
            Distance = Mathf.Clamp(Distance * Mathf.Exp(-Mathf.Clamp(scroll, -20f, 20f) * rate), minDistance, maxDistance);
        }

        public Pose DesiredPose(Vector3 carPivot)
        {
            return DesiredPose(new Pose(carPivot, Heading));
        }

        public Pose DesiredPose(Pose reference)
        {
            // User offsets are applied AFTER filtering the car reference.
            var rotation = reference.rotation * Quaternion.Euler(Pitch, Yaw, 0f);
            var focus = reference.position + reference.rotation * (Vector3.up * focusHeight + Pan);
            return new Pose(focus - rotation * Vector3.forward * Distance, rotation);
        }

        public static Vector3 PanDisplacement(Vector2 pixels, Quaternion rotation, float distance, float fov, int viewportHeight)
        {
            float scale = 2f * distance * Mathf.Tan(fov * Mathf.Deg2Rad * 0.5f) / Mathf.Max(1, viewportHeight);
            return rotation * new Vector3(-pixels.x, -pixels.y, 0f) * scale;
        }
    }

    // Filter only the car reference: vertical position, pitch and roll; yaw is immediate.
    public sealed class SharedOrbitPoseFilter
    {
        public const float TimeConstant = 0.15f;
        Pose pose;
        bool initialized;

        public void Reset() => initialized = false;

        public Pose Apply(Pose desired, float deltaTime, Vector3 verticalAxis)
        {
            if (!initialized)
            {
                pose = desired;
                initialized = true;
            }
            else if (deltaTime > 0f)
            {
                float blend = 1f - Mathf.Exp(-deltaTime / TimeConstant);
                pose.position = Vector3.Lerp(pose.position, desired.position, blend);
            }
            // Retain lag only along track-relative up. Both longitudinal and
            // lateral position respond immediately, independent of orbit direction.
            pose.position = desired.position + Vector3.Project(pose.position - desired.position, verticalAxis);
            // Split rotational lag into swing (pitch/roll) and twist (yaw)
            // around track-relative up. Discard yaw lag before damping the rest.
            var error = pose.rotation * Quaternion.Inverse(desired.rotation);
            var axis = verticalAxis.normalized;
            float alongUp = Vector3.Dot(new Vector3(error.x, error.y, error.z), axis);
            var twist = new Quaternion(axis.x * alongUp, axis.y * alongUp, axis.z * alongUp, error.w);
            float square = Quaternion.Dot(twist, twist);
            twist = square > 0.000001f ? twist.normalized : Quaternion.identity;
            var tiltError = error * Quaternion.Inverse(twist);
            float remaining = Mathf.Exp(-Mathf.Max(0f, deltaTime) / TimeConstant);
            pose.rotation = Quaternion.Slerp(Quaternion.identity, tiltError, remaining) * desired.rotation;
            return pose;
        }
    }

}
