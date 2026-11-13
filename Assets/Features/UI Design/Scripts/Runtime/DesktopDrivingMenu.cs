using System;
using Perrinn.Drive424;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.UI;
using VehiclePhysics.Timing;
using VersionCompatibility;

namespace Perrinn424.UI
{
    internal sealed class DesktopDrivingMenu : IDisposable
    {
        const float PreferredPanelScale = 1.25f;
        readonly InputSetupHandler inputSettings;
        readonly InputSetupView settingsView;
        bool settingsWereOpen;
        readonly DrivingMenuAudio audio = new DrivingMenuAudio();
        readonly Canvas overlay;
        readonly RectTransform steeringNotice;
        readonly Text steeringNoticeText;
        readonly Button launcher;
        readonly RectTransform menu;
        readonly RectTransform exitConfirmation;
        readonly Button cancelExit;
        readonly Button resume;
        readonly Button autopilot;
        readonly Button hatch;
        readonly Button resetSimulation;
        readonly Text autopilotLabel;
        readonly Text hatchLabel;
        VRDrivingActions actions;
        readonly Text settingsStatus;
        readonly float menuHeight;
        readonly DrivingGuideView guide;
        readonly DrivingLapTimingView lapTimes;
        Drive424TrafficDisplay traffic;

        public DesktopDrivingMenu(RectTransform launcherParent, InputSetupHandler inputSettings)
        {
            this.inputSettings = inputSettings;
            overlay = launcherParent.GetComponentInParent<Canvas>(true);
            var style = new DrivingMenuStyle(fontDensity: PreferredPanelScale);
            steeringNotice = DrivingMenuStyle.Rect(overlay.transform, "Steering test notice", 0, 0, 960, 92);
            steeringNotice.anchorMin = steeringNotice.anchorMax = new Vector2(.5f, .79f);
            steeringNotice.pivot = new Vector2(.5f, 1);
            steeringNotice.anchoredPosition = Vector2.zero;
            style.Fill(steeringNotice, DrivingMenuStyle.Background);
            style.Fill(DrivingMenuStyle.Rect(steeringNotice, "Accent", 0, 0, 960, 5), DrivingMenuStyle.Accent);
            steeringNoticeText = style.Label(steeringNotice, "", 16, 5, 928, 87, 42, Color.white,
                FontStyle.Bold, TextAnchor.MiddleCenter);
            steeringNotice.gameObject.SetActive(false);
            launcher = style.Button(overlay.transform, "Menu", 0, 0, 174, 58, OpenMenu, true);
            var launcherRect = (RectTransform)launcher.transform;
            launcherRect.anchorMin = launcherRect.anchorMax = launcherRect.pivot = Vector2.one;
            launcherRect.anchoredPosition = new Vector2(-20, -24);
            style.Fill(DrivingMenuStyle.Rect(launcherRect, "Accent", 0, 0, 4, 58), DrivingMenuStyle.Accent);

            var timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
            menuHeight = 454;
            menu = DrivingMenuStyle.Rect(overlay.transform, "Desktop driving menu", 0, 0, 560, menuHeight);
            Center(menu);
            style.Fill(menu, DrivingMenuStyle.Background, true);
            style.Label(menu, "Menu", 24, 16, 512, 42, 34, Color.white, FontStyle.Bold);
            style.Fill(DrivingMenuStyle.Rect(menu, "Header rule", 24, 69, 512, 2), DrivingMenuStyle.Line);
            resume = style.Button(menu, "Back to driving", 24, 92, 512, 58, Close, true);
            autopilot = style.Button(menu, "Autopilot: Off", 24, 162, 248, 58, ToggleAutopilot);
            hatch = style.Button(menu, "Hatch & headrest off", 288, 162, 248, 58, ToggleHatch);
            autopilotLabel = autopilot.GetComponentInChildren<Text>();
            hatchLabel = hatch.GetComponentInChildren<Text>();
            resetSimulation = style.Button(menu, "Reset simulation", 24, 232, 248, 58, ResetSimulation);
            style.Button(menu, "Settings", 288, 232, 248, 58, OpenSettings);
            style.Button(menu, "Driving guide", 24, 302, timer ? 248 : 512, 58, OpenGuide);
            if (timer)
            {
                style.Button(menu, "Lap times", 288, 302, 248, 58, OpenLapTimes);
                lapTimes = new DrivingLapTimingView(style, launcherParent, overlay.transform, DrivingLapTiming.GetOrCreate(timer), OpenMenu);
                Center(lapTimes.Root);
                lapTimes.Root.gameObject.SetActive(false);
            }
            style.Button(menu, "Exit driving", 24, 372, 512, 58, OpenExitConfirmation);
            settingsStatus = style.Label(menu, "", 24, 438, 512, 58, 19, DrivingMenuStyle.Muted);
            menu.gameObject.SetActive(false);

            exitConfirmation = DrivingMenuStyle.Rect(overlay.transform, "Desktop exit confirmation", 0, 0, 560, 220);
            Center(exitConfirmation);
            style.Fill(exitConfirmation, DrivingMenuStyle.Background, true);
            style.Label(exitConfirmation, VRDrivingActions.ExitTitle, 24, 16, 512, 42, 34, Color.white, FontStyle.Bold);
            style.Label(exitConfirmation, VRDrivingActions.ExitMessage, 24, 69, 512, 44, 21, DrivingMenuStyle.Muted);
            cancelExit = style.Button(exitConfirmation, "Back to menu", 24, 136, 248, 58, OpenMenu);
            style.Button(exitConfirmation, "Exit driving", 288, 136, 248, 58, ExitDriving);
            exitConfirmation.gameObject.SetActive(false);

            guide = new DrivingGuideView(style, overlay.transform, 0, 0, OpenMenu);
            Center(guide.Root);
            guide.Root.gameObject.SetActive(false);

            if (inputSettings.inputSetupDialog)
            {
                settingsView = new InputSetupView(inputSettings.inputSetupDialog, overlay.transform, fontDensity: PreferredPanelScale);
                inputSettings.desktopPresentation = settingsView.dialog;
            }
        }

