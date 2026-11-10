#if UNITY_EDITOR
using System;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn.Drive424.Editor
{
    // Own distance counter and start-line detection, with no shared LapTimer writes.
    public sealed class Drive424CloneLapProgress : VehicleBehaviour
    {
        public double InitialDistance { get; set; }
        public Transform DetectionPoint { get; set; }
        public event Action BeginLap;
        public int StartLinePasses { get; private set; }
        bool seeded;
        LapSectorMark lastMark;
        float lastHitTime = -10;
        public override void OnEnableVehicle()
        {
            if (seeded) return;
            vehicle.telemetry.ResetDistance(InitialDistance);
            seeded = true;
        }
        void OnTriggerEnter(Collider other)
        {
            if (other != null) TryPassStartLine(other.GetComponent<LapSectorMark>());
        }
        public bool TryPassStartLine(LapSectorMark mark)
        {
            if (mark == null || !mark.isActiveAndEnabled || mark.sector != 0) return false;
            if (mark == lastMark && Time.fixedTime - lastHitTime < 10) return false;
            var box = mark.GetComponent<BoxCollider>();
            if (box == null || !box.isTrigger) return false;
            var body = vehicle.GetComponent<Rigidbody>();
            Vector3 point = DetectionPoint != null ? DetectionPoint.position : body.position;
            Vector3 velocity = body.GetPointVelocity(point);
            var plane = new Plane(mark.transform.TransformDirection(Vector3.forward),
                mark.transform.TransformPoint(box.center + Vector3.forward * box.size.z * -.5f));
            plane.Raycast(new Ray(point, velocity.normalized), out float hitDistance);
            vehicle.telemetry.ResetDistance(-hitDistance);
            lastMark = mark; lastHitTime = Time.fixedTime; StartLinePasses++;
            BeginLap?.Invoke();
            return true;
        }
    }
}
#endif
