using System;
using Perrinn424;
using Perrinn424.UI;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace VehiclePhysics.UI
{
    internal sealed class InputSetupView : IDisposable
    {
        public readonly InputSetupDialog dialog;
        public readonly RectTransform root;
        readonly Canvas inputCanvas;
        readonly DrivingMenuStyle style;
        readonly Sprite white;
        readonly bool isVr;

        public InputSetupView(InputSetupDialog source, Transform parent, Camera camera = null, Material material = null, float worldScale = 1, float fontDensity = 1)
        {
            isVr = camera != null;
            style = new DrivingMenuStyle(material, fontDensity);
            white = Sprite.Create(Texture2D.whiteTexture,
                new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), Vector2.one * .5f);

            // Clone the entire source hierarchy so its sibling detection dialogs keep their local references.
            var parents = source.GetComponentsInParent<Canvas>(true);
            var sourceCanvas = parents[parents.Length - 1];
            var staging = new GameObject("Input configuration staging");
            staging.SetActive(false);
            var clone = UnityEngine.Object.Instantiate(sourceCanvas.gameObject, staging.transform, false);
            clone.name = isVr ? "VR Input Configuration" : "Desktop Input Configuration";
            dialog = clone.GetComponentInChildren<InputSetupDialog>(true);
            dialog.gameObject.SetActive(false);
            dialog.wheelDetectDialog.gameObject.SetActive(false);
            dialog.pedalDetectDialog.gameObject.SetActive(false);
            dialog.buttonDetectDialog.gameObject.SetActive(false);
            inputCanvas = dialog.GetComponent<Canvas>();
            root = (RectTransform)clone.transform;
            root.anchorMin = root.anchorMax = root.pivot = Vector2.one * .5f;
            root.sizeDelta = new Vector2(820, 850);

            var scaler = clone.GetComponent<CanvasScaler>();
            if (isVr && scaler != null) scaler.dynamicPixelsPerUnit = 2;
            var group = clone.GetComponent<CanvasGroup>();
            if (group == null) group = clone.AddComponent<CanvasGroup>();
            group.blocksRaycasts = !isVr;
            var rootCanvas = clone.GetComponent<Canvas>();
            int baseOrder = isVr ? 32760 : 100;
            foreach (var childCanvas in clone.GetComponentsInChildren<Canvas>(true))
            {
                childCanvas.renderMode = isVr ? RenderMode.WorldSpace : RenderMode.ScreenSpaceOverlay;
                childCanvas.worldCamera = camera;
                childCanvas.overrideSorting = true;
                childCanvas.sortingOrder = childCanvas == rootCanvas ? baseOrder
                    : childCanvas == inputCanvas ? baseOrder + 1 : baseOrder + 2;
                childCanvas.pixelPerfect = false;
            }

            BuildInputs();
            BuildWheel(dialog.wheelDetectDialog);
            BuildPedal(dialog.pedalDetectDialog);
            BuildButton(dialog.buttonDetectDialog);
            root.SetParent(parent, false);
            root.anchoredPosition3D = new Vector3(0, 0, isVr ? 1.35f : 0f);
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one * worldScale;
            UnityEngine.Object.Destroy(staging);
        }

        public void Refresh()
        {
            inputCanvas.enabled = !dialog.wheelDetectDialog.gameObject.activeSelf
                && !dialog.pedalDetectDialog.gameObject.activeSelf && !dialog.buttonDetectDialog.gameObject.activeSelf;
        }

        void BuildInputs()
        {
            Prepare(dialog.transform, 820, 850);
            Label(dialog.transform, "Settings", 32, 20, 650, 46, 34);
            Label(dialog.transform, "Controls & Inputs", 32, 76, 650, 32, 25).color = DrivingMenuStyle.Accent;
            dialog.steeringSetup = Binding("Steering", 126);
            dialog.throttleSetup = Binding("Throttle", 184);
            dialog.brakeSetup = Binding("Brake", 242);
            dialog.gearUpSetup = Binding("Gear up", 300);
            dialog.gearDownSetup = Binding("Gear down", 358);
            dialog.liftAndCoastSetup = Binding("Lift & coast", 416);
            dialog.throttleBar = Meter(dialog.transform, 360, 232, 420, 5);
            dialog.brakeBar = Meter(dialog.transform, 360, 290, 420, 5);
            if (Drive424WheelFeedback.Enabled)
            {
                dialog.calibratedSteeringRange = Drive424WheelFeedback.SteeringRange;
                dialog.steeringRangeSetup = null;
                dialog.ffbForceGainSetup = Adjustment("Force feedback", 476, dialog.ffbForceGainSetup, 1f);
                dialog.ffbDamperGainSetup = Adjustment("Wheel damping", 526, dialog.ffbDamperGainSetup, 1f);
                Label(dialog.transform, "360° steering", 32, 584, 756, 32, 19).color = DrivingMenuStyle.Muted;
            }
            else
            {
                dialog.steeringRangeSetup = Adjustment("Wheel range", 530, dialog.steeringRangeSetup);
                dialog.ffbForceGainSetup = Adjustment("Force feedback", 590, dialog.ffbForceGainSetup);
                dialog.ffbDamperGainSetup = Adjustment("Wheel damping", 650, dialog.ffbDamperGainSetup);
                Label(dialog.transform, isVr
                    ? "Select Assign, then move your wheel, pedal or button.\nController: point & trigger  |  Mouse: click"
                    : "Select Assign, then move your wheel, pedal or button.", 32, 724, 756, 46, 19);
            }
            dialog.closeButton = Button(dialog.transform, "Save & back to menu", 180, 788, 460, 46, null);
            BuildSteeringTests();
        }

        void BuildSteeringTests()
        {
            bool direct = false;
            bool logging = false;
            bool unityFeedback = false;
            bool windows = Drive424WheelFeedback.Enabled;
            float height = windows ? 655 : 400;
            float footer = height - 74;
            var parent = (RectTransform)dialog.transform;
            var open = Button(parent, "Steering tests  ›", 538, 70, 250, 44, null);
            var controls = new System.Collections.Generic.List<GameObject>();
            foreach (Transform child in parent)
                if (child.gameObject.activeSelf) controls.Add(child.gameObject);

            var section = Rect(parent, "Steering tests section", 0, 0, 820, height);
            style.Fill(section, DrivingMenuStyle.Background);
            Label(section, "Settings", 32, 20, 650, 46, 34);
            Label(section, "Steering tests", 32, 76, 330, 32, 25).color = DrivingMenuStyle.Accent;
            var activeModel = Label(section, "", 370, 76, 418, 32, 19);
            activeModel.alignment = TextAnchor.MiddleRight;
            activeModel.color = DrivingMenuStyle.Muted;
            Label(section, "Steering model", 32, 135, 280, 48, 23);
            var v2 = Button(section, "V2", 330, 135, 216, 48, null);
            var rack = Button(section, "Direct rack solve", 556, 135, 232, 48, null);
            Label(section, "Extra logging", 32, 203, 280, 48, 23);
            var off = Button(section, "Off", 330, 203, 216, 48, null);
            var on = Button(section, "On", 556, 203, 232, 48, null);
            Action<bool> chooseFeedback = null;
            if (windows)
            {
                Label(section, "Force feedback", 32, 268, 280, 48, 23);
                var native = Button(section, "Standard", 330, 268, 216, 48, null);
                var unity = Button(section, "Unity test", 556, 268, 232, 48, null);
                var tuning = Rect(section, "Unity feedback tuning", 0, 0, 820, height);
                WheelAdjustment(tuning, "Test damping", 328, 200, 5, "%", Drive424WheelFeedback.DefaultDamping,
                    () => Drive424WheelFeedback.Damping, value => Drive424WheelFeedback.Damping = value);
                WheelAdjustment(tuning, "Friction", 384, 100, 5, "%", Drive424WheelFeedback.DefaultFriction,
                    () => Drive424WheelFeedback.Friction, value => Drive424WheelFeedback.Friction = value);
                WheelAdjustment(tuning, "Inertia", 440, 100, 5, "%", Drive424WheelFeedback.DefaultInertia,
                    () => Drive424WheelFeedback.Inertia, value => Drive424WheelFeedback.Inertia = value);
                WheelAdjustment(tuning, "Smoothing", 496, 30, 1, " ms", Drive424WheelFeedback.DefaultSmoothing,
                    () => Drive424WheelFeedback.Smoothing, value => Drive424WheelFeedback.Smoothing = value);

                void ChooseFeedback(bool alternate)
                {
                    unityFeedback = alternate;
                    Select(native, unity, alternate);
                    tuning.gameObject.SetActive(alternate);
                }

                native.onClick.AddListener(() => ChooseFeedback(false));
                unity.onClick.AddListener(() => ChooseFeedback(true));
                chooseFeedback = ChooseFeedback;
            }
            var activeFeedback = Label(section, "", 32, 107, 756, 22, 19);
            activeFeedback.color = DrivingMenuStyle.Muted;
            Button(section, "Back to controls", 32, footer, 286, 46, () => Show(false));
            style.Button(section, "Save & back to menu", 448, footer, 340, 46, () =>
            {
                Show(false);
                dialog.closeButton.onClick.Invoke();
            }, true);

            void Select(Button first, Button second, bool alternate)
            {
                SetChoice(first, !alternate);
                SetChoice(second, alternate);
            }

            void Show(bool show)
            {
                parent.sizeDelta = new Vector2(820, show ? height : 850);
                foreach (var child in controls) child.SetActive(!show);
                section.gameObject.SetActive(show);
            }

            v2.onClick.AddListener(() => Select(v2, rack, direct = false));
            rack.onClick.AddListener(() => Select(v2, rack, direct = true));
            off.onClick.AddListener(() => Select(off, on, logging = false));
            on.onClick.AddListener(() => Select(off, on, logging = true));
            dialog.Opened += () =>
            {
                direct = Drive424SteeringSettings.DirectRack;
                logging = Drive424SteeringSettings.ExtraLogging;
                unityFeedback = Drive424SteeringSettings.UnityFeedback;
                chooseFeedback?.Invoke(unityFeedback);
                Show(false);
            };
            open.onClick.AddListener(() =>
            {
                Show(true);
                var input = UnityEngine.Object.FindObjectOfType<Perrinn424Input>();
                activeModel.text = ActiveSteeringModel(input);
                activeFeedback.text = input
                    ? $"Current feedback · {(input.TestWheelFeedbackActive ? "Unity test" : "Standard")}   |   {input.SteeringLogStatus}"
                    : "";
                Select(v2, rack, direct);
                Select(off, on, logging);
                if (!isVr && UnityEngine.EventSystems.EventSystem.current != null)
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject((direct ? rack : v2).gameObject);
            });
            dialog.closeButton.onClick.AddListener(() => Drive424SteeringSettings.Save(direct, logging, unityFeedback));
            section.gameObject.SetActive(false);
        }

        static string ActiveSteeringModel(Perrinn424Input input)
        {
            var car = input ? input.GetComponentInParent<Perrinn424CarController>() : null;
            if (car == null) return "";
            if (car.DirectRackFailed) return "Solver fallback · force feedback off";
            return car.DirectRack != null ? "Current drive · Direct rack solve" : "Current drive · V2";
        }

        void SetChoice(Button button, bool selected)
        {
            Color color = selected ? DrivingMenuStyle.Highlight : DrivingMenuStyle.ButtonColor;
            button.targetGraphic.color = color;
            // The VR pointer reapplies the normal color when it moves off this button.
            if (isVr)
            {
                var colors = button.colors;
                colors.normalColor = color;
                button.colors = colors;
            }
            button.GetComponentInChildren<Text>().text = selected ? "✓ " + button.name : button.name;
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

        SliderValueGroup Adjustment(string name, float y, SliderValueGroup original, float? defaultValue = null)
        {
            var row = Rect(dialog.transform, name, 32, y, 756, 52);
            row.gameObject.SetActive(false);
            Label(row, name, 0, 0, 320, 48, 23);
            var group = row.gameObject.AddComponent<SliderValueGroup>();
            group.slider = original.slider;
            group.format = defaultValue.HasValue ? "0%" : original.format;
            group.multiplier = original.multiplier;
            group.text = Label(row, "", 410, 0, 210, 48, 23);
            group.text.alignment = TextAnchor.MiddleCenter;
            var slider = group.slider;
            float step = slider.wholeNumbers ? 1 : (slider.maxValue - slider.minValue) / 20;
            if (defaultValue.HasValue)
            {
                float baseline = defaultValue.Value;
                var showDefault = DefaultHint(row, group.text, baseline.ToString(group.format));
                void RefreshDefault(float amount) => showDefault(!Mathf.Approximately(amount * group.multiplier, baseline));
                slider.onValueChanged.AddListener(RefreshDefault);
                RefreshDefault(slider.value);
            }
            Button(row, "−", 338, 0, 60, 48, () => slider.value -= step);
            Button(row, "+", 632, 0, 60, 48, () => slider.value += step);
            row.gameObject.SetActive(true);
            return group;
        }

        Action<bool> DefaultHint(RectTransform row, Text current, string baseline)
        {
            var hint = Label(row, "Default " + baseline, 410, 27, 210, 20, 16);
            hint.alignment = TextAnchor.MiddleCenter;
            hint.color = DrivingMenuStyle.Muted;
            return changed =>
            {
                hint.gameObject.SetActive(changed);
                current.rectTransform.anchoredPosition = new Vector2(410, changed ? 9 : 0);
            };
        }

        void WheelAdjustment(Transform parent, string name, float y, int max, int step, string unit, int baseline,
            Func<int> getValue, Action<int> setValue)
        {
            var row = Rect(parent, name, 32, y, 756, 48);
            Label(row, name, 0, 0, 320, 48, 23);
            var value = Label(row, getValue() + unit, 410, 0, 210, 48, 23);
            value.alignment = TextAnchor.MiddleCenter;
            var showDefault = DefaultHint(row, value, baseline + unit);
            showDefault(getValue() != baseline);
            void Adjust(int delta)
            {
                setValue(Mathf.Clamp(getValue() + delta, 0, max));
                value.text = getValue() + unit;
                showDefault(getValue() != baseline);
            }

            Button(row, "−", 338, 0, 60, 48, () => Adjust(-step)).gameObject.name = "Decrease " + name;
            Button(row, "+", 632, 0, 60, 48, () => Adjust(step)).gameObject.name = "Increase " + name;
        }

        void BuildWheel(WheelDetectDialog detection)
        {
            Prepare(detection.transform, 820, 500);
            Label(detection.transform, "Assign steering", 32, 22, 756, 44, 32);
            Label(detection.transform, Drive424WheelFeedback.Enabled
                ? "Turn the wheel 180° right, then 180° left.\nCheck the response, then select Confirm."
                : "Turn the wheel fully right, then fully left.\nCheck the response, then select Confirm.", 32, 86, 756, 64, 23);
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
            style.Fill(Rect(target, "Panel", 0, 0, width, height), DrivingMenuStyle.Background, !isVr);
        }

        static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
            => DrivingMenuStyle.Rect(parent, name, x, y, width, height);

        Text Label(Transform parent, string text, float x, float y, float width, float height, int size)
            => style.Label(parent, text, x, y, width, height, size, Color.white);

        Button Button(Transform parent, string text, float x, float y, float width, float height, UnityAction action)
            => style.Button(parent, text, x, y, width, height, action);

        Image Meter(Transform parent, float x, float y, float width, float height)
        {
            var bg = Rect(parent, "Input meter", x, y, width, height);
            style.Fill(bg, DrivingMenuStyle.ButtonColor);
            var image = style.Fill(Rect(bg, "Response", 0, 0, width, height), DrivingMenuStyle.Accent);
            image.sprite = white;
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillAmount = 0;
            return image;
        }

        public void Dispose()
        {
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            UnityEngine.Object.Destroy(white);
        }
    }
}