        public bool BindTraffic(Drive424TrafficDisplay display)
        {
            if (lapTimes == null) return false;
            if (traffic == display) return true;
            if (traffic) traffic.SetDesktopPresentation(null);
            traffic = display;
            if (traffic) traffic.SetDesktopPresentation(lapTimes.TrafficMount);
            return true;
        }

        public void Update()
        {
            bool desktop = !VRCamera.IsVRActive();
            string notice = desktop ? Drive424SteeringTest.Notice : null;
            if (notice != null && !steeringNotice.gameObject.activeSelf) steeringNotice.SetAsLastSibling();
            steeringNotice.gameObject.SetActive(notice != null);
            if (notice != null)
            {
                steeringNoticeText.text = notice;
                float width = ((RectTransform)overlay.transform).rect.width;
                // Keep the notice readable in the small Game view as the overlay scales down.
                float minimumScale = .5f / overlay.scaleFactor;
                float fit = width * .9f / steeringNotice.rect.width;
                steeringNotice.localScale = Vector3.one * Mathf.Min(Mathf.Max(1f, minimumScale), fit);
            }
            bool settingsOpen = settingsView != null && inputSettings && inputSettings.activeDialog == settingsView.dialog;
            bool returnFromSettings = desktop && settingsWereOpen && !settingsOpen;
            settingsWereOpen = desktop && settingsOpen;
            bool available = desktop && overlay && overlay.isActiveAndEnabled && inputSettings && inputSettings.isActiveAndEnabled
                && !inputSettings.isSetupOpen;
            if (!available)
                HidePages();
            if (launcher && launcher.gameObject.activeSelf != available)
                launcher.gameObject.SetActive(available);
            lapTimes?.Update(LapTimesOpen);
            if (settingsOpen)
            {
                settingsView.Refresh();
                Fit(settingsView.root, ((RectTransform)overlay.transform).rect);
            }
            if (!available)
            {
                audio.SetPaused(desktop && settingsOpen && overlay && overlay.isActiveAndEnabled);
                return;
            }
            if (returnFromSettings) OpenMenu();

            if (UnityInput.GetKeyDown(UnityKey.M))
            {
                if (exitConfirmation.gameObject.activeSelf) OpenMenu();
                else if (menu.gameObject.activeSelf || guide.Root.gameObject.activeSelf || LapTimesOpen) Close();
                else OpenMenu();
            }

            var bounds = ((RectTransform)overlay.transform).rect;
            if (menu.gameObject.activeSelf)
            {
                RefreshActions();
                Fit(menu, bounds);
            }
            if (exitConfirmation.gameObject.activeSelf) Fit(exitConfirmation, bounds);
            if (guide.Root.gameObject.activeSelf) Fit(guide.Root, bounds);
            if (LapTimesOpen) Fit(lapTimes.Root, bounds);
            audio.SetPaused(menu.gameObject.activeSelf || exitConfirmation.gameObject.activeSelf
                || guide.Root.gameObject.activeSelf || LapTimesOpen || settingsOpen);
        }

