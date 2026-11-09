using System;
using System.Collections.Generic;
using Perrinn424.CameraSystem;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    // Builds a VR presentation around the existing setup/detection components.
    // Only the clone is restyled; the desktop prefab and bindings stay shared.
    internal sealed class VRSettingsView : IDisposable
    {
        public readonly Transform anchor;
        public readonly GameObject launcher, home, firstUse, exitConfirmation, cameraChoices;
        public readonly InputSetupDialog dialog;
        public readonly VRSettingsCursor cursor;
        public readonly Text status;
        public readonly Button resetHeadset, autopilot, hatch, resetSimulation;
        readonly Button resume, ghostTest, ghostPrediction, settingsButton;
        readonly GameObject ghostPanel;
        readonly Text ghostMetrics;
        readonly Dictionary<CameraController.Mode, Button> cameraButtons = new Dictionary<CameraController.Mode, Button>();
        public readonly Canvas canvas;
        readonly GameObject dialogRoot;
        readonly Material material;
        readonly Sprite white;
        readonly Font font;
        readonly float worldScale;
        readonly Canvas inputCanvas;
        readonly Dictionary<Transform, Button[]> pages = new Dictionary<Transform, Button[]>();
        static readonly Color Background = new Color32(14, 20, 25, 255);
        static readonly Color ButtonColor = new Color32(39, 53, 62, 255);
        static readonly Color Accent = new Color32(0, 235, 235, 255);

        public VRSettingsView(Camera camera, InputSetupDialog source, UnityAction open, UnityAction controls, UnityAction close, UnityAction toggleAutopilot,
            UnityAction toggleHatch, UnityAction reset, UnityAction exit, UnityAction recenter, UnityAction<CameraController.Mode> selectCamera)
        {
            var root = new GameObject("VR Menu Anchor");
            anchor = root.transform;
            anchor.SetParent(camera.transform.parent, false);
            Place(camera);
            material = new Material(Resources.Load<Shader>("VRRecenterGuide"));
            white = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), Vector2.one * .5f);
