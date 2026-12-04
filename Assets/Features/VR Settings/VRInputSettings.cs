using Perrinn424.CameraSystem;
using Perrinn424.UI;
using UnityEngine;
using VehiclePhysics.InputManagement;
using VersionCompatibility;

namespace VehiclePhysics.UI
{
    [DisallowMultipleComponent]
    public sealed class VRInputSettings : MonoBehaviour
    {
        InputSetupHandler handler;
        VRInputDiagnostics diagnostics;
        Camera vrCamera;
        VRSettingsView view;
        VRDrivingActions actions;
        bool returnToMenu, autopilotAtPause;
        readonly VRSettingsPointer pointer = new VRSettingsPointer();
        readonly DrivingMenuDismissal dismissal = new DrivingMenuDismissal();
        readonly VRSettingsControllers controllers = new VRSettingsControllers();
        VPInputManager inputDriver;
        VPInputManager.UpdateMethod previousInputUpdate;
        int pointerSource, focusRequestsRecorded;
        Vector2 mousePosition = Vector2.one * .5f;
        float lastMouseTime = float.NegativeInfinity;
        bool previousDisableFFB, feedbackHeld, settingsOpen, menuActive, dismissedPrompt;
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
            if (!handler.isSetupOpen && UnityInput.GetKeyDown(DrivingMenuShortcuts.OpenKey))
            {
                if (view.exitConfirmation.activeSelf) view.ShowExitConfirmation(false);
                else if (settingsOpen) CloseSettings();
                else OpenSettings();
            }
            if (settingsOpen && !handler.isSetupOpen && DrivingMenu.TakeBackKey(DrivingMenuShortcuts.BackKey))
                view.NavigateBack();
        }

        void UpdatePresentation()
        {
            // The I shortcut can open the same VR dialog without visiting home.
            if (handler.isSetupOpen && !menuActive)
            {
                returnToMenu = true;
                BeginMenu();
            }
            if (menuActive && !settingsOpen && !handler.isSetupOpen)
            {
                if (handler.saveError != null)
                {
                    settingsOpen = true;
                    view.SetControlsUnavailable(true);
                }
                else if (returnToMenu)
                {
                    returnToMenu = false;
                    view.SetControlsUnavailable(false);
                    settingsOpen = true;
                }
                else EndMenu();
            }
            actions.RefreshCameraAccess();
            view.BindTraffic(actions.TrafficDisplay);
            view.RefreshActions(actions, pointer.Hovered);
            view.Show(settingsOpen, handler.isSetupOpen, !dismissedPrompt && !handler.hasSavedSetup);
        }

        void LateUpdate()
        {
            if (view == null) return;
            view.AlignWithCockpit();
            RecordInputDiagnostic("periodic");
            UpdateForceFeedback();
            PollInput(Application.isFocused);
        }

        internal void PollInput(bool focused)
        {
            bool controller = controllers.Poll(vrCamera, out Ray controllerRay, out bool controllerDown, out bool controllerUp);
            ProcessInputFrame(focused, focused ? UnityInput.mousePositionDelta : Vector2.zero,
                focused && UnityInput.GetKeyDownUnfiltered(UnityKey.Mouse0), focused && UnityInput.GetMouseButton(0),
                focused && UnityInput.GetMouseButtonUp(0), controller, controllerRay, controllerDown, controllerUp);
        }

