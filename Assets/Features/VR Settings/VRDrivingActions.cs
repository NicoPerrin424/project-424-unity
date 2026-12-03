using System;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.CameraSystem;
using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace VehiclePhysics.UI
{
    // Session-local actions use the same vehicle APIs as the driving controls.
    internal sealed class VRDrivingActions
    {
        internal const string AutopilotUnavailableMessage = "Autopilot cannot engage here. Face the direction of travel.";
        internal const string ExitTitle = "Exit driving?";
        internal const string ExitMessage = "This ends the current driving session.";

        readonly VehicleBase car;
        readonly BaseAutopilot autopilot;
        readonly Perrinn424CadHatch hatch;
        readonly Rigidbody body;
        readonly CameraController cameras;
        bool cameraSelected;

        public VRDrivingActions(Camera camera)
        {
            Headset = camera ? camera.GetComponent<VRCamera>() : null;
            car = Drive424DrivingVehicle.Resolve(camera);
            if (car == null) return;
            autopilot = car.GetComponentInChildren<BaseAutopilot>();
            hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
            body = car.GetComponent<Rigidbody>();
            if (!camera) return;
            cameras = camera.GetComponentInParent<CameraController>();
            if (cameras == null || cameras.mainCamera != camera)
                cameras = Array.Find(UnityEngine.Object.FindObjectsOfType<CameraController>(), controller => controller.mainCamera == camera);
        }

        public bool CarAvailable => car != null && car.isActiveAndEnabled;
        public Drive424TrafficDisplay TrafficDisplay => CarAvailable && car.TryGetComponent<Drive424TrafficDisplay>(out var display)
            && display.isActiveAndEnabled ? display : null;
        public VRCamera Headset { get; private set; }
        public bool AutopilotSoloOnly => CarAvailable && !Drive424AutopilotPermission.Allowed(car);
        public bool AutopilotAvailable => CarAvailable && autopilot != null && autopilot.isActiveAndEnabled && autopilot.HasReference && autopilot.CanActivate;
        public bool AutopilotOn => AutopilotAvailable && autopilot.IsOn;
        public bool HatchAvailable => CarAvailable && hatch != null && hatch.isActiveAndEnabled;
        public bool HatchOpen => HatchAvailable && (!hatch.Fitted || !hatch.HeadrestFitted);
        public bool CanOpenHatch => HatchAvailable && body != null
            && body.velocity.sqrMagnitude < Mathf.Pow(Perrinn424CadHatch.RemovalSpeedLimitKph / 3.6f, 2);

        public string AutopilotLabel => !AutopilotAvailable ? "Autopilot: Unavailable" : AutopilotOn ? "Autopilot: On" : "Autopilot: Off";
        public bool HatchActionAvailable => HatchAvailable && (HatchOpen || CanOpenHatch);
        public string HatchLabel => HatchOpen ? "Hatch & headrest on" : HatchAvailable && !CanOpenHatch
            ? "Hatch & headrest off\nBelow 5 km/h" : "Hatch & headrest off";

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

        public static void ResetSimulation() => Drive424SimulationRestart.Request();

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
