#if UNITY_EDITOR
using UnityEngine;
using VehiclePhysics;
using Perrinn424.CameraSystem;

namespace Perrinn.Drive424.Editor
{
    public static class Drive424GhostCarDetection
    {
        static Rigidbody Body(VehicleBase vehicle) => vehicle != null && vehicle.isActiveAndEnabled
            && vehicle.gameObject.scene.IsValid() && vehicle.gameObject.scene.isLoaded ? vehicle.GetComponent<Rigidbody>() : null;
        static bool DrivingView(Camera camera) => camera != null && camera.isActiveAndEnabled
            && camera.cameraType == CameraType.Game && camera.targetTexture == null;
        static Rigidbody Target(Camera camera, CameraController[] controllers)
        {
            var body = Body(Drive424EditorCameraOwner.Resolve(camera));
            if (body != null) return body;
            body = Body(camera.GetComponentInParent<VehicleBase>());
            if (body != null) return body;
            var rig = camera.GetComponentInParent<VPCameraController>();
            if (rig != null && rig.isActiveAndEnabled && rig.target != null) {
                body = Body(rig.target.GetComponentInParent<VehicleBase>());
                if (body != null) return body;
            }
            foreach (var controller in controllers) {
                if (!controller.isActiveAndEnabled || controller.mainCamera != camera || controller.tvCameraSystem == null) continue;
                rig = controller.tvCameraSystem.GetComponent<VPCameraController>();
                if (rig != null && rig.isActiveAndEnabled && rig.target != null) {
                    body = Body(rig.target.GetComponentInParent<VehicleBase>());
                    if (body != null) return body;
                }
            }
            return null;
        }
        public static Rigidbody Find()
        {
            var controllers = Object.FindObjectsOfType<CameraController>();
            var main = Camera.main;
            if (DrivingView(main)) {
                var target = Target(main, controllers);
                if (target != null) return target;
            }
            Rigidbody candidate = null;
            foreach (var camera in Camera.allCameras) {
                if (!DrivingView(camera)) continue;
                var target = Target(camera, controllers);
                if (target == null) continue;
                if (candidate != null && candidate != target) return null;
                candidate = target;
            }
            if (candidate != null) return candidate;
            foreach (var vehicle in Object.FindObjectsOfType<Perrinn424CarController>()) {
                var body = Body(vehicle);
                if (body == null) continue;
                if (candidate != null && candidate != body) return null;
                candidate = body;
            }
            return candidate;
        }
    }
}
#endif
