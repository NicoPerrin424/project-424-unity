using Perrinn424;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VehiclePhysics.UI
{
    // Session-local actions use the same vehicle APIs as the driving controls.
    internal sealed class VRDrivingActions
    {
        readonly VehicleBase car;
        readonly BaseAutopilot autopilot;
        readonly Perrinn424CadHatch hatch;
        readonly Rigidbody body;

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
                var cars = Object.FindObjectsOfType<Perrinn424CarController>();
                if (cars.Length == 1) car = cars[0];
            }
            if (car == null) return;
            autopilot = car.GetComponentInChildren<BaseAutopilot>();
            hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
            body = car.GetComponent<Rigidbody>();
        }

        public bool CarAvailable => car != null && car.isActiveAndEnabled;
        public bool AutopilotAvailable => CarAvailable && autopilot != null && autopilot.isActiveAndEnabled && autopilot.HasReference;
        public bool AutopilotOn => AutopilotAvailable && autopilot.IsOn;
        public bool HatchAvailable => CarAvailable && hatch != null && hatch.isActiveAndEnabled;
        public bool HatchOpen => HatchAvailable && (!hatch.Fitted || !hatch.HeadrestFitted);
        public bool CanOpenHatch => HatchAvailable && body != null
            && body.velocity.sqrMagnitude < Mathf.Pow(Perrinn424CadHatch.RemovalSpeedLimitKph / 3.6f, 2);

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
            var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            // Editor driving scenes need not be enabled in Build Settings.
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path,
                new LoadSceneParameters(LoadSceneMode.Single));
#else
            // Bundled circuit scenes have no Build Settings index.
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
