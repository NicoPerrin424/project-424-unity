using Perrinn424.CameraSystem;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Menus and every reset entry point share the logical driving owner.
    public static class Drive424DrivingVehicle
    {
        public static VehicleBase Resolve(Camera camera)
        {
#if UNITY_EDITOR
            var logical = Drive424EditorCameraOwner.Resolve(camera);
            if (logical) return logical;
#endif
            var owner = camera ? camera.GetComponentInParent<VehicleBase>() : null;
            if (owner) return owner;
            var rig = camera ? camera.GetComponentInParent<VPCameraController>() : null;
            if (rig && rig.target) {
                owner = rig.target.GetComponentInParent<VehicleBase>();
                if (owner) return owner;
            }
            // Physics/alternate views can sit outside the rig that owns the target.
            foreach (var controller in Object.FindObjectsOfType<CameraController>()) {
                if (!camera || !controller.isActiveAndEnabled || controller.mainCamera != camera || !controller.tvCameraSystem) continue;
                rig = controller.tvCameraSystem.GetComponent<VPCameraController>();
                if (!rig || !rig.target) continue;
                owner = rig.target.GetComponentInParent<VehicleBase>();
                if (owner) return owner;
            }
            var cars = Object.FindObjectsOfType<Perrinn424CarController>();
            return cars.Length == 1 ? cars[0] : null;
        }
    }
}
