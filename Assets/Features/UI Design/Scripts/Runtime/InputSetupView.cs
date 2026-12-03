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
        internal const float InputsHeight=1024;
        public readonly InputSetupDialog dialog;
        public readonly RectTransform root;
        internal DrivingKeycap BackKey { get; private set; }
        readonly Canvas inputCanvas;
        readonly DrivingMenuStyle style;
        readonly Sprite white;
        readonly bool isVr;
        Action refreshSpecialTest;
        Func<bool> backFromSpecialTest;

        internal void Back()
        {
            if (backFromSpecialTest?.Invoke() == true) return;
            dialog.closeButton.onClick.Invoke();
        }

        public InputSetupView(InputSetupDialog source, Transform parent, Camera camera = null, Material material = null, float worldScale = 1, float fontDensity = 1)
        {
            isVr = camera != null;
            style = new DrivingMenuStyle(material, fontDensity);
            white = Sprite.Create(Texture2D.whiteTexture,
                new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), Vector2.one * .5f);

            // Clone the configuration template so sibling detection dialogs keep their local references.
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
            root.sizeDelta = new Vector2(820, InputsHeight);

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
            dialog.NavigateBack = Back;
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
            refreshSpecialTest?.Invoke();
            inputCanvas.enabled = !dialog.wheelDetectDialog.gameObject.activeSelf
                && !dialog.pedalDetectDialog.gameObject.activeSelf && !dialog.buttonDetectDialog.gameObject.activeSelf;
        }

        void BuildInputs()
        {
            Prepare(dialog.transform, 820, InputsHeight);
            Label(dialog.transform, "Settings", 32, 24, 500, 46, 34);
            Label(dialog.transform, "Controls & Inputs", 32, 76, 650, 32, 25).color = DrivingMenuStyle.Accent;
            dialog.steeringSetup = Binding("Steering", 126);
            dialog.throttleSetup = Binding("Throttle", 184);
            dialog.brakeSetup = Binding("Brake", 242);
            dialog.gearUpSetup = Binding("Gear up", 300);
            dialog.gearDownSetup = Binding("Gear down", 358);
            dialog.liftAndCoastSetup = Binding("Lift & coast", 416);
            dialog.lookLeftSetup = Binding("Look left", 474);dialog.lookRightSetup = Binding("Look right", 532);
            dialog.pitLimiterSetup = Binding("Pit limiter", 590);
            dialog.throttleBar = Meter(dialog.transform, 360, 232, 420, 5);
            dialog.brakeBar = Meter(dialog.transform, 360, 290, 420, 5);
            if (Drive424WheelFeedback.Enabled)
            {
                dialog.calibratedSteeringRange = Drive424WheelFeedback.SteeringRange;
                dialog.steeringRangeSetup = null;
                dialog.ffbForceGainSetup = Adjustment("Force feedback", 650, dialog.ffbForceGainSetup, 1f);
                dialog.ffbDamperGainSetup = Adjustment("Wheel damping", 700, dialog.ffbDamperGainSetup, 1f);
                Label(dialog.transform, "360° steering", 32, 758, 756, 32, 19).color = DrivingMenuStyle.Muted;
            }
            else
            {
                dialog.steeringRangeSetup = Adjustment("Wheel range", 704, dialog.steeringRangeSetup);
                dialog.ffbForceGainSetup = Adjustment("Force feedback", 764, dialog.ffbForceGainSetup);
                dialog.ffbDamperGainSetup = Adjustment("Wheel damping", 824, dialog.ffbDamperGainSetup);
                Label(dialog.transform, isVr
                    ? "Select Assign, then move your wheel, pedal or button.\nController: point & trigger  |  Mouse: click"
                    : "Select Assign, then move your wheel, pedal or button.", 32, 898, 756, 46, 19);
            }
            dialog.closeButton = Button(dialog.transform, "Save & back to menu", 180, 962, 460, 46, null);
            BackKey = DrivingMenuBackButton.Place(style, dialog.closeButton, dialog.closeKey);
            BuildSpecialTests();
        }

        void BuildSpecialTests()
        {
            bool unityFeedback = false;
            bool windows = Drive424WheelFeedback.Enabled;
            float height = windows ? 930 : 612;
            float footer = height - 74;
            var parent = (RectTransform)dialog.transform;
            var open = Button(parent, "Special tests  ›", 538, 70, 250, 44, null);
            var controls = new System.Collections.Generic.List<GameObject>();
            foreach (Transform child in parent)
                if (child.gameObject.activeSelf) controls.Add(child.gameObject);

            var section = Rect(parent, "Special tests section", 0, 0, 820, height);
            style.Fill(section, DrivingMenuStyle.Background);
            Label(section, "Special tests", 32, 24, 300, 46, 30);
            var testStatus = Label(section, "", 350, 28, 230, 40, 19);
            testStatus.alignment = TextAnchor.MiddleRight;
            testStatus.color = DrivingMenuStyle.Muted;
            var content = Rect(section, "Lap plan", 0, 64, 820, height - 64);
            SpecialTestReplayView replayView = null;
            SpecialTestRaceView raceView = null;
            SpecialTestGraphicsView graphicsView = null;
            var replayButton = Button(section, "Replay bots  ›", 288, 120, 244, 44, () => replayView?.Open());
            var graphicsButton = Button(section, "Graphics tests  ›", 32, 120, 244, 44, () => graphicsView?.Open());
            var raceButton = Button(section, "Race starts  ›", 544, 120, 244, 44, () => raceView?.Open());
            foreach (var button in new[] { replayButton, graphicsButton, raceButton })
                button.GetComponentInChildren<Text>().fontSize = 20;
            Perrinn424Input input = null;
            bool recordSteering = false;
            string activationError = null;
            var lapPlan = new SpecialTestLapPlanView(section, content, style, isVr, kind =>
            {
                if (input) input.SpecialTestKind = kind;
                activationError = null;
            });
            var logging = Button(content, "Steering test logging", 414, 112, 374, 44, null);
            var activate = style.Button(content, "Activate test", 553, 402, 235, 48, null, true);
            var activateLabel = activate.GetComponentInChildren<Text>();
            CanvasGroup feedbackControls = null;
            Action<bool> chooseFeedback = null;
            if (windows)
            {
                var feedback = Rect(content, "Feedback settings", 0, 0, 820, height);
                feedbackControls = feedback.gameObject.AddComponent<CanvasGroup>();
                Label(feedback, "Force feedback", 32, 474, 280, 48, 23);
                var native = Button(feedback, "Standard", 330, 474, 216, 48, null);
                var unity = Button(feedback, "Unity test", 556, 474, 232, 48, null);
                var tuning = Rect(feedback, "Unity feedback tuning", 0, 0, 820, height);
                WheelAdjustment(tuning, "Test damping", 526, 200, 5, "%", Drive424WheelFeedback.DefaultDamping,
                    () => Drive424WheelFeedback.Damping, value => Drive424WheelFeedback.Damping = value);
                WheelAdjustment(tuning, "Friction", 578, 100, 5, "%", Drive424WheelFeedback.DefaultFriction,
                    () => Drive424WheelFeedback.Friction, value => Drive424WheelFeedback.Friction = value);
                WheelAdjustment(tuning, "Inertia", 630, 100, 5, "%", Drive424WheelFeedback.DefaultInertia,
                    () => Drive424WheelFeedback.Inertia, value => Drive424WheelFeedback.Inertia = value);
                WheelAdjustment(tuning, "Smoothing", 682, 30, 1, " ms", Drive424WheelFeedback.DefaultSmoothing,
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
            var sectionBack = DrivingMenuBackButton.Create(style, section, () => { if (lapPlan.PickerOpen) lapPlan.ClosePicker(); else Show(false); }, "Back to controls");
            var saveControls = style.Button(section, "Save controls", 448, footer, 340, 46, () =>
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
                replayView?.Hide();
                raceView?.Hide();
                graphicsView?.Hide();
                parent.sizeDelta = new Vector2(820, show ? height : InputsHeight);
                foreach (var child in controls) child.SetActive(!show);
                section.gameObject.SetActive(show);
            }

            dialog.Opened += () =>
            {
                unityFeedback = Drive424SteeringSettings.UnityFeedback;
                chooseFeedback?.Invoke(unityFeedback);
                Show(false);
            };
            open.onClick.AddListener(() =>
            {
                input = UnityEngine.Object.FindObjectOfType<Perrinn424Input>();
                activationError = null;
                recordSteering = input && input.SteeringTestLogging;
                lapPlan.Bind(input ? input.SteeringTestPlan : null, input ? input.TrackGripTestPlan : null,
                    input ? input.SpecialTestKind : Drive424TestKind.Steering);
                RefreshLogging();
                RefreshTest();
                Show(true);
                if (!isVr && activate.IsInteractable() && UnityEngine.EventSystems.EventSystem.current != null)
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(activate.gameObject);
            });
            logging.onClick.AddListener(() =>
            {
                recordSteering = !recordSteering;
                if (input) input.SteeringTestLogging = recordSteering;
                RefreshLogging();
            });
            activate.onClick.AddListener(() =>
            {
                if (!input || !input.ToggleSpecialTest(out activationError))
                {
                    RefreshTest();
                    return;
                }
                Show(false);
                dialog.closeButton.onClick.Invoke();
            });
            dialog.closeButton.onClick.AddListener(() => Drive424SteeringSettings.Save(unityFeedback));
            replayView = new SpecialTestReplayView(section, style, height);
            replayView.VisibilityChanged = visible => {
                if (visible) lapPlan.ClosePicker();
                content.gameObject.SetActive(!visible);
                sectionBack.gameObject.SetActive(!visible); saveControls.gameObject.SetActive(!visible);
                replayButton.gameObject.SetActive(!visible);
                graphicsButton.gameObject.SetActive(!visible);
                raceButton.gameObject.SetActive(!visible);
                if (!visible && section.gameObject.activeInHierarchy && UnityEngine.EventSystems.EventSystem.current)
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(replayButton.gameObject);
            };
            graphicsView = new SpecialTestGraphicsView(section, style);
            graphicsView.VisibilityChanged = visible => {
                if (visible) lapPlan.ClosePicker();
                content.gameObject.SetActive(!visible);
                sectionBack.gameObject.SetActive(!visible); saveControls.gameObject.SetActive(!visible);
                replayButton.gameObject.SetActive(!visible);
                graphicsButton.gameObject.SetActive(!visible);
                raceButton.gameObject.SetActive(!visible);
                testStatus.gameObject.SetActive(!visible);
                parent.sizeDelta = new Vector2(820, visible ? SpecialTestGraphicsView.Height : height);
                if (!visible && section.gameObject.activeInHierarchy && UnityEngine.EventSystems.EventSystem.current)
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(graphicsButton.gameObject);
            };
            raceView = new SpecialTestRaceView(section, style);
            raceView.VisibilityChanged = visible => {
                if (visible) lapPlan.ClosePicker();
                content.gameObject.SetActive(!visible);
                sectionBack.gameObject.SetActive(!visible); saveControls.gameObject.SetActive(!visible);
                replayButton.gameObject.SetActive(!visible);
                graphicsButton.gameObject.SetActive(!visible);
                raceButton.gameObject.SetActive(!visible);
                testStatus.gameObject.SetActive(!visible);
                parent.sizeDelta = new Vector2(820, visible ? SpecialTestRaceView.Height : height);
                if (!visible && section.gameObject.activeInHierarchy && UnityEngine.EventSystems.EventSystem.current)
                    UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(raceButton.gameObject);
            };
            backFromSpecialTest = () => {
                if (!section.gameObject.activeSelf) return false;
                if (raceView.Visible) raceView.Hide();
                else if (replayView.Visible) replayView.Hide();
                else if (graphicsView.Visible) graphicsView.Hide();
                else if (lapPlan.PickerOpen) lapPlan.ClosePicker();
                else {
                    Show(false);
                    UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(open.gameObject);
                }
                return true;
            };
            section.gameObject.SetActive(false);

            void RefreshTest()
            {
                bool running = input && input.SpecialTestActive;
                testStatus.text = input ? activationError ?? input.SpecialTestStatus : "Timed driving unavailable";
                logging.interactable = !running;
                activate.interactable = input;
                activateLabel.text = running ? "Cancel test" : "Activate test";
                lapPlan.SetRunning(running);
                if (feedbackControls) feedbackControls.interactable = !running;
            }
            void RefreshLogging()
            {
                SetChoice(logging, recordSteering);
                logging.GetComponentInChildren<Text>().text = recordSteering
                    ? "Steering test logging  ·  On" : "Steering test logging  ·  Off";
            }

            refreshSpecialTest = () =>
            {
                if (section.gameObject.activeInHierarchy) { RefreshTest(); replayView.Refresh(); graphicsView.Refresh(); raceView.Refresh(); }
            };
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
            Prepare(detection.transform, 820, 584);
            Label(detection.transform, "Assign steering", 32, 24, 500, 44, 30);
            detection.calibrationInstruction = Drive424WheelFeedback.Enabled
                ? "Turn the wheel 180° right, then 180° left."
                : "Turn the wheel fully right, then fully left.";
            detection.instructionText = Label(detection.transform, detection.calibrationInstruction, 32, 86, 756, 72, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            // A single centre-origin scale: left grows leftward, right grows rightward.
            detection.wheelLeftImage = Meter(detection.transform, 54, 292, 356, 26);
            detection.wheelLeftImage.fillOrigin = (int)Image.OriginHorizontal.Right;
            detection.wheelRightImage = Meter(detection.transform, 410, 292, 356, 26);
            style.Fill(Rect(detection.transform, "Steering centre", 409, 288, 2, 34), DrivingMenuStyle.Muted);
            Label(detection.transform, "← Left", 54, 260, 240, 32, 20);
            var right = Label(detection.transform, "Right →", 526, 260, 240, 32, 20);
            right.alignment = TextAnchor.MiddleRight;
            detection.responseText = Label(detection.transform, "Centre", 54, 332, 712, 34, 23);
            detection.responseText.alignment = TextAnchor.MiddleCenter;
            detection.checkButton = Button(detection.transform, "Check direction", 32, 394, 356, 52, null);
            detection.reverseButton = Button(detection.transform, "Reverse direction", 420, 394, 368, 52, null);
            detection.reverseButton.gameObject.SetActive(false);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 472, 230, 58, null);
            DrivingMenuBackButton.Place(style, detection.cancelButton);
            detection.restartButton = Button(detection.transform, "Restart", 294, 472, 230, 58, null);
            detection.okButton = Button(detection.transform, "Save steering", 556, 472, 230, 58, null);
            ReserveHeader(detection.transform);
        }

        void BuildPedal(PedalDetectDialog detection)
        {
            Prepare(detection.transform, 820, 594);
            Label(detection.transform, "Assign pedal", 32, 24, 500, 44, 30);
            Label(detection.transform, "Press fully, then release.\nEmpty when released; full when pressed.", 32, 86, 756, 64, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            detection.pedalImage = Meter(detection.transform, 54, 292, 712, 30);
            detection.reverseButton = Button(detection.transform, "Reverse direction", 210, 336, 400, 52, null);
            detection.reverseButton.interactable = false;
            detection.deadZoneText = Label(detection.transform, "Dead zone  0%", 54, 404, 440, 48, 23);
            detection.lessDeadZoneButton = Button(detection.transform, "−", 550, 404, 96, 48, null);
            detection.moreDeadZoneButton = Button(detection.transform, "+", 662, 404, 104, 48, null);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 472, 230, 58, null);
            DrivingMenuBackButton.Place(style, detection.cancelButton);
            detection.restartButton = Button(detection.transform, "Restart", 294, 472, 230, 58, null);
            detection.okButton = Button(detection.transform, "Confirm", 556, 472, 230, 58, null);
            ReserveHeader(detection.transform);
        }

        void BuildButton(ButtonDetectDialog detection)
        {
            Prepare(detection.transform, 820, 594);
            Label(detection.transform, "Assign button", 32, 24, 500, 44, 30);
            Label(detection.transform, "Press the button you want to use.\nCheck the response, then select Confirm.", 32, 86, 756, 64, 23);
            detection.deviceText = Label(detection.transform, "", 32, 168, 756, 40, 21);
            detection.controlText = Label(detection.transform, "", 32, 214, 756, 40, 21);
            detection.buttonImage = Meter(detection.transform, 54, 292, 712, 30);
            detection.conflictText = Label(detection.transform, "", 32, 334, 756, 70, 20);
            detection.conflictText.color = new Color32(239,172,150,255);
            detection.cancelButton = Button(detection.transform, "Cancel", 32, 452, 230, 58, null);
            DrivingMenuBackButton.Place(style, detection.cancelButton);
            detection.restartButton = Button(detection.transform, "Restart", 294, 452, 230, 58, null);
            detection.okButton = Button(detection.transform, "Confirm", 556, 452, 230, 58, null);
            ReserveHeader(detection.transform);
        }

        static void ReserveHeader(Transform page)
        {
            foreach (Transform child in page)
            {
                if (child.name == "Panel" || child.name == "Assign steering" || child.name == "Assign pedal"
                    || child.name == "Assign button" || child.GetComponent<DrivingMenuBackButton>()) continue;
                var rect = child as RectTransform;
                if (rect) rect.anchoredPosition -= new Vector2(0, 24);
            }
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
