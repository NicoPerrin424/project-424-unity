using System;
using System.Collections.Generic;
using Perrinn.Drive424;
using Perrinn424;
using Perrinn424.CameraSystem;
using Perrinn424.UI;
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
        readonly Camera menuCamera;
        readonly RectTransform steeringNotice;
        readonly Text steeringNoticeText;
        bool centred;
        Vector3 menuHeading = Vector3.forward;
        readonly Vector3 cockpitAnchorPosition;
        readonly Quaternion cockpitAnchorRotation;
        public readonly GameObject launcher, home, firstUse, exitConfirmation, cameraChoices;
        public readonly InputSetupDialog dialog;
        public readonly VRSettingsCursor cursor;
        public readonly Text status;
        public readonly Button resetHeadset, autopilot, hatch, resetSimulation;
        readonly Button resume;
        readonly Dictionary<CameraController.Mode, Button> cameraButtons = new Dictionary<CameraController.Mode, Button>();
        public readonly Canvas canvas;
        readonly InputSetupView inputSetup;
        readonly Material material;
        readonly Sprite white;
        readonly Font font;
        readonly float worldScale;
        readonly RectTransform trafficMount;
        readonly RectTransform pillarStack;
        readonly Transform pillarRig;
        readonly Vector3 pillarPosition;
        readonly Quaternion pillarRotation;
        static readonly Vector3 LeftPillarOffset = new Vector3(-.70f, .105f, 1f);
        const float PillarScale = .00048f;
        readonly DrivingGuideView guide;
        readonly DrivingLapTimingView lapTimes;
        Drive424TrafficDisplay traffic;
        const int LauncherLeft = 412;
        const int LauncherWidth = 180;
        const int CameraChoicesTop = 396;
        readonly Dictionary<Transform, Button[]> pages = new Dictionary<Transform, Button[]>();
        static readonly Color Background = DrivingMenuStyle.Background;
        static readonly Color ButtonColor = DrivingMenuStyle.ButtonColor;
        static readonly Color Accent = DrivingMenuStyle.Accent;

        public VRSettingsView(Camera camera, InputSetupDialog source, UnityAction open, UnityAction controls, UnityAction close, UnityAction toggleAutopilot,
            UnityAction toggleHatch, UnityAction reset, UnityAction exit, UnityAction recenter, UnityAction<CameraController.Mode> selectCamera)
        {
            var root = new GameObject("VR Menu Anchor");
            anchor = root.transform;
            menuCamera = camera;
            anchor.SetParent(camera.transform.parent, false);
            Place(camera);
            cockpitAnchorPosition = anchor.localPosition;
            cockpitAnchorRotation = anchor.localRotation;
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

            launcher = Rect(ui.transform, "Launcher", 0, 0, LauncherWidth, 64).gameObject;
            var launchRect = (RectTransform)launcher.transform;
            launchRect.anchorMin = launchRect.anchorMax = new Vector2(.5f, .5f);
            launchRect.anchoredPosition = new Vector2(LauncherLeft, -190);
            Button(launcher.transform, "Menu", 0, 0, LauncherWidth, 64, open);
            cameraChoices = Rect(launcher.transform, "Autopilot cameras", 0, -CameraChoicesTop, LauncherWidth, 372).gameObject;
            int cameraIndex = 0;
            foreach (var mode in CameraController.SelectableModes)
            {
                var choice = mode;
                cameraButtons.Add(mode, Button(cameraChoices.transform, CameraName(mode),
                    0, cameraIndex * 64, LauncherWidth, 52, () => selectCamera(choice)));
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
            var timing = UnityEngine.Object.FindObjectOfType<DrivingLapTiming>();
            float menuButtonWidth = timing ? 224 : 350;
            Button(home.transform, "Settings", 48, 478, menuButtonWidth, 64, controls);
            Button(home.transform, "Driving guide", timing ? 298 : 422, 478, menuButtonWidth, 64, () => ShowGuide(true));
            if (timing)
                Button(home.transform, "Lap times", 548, 478, menuButtonWidth, 64, OpenLapTimes);
            Button(home.transform, "Exit driving", 48, 590, 724, 58, () => ShowExitConfirmation(true));
            status = Label(home.transform, "", 48, 674, 724, 60, 21);
            home.SetActive(false);

            guide = new DrivingGuideView(new DrivingMenuStyle(material), ui.transform, 0, (850 - DrivingGuideView.Height) / 2f, () => ShowGuide(false));
            guide.Root.gameObject.SetActive(false);

            // Keep the stack on the cockpit rig when the menu is re-aimed to the driver's gaze.
            pillarRig = camera.transform.parent;
            pillarRotation = camera.stereoEnabled ? Quaternion.identity : camera.transform.localRotation;
            Vector3 eye = camera.stereoEnabled ? Vector3.zero : camera.transform.localPosition;
            pillarPosition = eye + pillarRotation * LeftPillarOffset;
            pillarStack = Rect(ui.transform, "Left timing stack", 0, 0, 366, 490);
            pillarStack.localScale = Vector3.one * (PillarScale / worldScale);
            PlacePillarStack();

            if (timing)
            {
                lapTimes = new DrivingLapTimingView(new DrivingMenuStyle(material), pillarStack, ui.transform, timing, () => ShowLapTimes(false), 0);
                trafficMount = lapTimes.TrafficMount;
                const float detailScale = .84f;
                lapTimes.Root.localScale = Vector3.one * detailScale;
                lapTimes.Root.anchoredPosition = new Vector2((820 - lapTimes.Root.rect.width * detailScale) * .5f,
                    -(850 - lapTimes.Root.rect.height * detailScale) * .5f);
                lapTimes.Root.gameObject.SetActive(false);
                pages.Add(lapTimes.Root, lapTimes.Root.GetComponentsInChildren<Button>(true));
            }
            else
            {
                trafficMount = Rect(pillarStack, "Relative times mount", 20, 0,
                    Drive424TrafficDisplay.PanelWidth, Drive424TrafficDisplay.PanelHeight);
            }

            exitConfirmation = Rect(ui.transform, "Exit confirmation", 0, 240, 820, 370).gameObject;
            Panel(exitConfirmation.transform, 820, 370);
            Label(exitConfirmation.transform, "Exit driving?", 48, 36, 724, 48, 34);
            Label(exitConfirmation.transform, "This ends the current driving session.", 48, 108, 724, 60, 24);
            Button(exitConfirmation.transform, "Back to menu", 48, 240, 350, 64, () => ShowExitConfirmation(false));
            Button(exitConfirmation.transform, "Exit driving", 422, 240, 350, 64, exit);
            exitConfirmation.SetActive(false);

            inputSetup = new InputSetupView(source, anchor, camera, material, worldScale);
            dialog = inputSetup.dialog;
            foreach (var page in new[] { launcher.transform, home.transform, exitConfirmation.transform, guide.Root, dialog.transform,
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

            steeringNotice = Rect(camera.transform, "Steering test notice", 0, 0, 560, 54);
            steeringNotice.pivot = new Vector2(.5f, .5f);
            steeringNotice.localScale = Vector3.one * worldScale;
            var noticeCanvas = steeringNotice.gameObject.AddComponent<Canvas>();
            noticeCanvas.renderMode = RenderMode.WorldSpace;
            noticeCanvas.worldCamera = camera;
            noticeCanvas.sortingOrder = 32759;
            var noticeStyle = new DrivingMenuStyle(material);
            noticeStyle.Fill(steeringNotice, Background);
            steeringNoticeText = noticeStyle.Label(steeringNotice, "", 8, 0, 544, 54, 24, Color.white,
                FontStyle.Bold, TextAnchor.MiddleCenter);
            steeringNotice.gameObject.SetActive(false);
            Application.onBeforeRender += FollowHeadLevel;
        }

        public void Place(Camera camera)
        {
            if (centred)
            {
                FollowHeadLevel();
                return;
            }
            anchor.SetPositionAndRotation(camera.transform.position, camera.transform.rotation);
            KeepLevel();
        }

        public void KeepLevel()
        {
            if (centred)
            {
                FollowHeadLevel();
                return;
            }
            Vector3 forward = Vector3.ProjectOnPlane(anchor.forward, Vector3.up);
            if (forward.sqrMagnitude < .0001f)
                forward = Vector3.Cross(anchor.right, Vector3.up);
            anchor.rotation = Quaternion.LookRotation(forward, Vector3.up);
            PlacePillarStack();
        }

        // Run after VRCamera updates the tracked pose for rendering.
        [BeforeRenderOrder(100)]
        void FollowHeadLevel()
        {
            if (!centred && !steeringNotice.gameObject.activeSelf) return;
            var eye = menuCamera.transform;
            Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up);
            if (forward.sqrMagnitude >= .0001f)
                menuHeading = forward.normalized;
            Quaternion rotation = Quaternion.LookRotation(menuHeading, Vector3.up);
            if (centred) anchor.SetPositionAndRotation(eye.position, rotation);
            if (steeringNotice.gameObject.activeSelf)
                steeringNotice.SetPositionAndRotation(eye.position + menuHeading * 1.35f + Vector3.up * .25f, rotation);
        }

        void PlacePillarStack()
        {
            if (!pillarStack) return;
            pillarStack.SetPositionAndRotation(
                pillarRig ? pillarRig.TransformPoint(pillarPosition) : pillarPosition,
                pillarRig ? pillarRig.rotation * pillarRotation : pillarRotation);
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
            float launcherFit = width * .95f / (2 * (LauncherLeft + LauncherWidth));
            return Mathf.Min(.0013f, height * .8f / 850, launcherFit);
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
                if (LapTimesOpen) return lapTimes.Root;
                if (guide.Root.gameObject.activeSelf) return guide.Root;
                return home.activeSelf ? home.transform : launcher.transform;
            }
        }

        public void Show(bool settings, bool inputs, bool showFirstUse)
        {
            bool showCentred = settings || inputs;
            string notice = showCentred ? null : Drive424SteeringTest.Notice;
            steeringNotice.gameObject.SetActive(notice != null);
            if (notice != null)
            {
                steeringNoticeText.text = notice;
                FollowHeadLevel();
            }
            if (centred != showCentred)
            {
                centred = showCentred;
                if (centred)
                {
                    menuHeading = anchor.forward;
                    FollowHeadLevel();
                }
                else
                {
                    anchor.localPosition = cockpitAnchorPosition;
                    anchor.localRotation = cockpitAnchorRotation;
                    KeepLevel();
                }
            }
            inputSetup.Refresh();
            if (!settings || inputs)
            {
                exitConfirmation.SetActive(false);
                guide.Root.gameObject.SetActive(false);
                if (LapTimesOpen) lapTimes.Root.gameObject.SetActive(false);
            }
            home.SetActive(settings && !inputs && !exitConfirmation.activeSelf && !guide.Root.gameObject.activeSelf && !LapTimesOpen);
            launcher.SetActive(!settings && !inputs);
            if (lapTimes != null) lapTimes.ShowSummary(launcher.activeSelf);
            else trafficMount.gameObject.SetActive(launcher.activeSelf);
            lapTimes?.Update(LapTimesOpen);
            firstUse.SetActive(showFirstUse && launcher.activeSelf);
        }

        bool LapTimesOpen => lapTimes != null && lapTimes.Root.gameObject.activeSelf;

        void OpenLapTimes()
        {
            lapTimes.Open();
            ShowLapTimes(true);
        }

        void ShowLapTimes(bool show)
        {
            lapTimes.Root.gameObject.SetActive(show);
            home.SetActive(!show);
        }

        void ShowGuide(bool show)
        {
            guide.Root.gameObject.SetActive(show);
            home.SetActive(!show);
        }

        public void ShowExitConfirmation(bool show)
        {
            exitConfirmation.SetActive(show);
            home.SetActive(!show);
        }

        public void BindTraffic(Drive424TrafficDisplay display)
        {
            if (ReferenceEquals(traffic, display)) return;
            if (traffic) traffic.SetVrPresentation(null, null);
            traffic = display;
            if (traffic) traffic.SetVrPresentation(trafficMount, material);
        }

        public void RefreshActions(VRDrivingActions actions, Button hovered)
        {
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
            Application.onBeforeRender -= FollowHeadLevel;
            if (steeringNotice) UnityEngine.Object.Destroy(steeringNotice.gameObject);
            BindTraffic(null);
            inputSetup.Dispose();
            if (anchor != null) UnityEngine.Object.Destroy(anchor.gameObject);
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(white);
        }
    }
}
