using UnityEngine;
using VehiclePhysics;
using VersionCompatibility;

namespace Perrinn424.CameraSystem
{
    [RequireComponent(typeof(CameraController))]
    internal class CameraControllerInput : MonoBehaviour
    {
        [SerializeField]
        private CameraController cameraController;

        [SerializeField]
        private VPCameraController VPCameraController;

        public UnityKey nextMode = UnityKey.C;


        private UnityKey vpCameraControllerKey;


        private void OnEnable()
        {
            vpCameraControllerKey = VPCameraController.changeCameraKey;
            VPCameraController.changeCameraKey = UnityKey.None;
        }

        private void OnDisable()
        {
            VPCameraController.changeCameraKey = vpCameraControllerKey;
        }

        private void Update()
        {
            if (UnityInput.GetKeyDown(nextMode))
            {
                cameraController.NextMode();
            }
        }

        private void Reset()
        {
            cameraController = this.GetComponent<CameraController>();
        }
    }
}