        bool LapTimesOpen => lapTimes != null && lapTimes.Root && lapTimes.Root.gameObject.activeSelf;

        void OpenMenu()
        {
            if (actions == null || !actions.CarAvailable) actions = new VRDrivingActions(Camera.main);
            RefreshActions();
            SetStatus(inputSettings.saveError ?? "");
            Show(menu, resume);
        }

        void RefreshActions()
        {
            autopilotLabel.text = actions.AutopilotLabel;
            autopilot.interactable = actions.AutopilotAvailable;
            hatchLabel.text = actions.HatchLabel;
            hatch.interactable = actions.HatchActionAvailable;
            resetSimulation.interactable = actions.CarAvailable;
        }

        void SetStatus(string message)
        {
            settingsStatus.text = message;
            menu.sizeDelta = new Vector2(menu.sizeDelta.x, menuHeight + (message.Length > 0 ? 58 : 0));
        }

        void ToggleAutopilot()
        {
            SetStatus(actions.ToggleAutopilot() ? "" : VRDrivingActions.AutopilotUnavailableMessage);
            RefreshActions();
        }

        void ToggleHatch()
        {
            actions.ToggleHatch();
            RefreshActions();
        }

        void ResetSimulation()
        {
            Close();
            VRDrivingActions.ResetSimulation();
        }

        void OpenExitConfirmation() => Show(exitConfirmation, cancelExit);

        void ExitDriving()
        {
            Close();
            VRDrivingActions.ExitDriving();
        }

        void OpenGuide() => Show(guide.Root, guide.Back);
        void OpenLapTimes()
        {
            lapTimes.Open();
            Show(lapTimes.Root, lapTimes.Back);
        }

        void Show(RectTransform current, Button selected)
        {
            HidePages();
            Fit(current, ((RectTransform)overlay.transform).rect);
            current.gameObject.SetActive(true);
            Select(selected);
        }

        void OpenSettings()
        {
            if (inputSettings.OpenInputSetup())
                HidePages();
        }

        void Close()
        {
            HidePages();
            Select(launcher);
        }

        void HidePages()
        {
            var system = EventSystem.current;
            if (system != null && system.currentSelectedGameObject != null)
            {
                var selection = system.currentSelectedGameObject.transform;
                if ((menu && selection.IsChildOf(menu)) || (exitConfirmation && selection.IsChildOf(exitConfirmation))
                    || (guide.Root && selection.IsChildOf(guide.Root))
                    || (LapTimesOpen && selection.IsChildOf(lapTimes.Root)))
                    system.SetSelectedGameObject(null);
            }
            if (menu && menu.gameObject.activeSelf) menu.gameObject.SetActive(false);
            if (exitConfirmation && exitConfirmation.gameObject.activeSelf) exitConfirmation.gameObject.SetActive(false);
            if (guide.Root && guide.Root.gameObject.activeSelf) guide.Root.gameObject.SetActive(false);
            if (LapTimesOpen) lapTimes.Root.gameObject.SetActive(false);
        }

        static void Select(Button button)
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(button.gameObject);
        }

        static void Center(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
        }

        static void Fit(RectTransform page, Rect bounds)
        {
            float scale = Mathf.Min(PreferredPanelScale, Mathf.Min(bounds.width * .92f / page.rect.width, bounds.height * .92f / page.rect.height));
            page.localScale = Vector3.one * scale;
        }

        public void Dispose()
        {
            audio.SetPaused(false);
            if (steeringNotice) UnityEngine.Object.Destroy(steeringNotice.gameObject);
            HidePages();
            if (settingsView != null)
            {
                if (inputSettings && inputSettings.activeDialog == settingsView.dialog) inputSettings.CloseInputSetup();
                if (inputSettings && inputSettings.desktopPresentation == settingsView.dialog) inputSettings.desktopPresentation = null;
                settingsView.Dispose();
            }
            if (launcher)
            {
                launcher.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(launcher.gameObject);
            }
            if (menu) UnityEngine.Object.Destroy(menu.gameObject);
            if (exitConfirmation) UnityEngine.Object.Destroy(exitConfirmation.gameObject);
            if (guide.Root) UnityEngine.Object.Destroy(guide.Root.gameObject);
            BindTraffic(null);
            lapTimes?.Dispose();
        }
    }
}
