using UnityEngine;
using VehiclePhysics.InputManagement;
using VersionCompatibility;

namespace VehiclePhysics.UI
{
    [DisallowMultipleComponent]
    public sealed class VRInputSettings : MonoBehaviour
    {
        InputSetupHandler handler;
        Camera vrCamera;
        VRSettingsView view;
        VRDrivingActions actions;
        bool returnToMenu, autopilotAtPause;
        readonly VRSettingsPointer pointer = new VRSettingsPointer();
        readonly VRSettingsControllers controllers = new VRSettingsControllers();
        VPInputManager inputDriver;
        VPInputManager.UpdateMethod previousInputUpdate;
        int pointerSource;
        VRCamera recenterCamera;
        bool recentering;
        Vector2 mousePosition = Vector2.one * .5f;
        float lastMouseTime = float.NegativeInfinity;
        float previousTimeScale;
        bool previousDisableFFB, settingsOpen, paused, dismissedPrompt;
        bool previousCursorVisible, cursorOwned;
        CursorLockMode previousCursorLock;

        void Awake()
        {
            handler = GetComponent<InputSetupHandler>();
        }

        void Update()
        {
            if (handler == null || !handler.isActiveAndEnabled || handler.inputSetupDialog == null)
            {
                Deactivate();
                return;
            }
            if (!VRCamera.IsVRActive())
            {
                Deactivate();
                return;
            }
            if (vrCamera == null || !vrCamera.isActiveAndEnabled)
            {
                Deactivate();
                var camera = FindCamera();
                if (camera != null) Activate(camera);
            }
            if (view == null) return;
            UpdatePresentation();
        }

        void UpdatePresentation()
        {
            // The I shortcut can open the same VR dialog without visiting home.
            if (handler.isSetupOpen && !paused)
            {
                returnToMenu = true;
                view.Place(vrCamera);
                PauseDriving();
            }
            if (paused && !settingsOpen && !handler.isSetupOpen)
            {
                if (handler.saveError != null)
                {
                    settingsOpen = true;
                    view.status.text = handler.saveError;
                }
                else if (returnToMenu)
                {
                    returnToMenu = false;
                    view.status.text = "";
                    settingsOpen = true;
                }
                else ResumeDriving();
            }
            view.RefreshActions(actions);
            if (recentering) return;
            view.Show(settingsOpen, handler.isSetupOpen, !dismissedPrompt && !handler.hasSavedSetup);
        }

        void LateUpdate()
        {
            if (view == null) return;
            view.KeepLevel();
            if (!Application.isFocused) return;
            if (paused)
            {
                Time.timeScale = 0;
                InputManager.instance.runtime.disableForceFeedback = true;
            }
            Vector2 delta = UnityInput.mousePositionDelta;
            bool down = UnityInput.GetMouseButtonDown(0);
            bool up = UnityInput.GetMouseButtonUp(0);
            if (delta.sqrMagnitude > .001f || down || UnityInput.GetMouseButton(0))
            {
                lastMouseTime = Time.unscaledTime;
                mousePosition += delta * .015f;
                mousePosition.x = Mathf.Clamp(mousePosition.x, .02f, .98f);
                mousePosition.y = Mathf.Clamp(mousePosition.y, .02f, .98f);
            }
            bool mouse = Time.unscaledTime - lastMouseTime < 2.5f;
            bool controller = controllers.Poll(vrCamera, out Ray controllerRay, out bool controllerDown, out bool controllerUp);
            int source = mouse ? 1 : controller ? 2 : 0;
            if (source != pointerSource || (source == 2 && controllers.Changed))
            {
                CancelRecenter();
                pointer.Reset();
            }
            pointerSource = source;
            if (source == 0)
            {
                pointer.Reset();
                view.cursor.gameObject.SetActive(false);
                controllers.ShowRay(false, default, default);
                return;
            }
            var ray = mouse ? MouseRay(vrCamera, mousePosition) : controllerRay;
            ProcessPointer(ray, mouse ? down : controllerDown, mouse ? up : controllerUp);
            controllers.ShowRay(!mouse && controller && !recentering && view.cursor.gameObject.activeSelf, ray, view.cursor.transform.position);
            view.cursor.mouse = mouse;
            view.cursor.SetVerticesDirty();
            if (!mouse) mousePosition = Vector2.one * .5f;
        }

