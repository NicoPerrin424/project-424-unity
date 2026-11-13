using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.InputManagement;
using VersionCompatibility;


namespace Perrinn424.AutopilotSystem
{
    [RequireComponent(typeof(BaseAutopilot))]
    public class AutopilotInputController : VehicleBehaviour
    {
        [SerializeField]
        private BaseAutopilot autopilot;


        void OnEnable()
        {
            autopilot.OnStatusChanged += UpdateForceFeedback;
            UpdateForceFeedback(autopilot.IsOn);
        }

        void OnDisable()
        {
            autopilot.OnStatusChanged -= UpdateForceFeedback;
        }

        void Update()
        {
            if (UnityInput.GetKeyDown(UnityKey.Q)) autopilot.ToggleStatus();
        }

        private static void UpdateForceFeedback(bool autopilotOn)
        {
            // The VR menu owns force feedback while physics is paused.
            if (Time.timeScale > 0f)
                InputManager.instance.runtime.disableForceFeedback = autopilotOn;
        }

        private void Reset()
        {
            if (autopilot == null)
            {
                autopilot = this.GetComponent<BaseAutopilot>();
            }
        }
    }
}