#if UNITY_2022_2_OR_NEWER
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
            worldScale = FitScale(camera);
            var ui = new GameObject("VR Menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            ui.layer = 5;
            ui.transform.SetParent(anchor, false);
            ui.transform.localPosition = new Vector3(0, 0, 1.35f);
            ui.transform.localScale = Vector3.one * worldScale;
            ((RectTransform)ui.transform).sizeDelta = new Vector2(820, 850);
            canvas = ui.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            canvas.sortingOrder = 32760;
            // Our world-ray pointer owns interaction. Prevent double clicks from
            // the desktop EventSystem at the locked OS cursor position.
            ui.GetComponent<CanvasGroup>().blocksRaycasts = false;

            launcher = Rect(ui.transform, "Launcher", 0, 0, 180, 64).gameObject;
            var launchRect = (RectTransform)launcher.transform;
            launchRect.anchorMin = launchRect.anchorMax = new Vector2(.5f, .5f);
            launchRect.anchoredPosition = new Vector2(280, -190);
            Button(launcher.transform, "Menu", 0, 0, 180, 64, open);
            cameraChoices = Rect(launcher.transform, "Autopilot cameras", 0, -396, 180, 372).gameObject;
            int cameraIndex = 0;
            foreach (var mode in CameraController.SelectableModes)
            {
                var choice = mode;
                cameraButtons.Add(mode, Button(cameraChoices.transform, CameraName(mode),
                    0, cameraIndex * 64, 180, 52, () => selectCamera(choice)));
                cameraIndex++;
            }
            cameraChoices.SetActive(false);
            firstUse = Rect(launcher.transform, "First use", -250, 82, 430, 128).gameObject;
            Panel(firstUse.transform, 430, 128);
            Label(firstUse.transform, "Set up your wheel & pedals\nOpen Menu, then Settings", 14, 12, 402, 64, 20);
            Button(firstUse.transform, "Dismiss", 140, 82, 150, 34, () => firstUse.SetActive(false));

            home = Rect(ui.transform, "Driving menu", 0, 50, 820, 750).gameObject;
            Panel(home.transform, 820, 750);
            Label(home.transform, "Menu", 48, 22, 724, 48, 34);
            resume = Button(home.transform, "Back to driving", 48, 80, 724, 84, close);
            var resumeColors = resume.colors;
            resumeColors.normalColor = new Color32(0, 95, 108, 255);
            resume.colors = resumeColors;
            resume.targetGraphic.color = resumeColors.normalColor;
            var resumeText = resume.GetComponentInChildren<Text>();
            resumeText.fontSize = 28;
            resumeText.fontStyle = FontStyle.Bold;
            autopilot = Button(home.transform, "Autopilot: Off", 48, 300, 724, 70, toggleAutopilot);
            resetHeadset = Button(home.transform, "Re-center VR headset position", 48, 184, 724, 64, recenter);
            hatch = Button(home.transform, "Hatch & headrest off", 48, 390, 350, 64, toggleHatch);
            resetSimulation = Button(home.transform, "Reset simulation", 422, 390, 350, 64, reset);
            bool ghostAvailable = Drive424GhostTest.Active != null;
            settingsButton = Button(home.transform, "Settings", 48, 478, ghostAvailable ? 350 : 724, 64, controls);
            ghostTest = Button(home.transform, "Ghost test: Off", 422, 478, 350, 64, () => Drive424GhostTest.Active?.Toggle());
            ghostTest.gameObject.SetActive(ghostAvailable);
            ghostPanel = Rect(launcher.transform, "Ghost metrics", -450, -320, 400, 280).gameObject;
            Panel(ghostPanel.transform, 400, 280);
            ghostPrediction = Button(ghostPanel.transform, "Raw", 12, 10, 376, 52, () => Drive424GhostTest.Active?.TogglePrediction());
            ghostMetrics = Label(ghostPanel.transform, "", 16, 72, 368, 196, 19);
            ghostPanel.SetActive(false);
            Button(home.transform, "Exit driving", 48, 590, 724, 58, () => ShowExitConfirmation(true));
            status = Label(home.transform, "", 48, 674, 724, 60, 21);
            home.SetActive(false);

            exitConfirmation = Rect(ui.transform, "Exit confirmation", 0, 240, 820, 370).gameObject;
            Panel(exitConfirmation.transform, 820, 370);
            Label(exitConfirmation.transform, "Exit driving?", 48, 36, 724, 48, 34);
            Label(exitConfirmation.transform, "This ends the current driving session.", 48, 108, 724, 60, 24);
            Button(exitConfirmation.transform, "Back to menu", 48, 240, 350, 64, () => ShowExitConfirmation(false));
            Button(exitConfirmation.transform, "Exit driving", 422, 240, 350, 64, exit);
            exitConfirmation.SetActive(false);

            // rootCanvas can report the inactive dialog's own canvas as its root.
            // Walk inactive parents explicitly so Unity remaps all sibling modals
            // into the clone rather than leaving references to desktop dialogs.
            var parents = source.GetComponentsInParent<Canvas>(true);
            var sourceCanvas = parents[parents.Length - 1];
            dialogRoot = UnityEngine.Object.Instantiate(sourceCanvas.gameObject, anchor);
            dialogRoot.name = "VR Input Configuration";
            dialog = dialogRoot.GetComponentInChildren<InputSetupDialog>(true);
            inputCanvas = dialog.GetComponent<Canvas>();
            var rect = (RectTransform)dialogRoot.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.sizeDelta = new Vector2(820, 850);
            rect.localPosition = new Vector3(0, 0, 1.35f);
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one * worldScale;
            var scaler = dialogRoot.GetComponent<CanvasScaler>();
            if (scaler != null) scaler.dynamicPixelsPerUnit = 2;
            var group = dialogRoot.GetComponent<CanvasGroup>();
            if (group == null) group = dialogRoot.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            foreach (var childCanvas in dialogRoot.GetComponentsInChildren<Canvas>(true))
            {
                childCanvas.renderMode = RenderMode.WorldSpace;
                childCanvas.worldCamera = camera;
                childCanvas.overrideSorting = true;
                childCanvas.sortingOrder = childCanvas.gameObject == dialog.gameObject ? 32761 : 32762;
                childCanvas.pixelPerfect = false;
            }
            dialogRoot.GetComponent<Canvas>().sortingOrder = 32760;
            BuildInputs();
            BuildWheel(dialog.wheelDetectDialog);
            BuildPedal(dialog.pedalDetectDialog);
            BuildButton(dialog.buttonDetectDialog);
            foreach (var page in new[] { launcher.transform, home.transform, exitConfirmation.transform, dialog.transform,
                dialog.wheelDetectDialog.transform, dialog.pedalDetectDialog.transform, dialog.buttonDetectDialog.transform })
                pages.Add(page, page.GetComponentsInChildren<Button>(true));

            var pointerCanvas = Rect(anchor, "VR Pointer", 0, 0, 64, 64);
            var overlay = pointerCanvas.gameObject.AddComponent<Canvas>();
            overlay.renderMode = RenderMode.WorldSpace;
            overlay.worldCamera = camera;
            overlay.sortingOrder = 32767;
            pointerCanvas.pivot = Vector2.one * .5f;
            pointerCanvas.sizeDelta = new Vector2(64, 64);
            pointerCanvas.localScale = Vector3.one * worldScale;
            var pointerGraphic = Rect(pointerCanvas, "Cursor", 0, 0, 64, 64);
            pointerGraphic.anchorMin = pointerGraphic.anchorMax = pointerGraphic.pivot = Vector2.one * .5f;
            pointerGraphic.anchoredPosition = Vector2.zero;
            cursor = pointerGraphic.gameObject.AddComponent<VRSettingsCursor>();
            cursor.material = material;
            cursor.raycastTarget = false;
            cursor.gameObject.SetActive(false);
        }

        public void Place(Camera camera)
        {
            anchor.SetPositionAndRotation(camera.transform.position, camera.transform.rotation);
            KeepLevel();
        }

        public void KeepLevel()
        {
            Vector3 forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up);
            if (forward.sqrMagnitude < .0001f)
                forward = Vector3.Cross(anchor.right, Vector3.up);
            anchor.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        static float FitScale(Camera camera)
        {
            const float distance = 1.35f;
            float height = 2 * distance * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f);
            float width = height * camera.aspect;
            if (camera.stereoEnabled)
            {
                // Use the headset's actual projection, not the desktop mirror FOV.
                var left = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left);
                var right = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right);
                height = 2 * distance / Mathf.Max(Mathf.Abs(left.m11), Mathf.Abs(right.m11));
                width = 2 * distance / Mathf.Max(Mathf.Abs(left.m00), Mathf.Abs(right.m00));
            }
            return Mathf.Min(.0013f, height * .8f / 850, width * .85f / 820);
        }

        public Transform Page
        {
            get
            {
                if (exitConfirmation.activeSelf) return exitConfirmation.transform;
                if (dialog.wheelDetectDialog.gameObject.activeSelf) return dialog.wheelDetectDialog.transform;
                if (dialog.pedalDetectDialog.gameObject.activeSelf) return dialog.pedalDetectDialog.transform;
                if (dialog.buttonDetectDialog.gameObject.activeSelf) return dialog.buttonDetectDialog.transform;
                if (dialog.gameObject.activeSelf) return dialog.transform;
                return home.activeSelf ? home.transform : launcher.transform;
            }
        }

        public void Show(bool settings, bool inputs, bool showFirstUse)
        {
            inputCanvas.enabled = !dialog.wheelDetectDialog.gameObject.activeSelf
                && !dialog.pedalDetectDialog.gameObject.activeSelf && !dialog.buttonDetectDialog.gameObject.activeSelf;
            if (!settings || inputs) exitConfirmation.SetActive(false);
            home.SetActive(settings && !inputs && !exitConfirmation.activeSelf);
            launcher.SetActive(!settings && !inputs);
            firstUse.SetActive(showFirstUse && launcher.activeSelf);
        }

        public void ShowExitConfirmation(bool show)
        {
            exitConfirmation.SetActive(show);
            home.SetActive(!show);
        }

        public void RefreshActions(VRDrivingActions actions, Button hovered)
        {
            var test = Drive424GhostTest.Active;
            ((RectTransform)settingsButton.transform).sizeDelta = new Vector2(test != null ? 350 : 724, 64);
            ghostTest.gameObject.SetActive(test != null);
            ghostTest.interactable = test != null && (test.Available || test.Running);
            ghostTest.GetComponentInChildren<Text>().text = test != null && test.Running ? "Ghost test: On" : "Ghost test: Off";
            ghostPanel.SetActive(test != null && test.Running);
            if (test != null) {
                ghostMetrics.text = test.Metrics;
                ghostPrediction.GetComponentInChildren<Text>().text = test.Predicted ? "Predicted" : "Raw";
            }
            SetButton(autopilot, actions.AutopilotOn ? "Autopilot: On" : "Autopilot: Off", actions.AutopilotAvailable);
            SetButton(hatch, actions.HatchOpen ? "Hatch & headrest on" : actions.HatchAvailable && !actions.CanOpenHatch
                ? "Hatch & headrest off\nBelow 5 km/h" : "Hatch & headrest off", actions.HatchAvailable && (actions.HatchOpen || actions.CanOpenHatch));
            resetSimulation.interactable = actions.CarAvailable;
            cameraChoices.SetActive(actions.CameraViewsAvailable);
            foreach (var pair in cameraButtons)
            {
                var colors = pair.Value.colors;
                colors.normalColor = pair.Key == actions.CurrentCamera ? new Color32(0, 95, 108, 255) : ButtonColor;
                pair.Value.colors = colors;
                if (pair.Value != hovered) pair.Value.targetGraphic.color = colors.normalColor;
                pair.Value.interactable = actions.CameraViewsAvailable;
            }
        }

        static string CameraName(CameraController.Mode mode)
        {
            switch (mode)
            {
                case CameraController.Mode.Driver: return "Cockpit";
                case CameraController.Mode.SmoothFollow: return "Follow";
                case CameraController.Mode.Orbit: return "Orbit";
                case CameraController.Mode.OrbitFixed: return "Fixed orbit";
                case CameraController.Mode.Tv: return "TV";
                case CameraController.Mode.PhysicsRear: return "Physics";
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        static void SetButton(Button button, string label, bool available)
        {
            button.GetComponentInChildren<Text>().text = label;
            button.interactable = available;
        }

        public Button[] Buttons => pages[Page];

        public void RefreshButtons(Button hovered)
        {
            foreach (var button in Buttons)
                if (button != null && button.targetGraphic != null)
                {
                    if (button != hovered)
                        button.targetGraphic.color = button.IsInteractable() ? button.colors.normalColor : new Color32(24, 30, 34, 180);
                    var text = button.GetComponentInChildren<Text>();
                    if (text != null) text.color = button.IsInteractable() ? Color.white : Color.gray;
                }
        }

        void BuildInputs()
        {
            Prepare(dialog.transform, 820, 850);
            Label(dialog.transform, "Settings", 32, 20, 650, 46, 34);
            Label(dialog.transform, "Controls & Inputs", 32, 76, 650, 32, 25).color = Accent;
            dialog.steeringSetup = Binding("Steering", 126);
            dialog.throttleSetup = Binding("Throttle", 190);
            dialog.brakeSetup = Binding("Brake", 254);
            dialog.gearUpSetup = Binding("Gear up", 318);
            dialog.gearDownSetup = Binding("Gear down", 382);
            dialog.liftAndCoastSetup = Binding("Lift & coast", 446);
            dialog.throttleBar = Meter(dialog.transform, 360, 238, 420, 5);
            dialog.brakeBar = Meter(dialog.transform, 360, 302, 420, 5);
            dialog.steeringRangeSetup = Adjustment("Wheel range", 530, dialog.steeringRangeSetup);
            dialog.ffbForceGainSetup = Adjustment("Force feedback", 590, dialog.ffbForceGainSetup);
            dialog.ffbDamperGainSetup = Adjustment("Wheel damping", 650, dialog.ffbDamperGainSetup);
            Label(dialog.transform, "Select Assign, then move your wheel, pedal or button.\nController: point & trigger  |  Mouse: click", 32, 724, 756, 46, 19);
            dialog.closeButton = Button(dialog.transform, "Save & back to menu", 180, 788, 460, 46, null);
        }

        ButtonLabelGroup Binding(string name, float y)
        {
            Label(dialog.transform, name, 32, y, 180, 48, 23);
            var button = Button(dialog.transform, "Assign", 220, y, 120, 48, null);
            var group = button.gameObject.AddComponent<ButtonLabelGroup>();
            group.button = button;
            group.label = Label(dialog.transform, "Not assigned", 360, y, 420, 46, 19);
            return group;
        }

        SliderValueGroup Adjustment(string name, float y, SliderValueGroup original)
        {
            var row = Rect(dialog.transform, name, 32, y, 756, 52);
            row.gameObject.SetActive(false);
            Label(row, name, 0, 0, 320, 48, 23);
            var group = row.gameObject.AddComponent<SliderValueGroup>();
            group.slider = original.slider;
            group.format = original.format;
            group.multiplier = original.multiplier;
            group.text = Label(row, "", 410, 0, 210, 48, 23);
            group.text.alignment = TextAnchor.MiddleCenter;
            var slider = group.slider;
            float step = slider.wholeNumbers ? 1 : (slider.maxValue - slider.minValue) / 20;
            Button(row, "−", 338, 0, 60, 48, () => slider.value -= step);
            Button(row, "+", 632, 0, 60, 48, () => slider.value += step);
            row.gameObject.SetActive(true);
            return group;
        }

        void BuildWheel(WheelDetectDialog detection)
        {
            Prepare(detection.transform, 820, 500);
            Label(detection.transform, "Assign steering", 32, 22, 756, 44, 32);
            Label(detection.transform, "Turn the wheel fully right, then fully left.\nCheck the response, then select Confirm.", 32, 86, 756, 64, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            detection.wheelLeftImage = Meter(detection.transform, 54, 292, 342, 26);
            detection.wheelRightImage = Meter(detection.transform, 424, 292, 342, 26);
            Label(detection.transform, "Left", 54, 324, 342, 32, 20);
            Label(detection.transform, "Right", 424, 324, 342, 32, 20);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 402, 230, 58, null);
            detection.restartButton = Button(detection.transform, "Restart", 294, 402, 230, 58, null);
            detection.okButton = Button(detection.transform, "Confirm", 556, 402, 230, 58, null);
        }

        void BuildPedal(PedalDetectDialog detection)
        {
            Prepare(detection.transform, 820, 500);
            Label(detection.transform, "Assign pedal", 32, 22, 756, 44, 32);
            Label(detection.transform, "Press the pedal fully, then release it completely.\nCheck the response, then select Confirm.", 32, 86, 756, 64, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            detection.pedalImage = Meter(detection.transform, 54, 292, 712, 30);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 402, 230, 58, null);
            detection.restartButton = Button(detection.transform, "Restart", 294, 402, 230, 58, null);
            detection.okButton = Button(detection.transform, "Confirm", 556, 402, 230, 58, null);
        }

        void BuildButton(ButtonDetectDialog detection)
        {
            Prepare(detection.transform, 820, 500);
            Label(detection.transform, "Assign button", 32, 22, 756, 44, 32);
            Label(detection.transform, "Press the button you want to use.\nCheck the response, then select Confirm.", 32, 86, 756, 64, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            detection.buttonImage = Meter(detection.transform, 54, 292, 712, 30);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 402, 230, 58, null);
            detection.restartButton = Button(detection.transform, "Restart", 294, 402, 230, 58, null);
            detection.okButton = Button(detection.transform, "Confirm", 556, 402, 230, 58, null);
        }

        void Prepare(Transform target, float width, float height)
        {
            foreach (Transform child in target) child.gameObject.SetActive(false);
            var rect = (RectTransform)target;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            Panel(target, width, height);
        }

        void Panel(Transform parent, float width, float height)
        {
            var panel = Rect(parent, "Panel", 0, 0, width, height);
            Graphic(panel.gameObject, Background);
        }

        Button Button(Transform parent, string text, float x, float y, float width, float height, UnityAction action)
        {
            var rect = Rect(parent, text, x, y, width, height);
            var image = Graphic(rect.gameObject, ButtonColor);
            var button = rect.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = ButtonColor;
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (action != null) button.onClick.AddListener(action);
            Label(rect, text, 6, 0, width - 12, height, height < 40 ? 18 : 24).alignment = TextAnchor.MiddleCenter;
            return button;
        }

        Text Label(Transform parent, string value, float x, float y, float width, float height, int size)
        {
            var rect = Rect(parent, value, x, y, width, height);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.text = value;
            text.alignment = TextAnchor.MiddleLeft;
            text.color = Color.white;
            text.material = material;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            return text;
        }

        Image Meter(Transform parent, float x, float y, float width, float height)
        {
            var bg = Rect(parent, "Input meter", x, y, width, height);
            Graphic(bg.gameObject, ButtonColor);
            var fill = Rect(bg, "Response", 0, 0, width, height);
            var image = Graphic(fill.gameObject, Accent);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillAmount = 0;
            return image;
        }

        Image Graphic(GameObject target, Color color)
        {
            var image = target.AddComponent<Image>();
            image.sprite = white;
            image.color = color;
            image.material = material;
            image.raycastTarget = false;
            return image;
        }

        static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        public void Dispose()
        {
            if (anchor != null) UnityEngine.Object.Destroy(anchor.gameObject);
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(white);
        }
    }
}