        static Ray MouseRay(Camera camera, Vector2 position)
        {
            if (!camera.stereoEnabled)
                return camera.ViewportPointToRay(new Vector3(position.x, position.y, 0));

            // The mono/mirror projection may be much narrower than the headset.
            // Use the same headset extents as the panel fit, so the virtual mouse
            // can reach every button, including the save button at the bottom.
            var left = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left);
            var right = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right);
            float x = (position.x * 2 - 1) / Mathf.Max(Mathf.Abs(left.m00), Mathf.Abs(right.m00));
            float y = (position.y * 2 - 1) / Mathf.Max(Mathf.Abs(left.m11), Mathf.Abs(right.m11));
            return new Ray(camera.transform.position, camera.transform.TransformDirection(new Vector3(x, y, 1)));
        }

        // Kept separate from hardware polling for deterministic interaction tests.
        internal void ProcessPointer(Ray ray, bool down, bool up)
        {
            if (recentering)
            {
                if (recenterCamera == null || !recenterCamera.isActiveAndEnabled) CancelRecenter();
                else
                {
                    recenterCamera.UpdateSettingsRecenter(false, up, !up, pointerSource == 1 ? "mouse button" : "trigger");
                    if (up) FinishRecenter();
                }
                return;
            }
            view.RefreshButtons(pointer.Hovered);
            var target = VRSettingsPointer.Pick(view.Page, view.Buttons, ray, out Vector3 point);
            if (down && target == view.resetHeadset)
            {
                recenterCamera = vrCamera.GetComponent<VRCamera>();
                if (recenterCamera != null && recenterCamera.isActiveAndEnabled)
                {
                    recentering = true;
                    pointer.Reset();
                    view.home.SetActive(false);
                    view.launcher.SetActive(false);
                    view.cursor.gameObject.SetActive(false);
                    recenterCamera.UpdateSettingsRecenter(true, false, true, pointerSource == 1 ? "mouse button" : "trigger");
                }
                return;
            }
            pointer.Step(target, down, up);
            view.cursor.gameObject.SetActive(target != null);
            view.cursor.transform.parent.SetPositionAndRotation(point - ray.direction * .005f, view.anchor.rotation);
            view.cursor.SetVerticesDirty();
            if (!view.firstUse.activeSelf) dismissedPrompt = true;
        }

        void FinishRecenter()
        {
            recentering = false;
            recenterCamera = null;
            pointer.Reset();
            if (view != null)
            {
                view.Place(vrCamera);
                view.Show(settingsOpen, handler.isSetupOpen, false);
            }
        }

        void CancelRecenter()
        {
            if (!recentering) return;
            if (recenterCamera != null) recenterCamera.CancelSettingsRecenter();
            FinishRecenter();
        }

        Camera FindCamera()
        {
            foreach (var controller in FindObjectsOfType<VRCamera>())
            {
                var camera = controller.GetComponent<Camera>();
                if (controller.isActiveAndEnabled && camera != null && camera.isActiveAndEnabled
                    && camera.targetTexture == null && camera.stereoTargetEye != StereoTargetEyeMask.None)
                    return camera;
            }
            return null;
        }

        internal void Activate(Camera camera)
        {
            // Never register a second input user while transferring the desktop UI.
            handler.CloseInputSetup();
            vrCamera = camera;
            actions = new VRDrivingActions(camera);
            view = new VRSettingsView(camera, handler.inputSetupDialog, OpenSettings, OpenControls, CloseSettings,
                ToggleAutopilot, ToggleHatch, ResetCar, ExitDriving);
            view.RefreshActions(actions);
            handler.presentationOverride = view.dialog;
            view.firstUse.SetActive(!handler.hasSavedSetup && !dismissedPrompt);
            CaptureCursor();
            pointer.Reset();
        }

        void OpenSettings()
        {
            dismissedPrompt = true;
            settingsOpen = true;
            view.Place(vrCamera);
            PauseDriving();
            view.status.text = handler.saveError ?? "";
            view.Show(true, false, false);
        }

        void OpenControls()
        {
            if (handler.OpenInputSetup())
            {
                view.status.text = "";
                returnToMenu = true;
                settingsOpen = false;
                view.Show(false, true, false);
            }
        }

        void CloseSettings()
        {
            settingsOpen = false;
            returnToMenu = false;
            handler.CloseInputSetup();
            ResumeDriving();
            view.Show(false, false, false);
        }

        void ToggleAutopilot()
        {
            view.status.text = actions.ToggleAutopilot() ? "" : "Autopilot cannot engage here. Face the direction of travel.";
            view.RefreshActions(actions);
        }

        void ToggleHatch()
        {
            actions.ToggleHatch();
            view.RefreshActions(actions);
        }

        void ResetCar()
        {
            actions.ResetCar();
            view.status.text = "";
            view.RefreshActions(actions);
        }

        void ExitDriving()
        {
            CloseSettings();
            VRDrivingActions.ExitDriving();
        }

        void PauseDriving()
        {
            if (paused) return;
            paused = true;
            previousTimeScale = Time.timeScale;
            autopilotAtPause = actions.AutopilotOn;
            previousDisableFFB = InputManager.instance.runtime.disableForceFeedback;
            // Physics is paused, but assignment still needs fresh keyboard and
            // DirectInput samples. Let the existing driver poll once per frame.
            inputDriver = FindObjectOfType<VPInputManager>();
            if (inputDriver != null)
            {
                previousInputUpdate = inputDriver.updateDevicesAt;
                inputDriver.updateDevicesAt = VPInputManager.UpdateMethod.Update;
            }
            InputManager.instance.runtime.disableForceFeedback = true;
            foreach (var input in FindObjectsOfType<Perrinn424.Perrinn424Input>())
                input.GetForceFeedback()?.StopAllEffects();
            Time.timeScale = 0;
        }

        void ResumeDriving()
        {
            if (!paused) return;
            Time.timeScale = previousTimeScale;
            InputManager.instance.runtime.disableForceFeedback = actions != null && actions.AutopilotOn != autopilotAtPause
                ? actions.AutopilotOn : previousDisableFFB;
            if (inputDriver != null) inputDriver.updateDevicesAt = previousInputUpdate;
            inputDriver = null;
            paused = false;
        }

        void CaptureCursor()
        {
            if (cursorOwned) return;
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            cursorOwned = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void ReleaseCursor()
        {
            if (!cursorOwned) return;
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            cursorOwned = false;
        }

        internal void Deactivate()
        {
            CancelRecenter();
            if (view != null)
            {
                if (handler != null)
                {
                    handler.CloseInputSetup();
                    handler.presentationOverride = null;
                }
                view.Dispose();
                view = null;
            }
            vrCamera = null;
            settingsOpen = false;
            returnToMenu = false;
            pointer.Reset();
            controllers.Dispose();
            pointerSource = 0;
            ResumeDriving();
            actions = null;
            ReleaseCursor();
            lastMouseTime = float.NegativeInfinity;
        }

        void OnDisable() { Deactivate(); }
        void OnDestroy() { Deactivate(); }

        void OnApplicationFocus(bool focused)
        {
            CancelRecenter();
            pointer.Reset();
            controllers.Reset();
            pointerSource = 0;
            lastMouseTime = float.NegativeInfinity;
            if (view != null)
            {
                view.cursor.SetVerticesDirty();
                view.cursor.gameObject.SetActive(false);
            }
            if (!focused) ReleaseCursor();
            else if (view != null) CaptureCursor();
        }

        void OnApplicationPause(bool suspended)
        {
            if (suspended) OnApplicationFocus(false);
            else if (Application.isFocused) OnApplicationFocus(true);
        }
    }
}
