using System;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.CameraSystem;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VehiclePhysics.UI
{
    // Session-local actions use the same vehicle APIs as the driving controls.
    internal sealed class VRDrivingActions
    {
        internal static Action ReloadPackagedCircuit;

        readonly VehicleBase car;
        readonly BaseAutopilot autopilot;
        readonly Perrinn424CadHatch hatch;
        readonly Rigidbody body;
        readonly CameraController cameras;
        bool cameraSelected;

        public VRDrivingActions(Camera camera)
        {
            car = camera.GetComponentInParent<VehicleBase>();
            var controller = camera.GetComponentInParent<VPCameraController>();
            if (car == null && controller != null && controller.target != null)
                car = controller.target.GetComponentInParent<VehicleBase>();
            if (car == null)
            {
                // Some scene cameras live outside their rig. Only use an
                // unambiguous single 424, never an arbitrary vehicle.
                var cars = UnityEngine.Object.FindObjectsOfType<Perrinn424CarController>();
                if (cars.Length == 1) car = cars[0];
            }
            if (car == null) return;
            autopilot = car.GetComponentInChildren<BaseAutopilot>();
            hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
            body = car.GetComponent<Rigidbody>();
            cameras = camera.GetComponentInParent<CameraController>();
            if (cameras == null || cameras.mainCamera != camera)
                cameras = Array.Find(UnityEngine.Object.FindObjectsOfType<CameraController>(), controller => controller.mainCamera == camera);
        }

        public bool CarAvailable => car != null && car.isActiveAndEnabled;
        public Drive424TrafficDisplay TrafficDisplay => CarAvailable && car.TryGetComponent<Drive424TrafficDisplay>(out var display)
            && display.isActiveAndEnabled ? display : null;
        public bool AutopilotAvailable => CarAvailable && autopilot != null && autopilot.isActiveAndEnabled && autopilot.HasReference;
        public bool AutopilotOn => AutopilotAvailable && autopilot.IsOn;
        public bool HatchAvailable => CarAvailable && hatch != null && hatch.isActiveAndEnabled;
        public bool HatchOpen => HatchAvailable && (!hatch.Fitted || !hatch.HeadrestFitted);
        public bool CanOpenHatch => HatchAvailable && body != null
            && body.velocity.sqrMagnitude < Mathf.Pow(Perrinn424CadHatch.RemovalSpeedLimitKph / 3.6f, 2);

        public bool CameraViewsAvailable => AutopilotOn && cameras != null && cameras.isActiveAndEnabled;
        public CameraController.Mode CurrentCamera => cameras != null ? cameras.CurrentMode : CameraController.Mode.Driver;

        public bool SelectCamera(CameraController.Mode mode)
        {
            if (!CameraViewsAvailable || !CameraController.IsModeAvailable(mode)) return false;
            cameras.SetMode(mode);
            cameraSelected = mode != CameraController.Mode.Driver;
            return cameras.CurrentMode == mode;
        }

        public void RefreshCameraAccess()
        {
            if (cameraSelected && !CameraViewsAvailable) RestoreDrivingCamera();
        }

        public void RestoreDrivingCamera()
        {
            if (cameraSelected && cameras != null) cameras.SetMode(CameraController.Mode.Driver);
            cameraSelected = false;
        }

        public bool ToggleAutopilot()
        {
            if (!AutopilotAvailable) return false;
            bool wasOn = autopilot.IsOn;
            autopilot.ToggleStatus();
            return wasOn != autopilot.IsOn;
        }

        public void ToggleHatch()
        {
            if (!HatchAvailable) return;
            bool fitBoth = HatchOpen;
            if (!fitBoth && !CanOpenHatch) return;
            hatch.SetFitted(fitBoth);
            hatch.SetHeadrestFitted(fitBoth);
        }

        public static void ResetSimulation()
        {
            if (ReloadPackagedCircuit != null)
            {
                ReloadPackagedCircuit();
                return;
            }

            var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            // Editor driving scenes need not be enabled in Build Settings.
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            SceneManager.LoadScene(scene.path, LoadSceneMode.Single);
#endif
        }

        public static void ExitDriving()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