        // XR remains usable when SteamVR owns desktop focus. Only desktop mouse
        // input depends on that focus; focus transitions still cancel held presses.
        internal void ProcessInputFrame(bool desktopFocused, Vector2 delta, bool down, bool held, bool up,
            bool controller, Ray controllerRay, bool controllerDown, bool controllerUp)
        {
            if (!desktopFocused) { delta = Vector2.zero; down = held = up = false; }
            if (delta.sqrMagnitude > .001f || down || held)
            {
                lastMouseTime = Time.unscaledTime;
                mousePosition += delta * .015f;
                mousePosition.x = Mathf.Clamp(mousePosition.x, .02f, .98f);
                mousePosition.y = Mathf.Clamp(mousePosition.y, .02f, .98f);
            }
            if (controllerDown) lastMouseTime = float.NegativeInfinity;
            bool mouse = desktopFocused && Time.unscaledTime - lastMouseTime < 2.5f;
            int source = mouse ? 1 : controller ? 2 : 0;
            if (source != pointerSource || (source == 2 && controllers.Changed))
            {
                pointer.Reset(); dismissal.Reset();
            }
            pointerSource = source;
            if (source == 0)
            {
                pointer.Reset(); dismissal.Reset();
                view.RefreshButtons(null);
                view.cursor.gameObject.SetActive(false);
                controllers.ShowRay(false, default, default);
                return;
            }
            if (mouse)
            {
                view.cursor.mouse = true;
                ProcessPointer(MouseRay(vrCamera, mousePosition), down, up);
                controllers.ShowRay(controller, controllerRay, controller ? VRSettingsPointer.GuidePoint(view.Page, controllerRay) : default);
            }
            else
            {
                ProcessControllerPointer(controllerRay, controllerDown, controllerUp);
                mousePosition = Vector2.one * .5f;
            }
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

        internal void ProcessControllerPointer(Ray ray, bool down, bool up)
        {
            view.cursor.mouse = false;
            ProcessPointer(ray, down, up);
            controllers.ShowRay(true, ray, view.cursor.transform.position);
        }

        // Kept separate from hardware polling for deterministic interaction tests.
        internal void ProcessPointer(Ray ray, bool down, bool up)
        {
            view.RefreshButtons(pointer.Hovered);
            var target = VRSettingsPointer.Pick(view.Page, view.Buttons, ray, out Vector3 point,
                view.cursor.mouse ? null : pointer.Hovered, view.cursor.mouse ? 0 : 6);
            Transform context = view.CanDismiss ? view.DismissalContext : null;
            // Controller movement belongs to the cockpit, not the headset/mirror
            // projection. Allow 5 cm at one metre (about 3 degrees) for hand jitter,
            // while preserving drag cancellation, including after returning.
            Vector3 position = view.cursor.mouse ? (Vector3)(Vector2)vrCamera.WorldToScreenPoint(ray.GetPoint(1f))
                : view.anchor.InverseTransformDirection(ray.GetPoint(1f) - view.anchor.position);
            float dragThreshold = view.cursor.mouse
                ? (UnityEngine.EventSystems.EventSystem.current ? UnityEngine.EventSystems.EventSystem.current.pixelDragThreshold : 5)
                : .05f;
            bool dismiss = dismissal.Step(context, DrivingMenuDismissal.Outside(view.DismissalBounds, ray, !view.cursor.mouse),
                down, up, position, dragThreshold);
            bool clicked = pointer.Step(target, down, up);
            if (dismiss) { CloseFromOutside(); pointer.Reset(); dismissal.Reset(); return; }
            view.RefreshButtons(pointer.Hovered);
            string source = view.cursor.mouse ? "mouse" : "controller";
            if (down) RecordInputDiagnostic(source + (target != null ? "-down-target" : "-down-empty"));
            if (up) RecordInputDiagnostic(source + (clicked ? "-click" : "-cancel"));
            // Keep the active pointer visible between controls so the menu can be found.
            view.cursor.gameObject.SetActive(true);
            view.cursor.transform.parent.SetPositionAndRotation(point - ray.direction * .005f, view.anchor.rotation);
            view.cursor.SetVerticesDirty();
            if (!view.firstUse.activeSelf) dismissedPrompt = true;
        }

        void CloseFromOutside()
        {
            if (!view.CanDismiss) return;
            if (handler.isSetupOpen)
            {
                handler.CloseInputSetup();
                if (handler.saveError != null)
                {
                    returnToMenu = false; settingsOpen = true;
                    view.SetControlsUnavailable(true); view.Show(true, false, false); return;
                }
            }
            CloseSettings();
        }

        void RecenterView()
        {
            var camera = vrCamera.GetComponent<VRCamera>();
            if (camera == null || !camera.isActiveAndEnabled) return;
            camera.Recenter();
            pointer.Reset(); dismissal.Reset();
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
            VRWindowFocus.BeginStartup(gameObject);
            // Never register a second input user while transferring the desktop UI.
            handler.CloseInputSetup();
            vrCamera = camera;
            actions = new VRDrivingActions(camera);
            view = new VRSettingsView(camera, handler.inputSetupDialog, OpenSettings, OpenControls, CloseSettings,
                ToggleAutopilot, ToggleHatch, ResetSimulation, ExitDriving, RecenterView, SelectCamera);
            view.RefreshActions(actions, pointer.Hovered);
            handler.presentationOverride = view.dialog;
            view.firstUse.SetActive(!handler.hasSavedSetup && !dismissedPrompt);
            CaptureCursor();
            pointer.Reset(); dismissal.Reset();
            diagnostics = VRInputDiagnostics.Begin();
            RecordInputDiagnostic("activated");
        }

        void OpenSettings()
        {
            VRWindowFocus.TryFocus();
            pointer.Reset(); dismissal.Reset();
            dismissedPrompt = true;
            settingsOpen = true;
            BeginMenu();
            view.OpenHome();
            view.SetControlsUnavailable(handler.saveError != null);
            view.Show(true, false, false);
        }

        void OpenControls()
        {
            if (handler.OpenInputSetup())
            {
                view.SetControlsUnavailable(false);
                returnToMenu = true;
                settingsOpen = false;
                view.Show(false, true, false);
            }
        }

        void CloseSettings()
        {
            pointer.Reset(); dismissal.Reset();
            settingsOpen = false;
            returnToMenu = false;
            handler.CloseInputSetup();
            EndMenu();
            view.Show(false, false, false);
        }

        void ToggleAutopilot()
        {
            view.SetAutopilotResult(actions.ToggleAutopilot());
            actions.RefreshCameraAccess();
            view.RefreshActions(actions, pointer.Hovered);
        }

        void SelectCamera(CameraController.Mode mode)
        {
            if (!actions.SelectCamera(mode)) return;
            pointer.Reset(); dismissal.Reset();
            view.RefreshActions(actions, pointer.Hovered);
        }

        void ToggleHatch()
        {
            actions.ToggleHatch();
            view.RefreshActions(actions, pointer.Hovered);
        }

        void ResetSimulation()
        {
            CloseSettings();
            VRDrivingActions.ResetSimulation();
        }

        void ExitDriving()
        {
            CloseSettings();
            VRDrivingActions.ExitDriving();
        }

        void BeginMenu()
        {
            if (menuActive) return;
            menuActive = true;
            // Assignment needs fresh keyboard and DirectInput samples even in solo
            // slow motion. Poll once per rendered frame while the menu owns input.
            inputDriver = FindObjectOfType<VPInputManager>();
            if (inputDriver != null)
            {
                previousInputUpdate = inputDriver.updateDevicesAt;
                inputDriver.updateDevicesAt = VPInputManager.UpdateMethod.Update;
            }
            UpdateForceFeedback();
        }

        void EndMenu()
        {
            if (!menuActive) return;
            ReleaseForceFeedback();
            if (inputDriver != null) inputDriver.updateDevicesAt = previousInputUpdate;
            inputDriver = null;
            menuActive = false;
        }

        void UpdateForceFeedback()
        {
            bool configuring = (handler && handler.isSetupOpen) || Perrinn.Drive424.Drive424InputBindings.Capturing;
            if (!configuring) { ReleaseForceFeedback(); return; }
            if (!feedbackHeld)
            {
                previousDisableFFB = InputManager.instance.runtime.disableForceFeedback;
                autopilotAtPause = actions != null && actions.AutopilotOn;feedbackHeld = true;
                foreach (var input in FindObjectsOfType<Perrinn424.Perrinn424Input>())input.GetForceFeedback()?.StopAllEffects();
            }
            InputManager.instance.runtime.disableForceFeedback = true;
        }
        void ReleaseForceFeedback()
        {
            if (!feedbackHeld) return;
            InputManager.instance.runtime.disableForceFeedback = actions != null && actions.AutopilotOn != autopilotAtPause
                ? actions.AutopilotOn : previousDisableFFB;
            feedbackHeld = false;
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
            VRWindowFocus.CancelStartup(gameObject);
            RecordInputDiagnostic("deactivated");
            diagnostics?.Finish();
            diagnostics = null;
            actions?.RestoreDrivingCamera();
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
            pointer.Reset(); dismissal.Reset();
            controllers.Dispose();
            pointerSource = 0;
            EndMenu();
            actions = null;
            ReleaseCursor();
            lastMouseTime = float.NegativeInfinity;
        }

        void RecordInputDiagnostic(string reason)
        {
            if (view != null) diagnostics = VRInputDiagnostics.BeginRequested(diagnostics);
            if (focusRequestsRecorded != VRWindowFocus.Requests && VRWindowFocus.LastOutcome != "pending")
            {
                focusRequestsRecorded = VRWindowFocus.Requests;
                diagnostics?.Tick("window-focus-" + VRWindowFocus.LastOutcome, menuActive, pointerSource,
                    view != null && view.cursor.gameObject.activeInHierarchy, controllers.RayVisible,
                    UnityInput.GetMouseButton(0), UnityInput.GetKeyDownUnfiltered(UnityKey.Mouse0), UnityInput.GetMouseButtonUp(0));
            }
            diagnostics?.Tick(reason, menuActive, pointerSource, view != null && view.cursor.gameObject.activeInHierarchy,
                controllers.RayVisible, UnityInput.GetMouseButton(0), UnityInput.GetKeyDownUnfiltered(UnityKey.Mouse0), UnityInput.GetMouseButtonUp(0));
        }

        void OnDisable() { Deactivate(); }
        void OnDestroy() { Deactivate(); }

        void OnApplicationFocus(bool focused)
        {
            RecordInputDiagnostic(focused ? "focus-gained" : "focus-lost");
            pointer.Reset(); dismissal.Reset();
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
            RecordInputDiagnostic(suspended ? "suspended" : "resumed");
            if (suspended) OnApplicationFocus(false);
            else if (Application.isFocused) OnApplicationFocus(true);
        }
    }
}
