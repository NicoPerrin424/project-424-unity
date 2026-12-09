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
        readonly Canvas overlay;
        readonly RectTransform steeringNotice;
        readonly Text steeringNoticeText;
        readonly Button launcher;
        readonly RectTransform menu;
        readonly RectTransform exitConfirmation;
        readonly Button cancelExit;
        readonly DrivingMenu menuActions;
        VRDrivingActions actions;
        readonly DrivingMenuBackdrop backdrop;
        readonly DrivingKeycap launcherKey;
        readonly DrivingKeycap controlsBackKey;
        readonly System.Collections.Generic.Dictionary<RectTransform, DrivingMenuBackButton[]> backButtons =
            new System.Collections.Generic.Dictionary<RectTransform, DrivingMenuBackButton[]>();
        readonly DrivingGuideView guide;
        readonly CarSetupView carSetup;
        readonly DrivingDisplayView display;
        readonly DrivingSessionView session;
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
            launcher = style.Button(overlay.transform, DrivingMenu.Title, 0, 0, 174, 58, OpenMenu, true);
            var launcherRect = (RectTransform)launcher.transform;
            launcherRect.anchorMin = launcherRect.anchorMax = launcherRect.pivot = Vector2.one;
            launcherRect.anchoredPosition = new Vector2(-20, -24);
            launcherKey = DrivingKeycap.Beside(style, launcher);
            launcherKey.Set(DrivingMenuShortcuts.OpenKey);

            var timer = UnityEngine.Object.FindObjectOfType<LapTimer>();
            menu = DrivingMenuStyle.Rect(overlay.transform, "Desktop driving menu", 0, 0, 400, 0);
            Center(menu);
            style.Fill(menu, DrivingMenu.Background, true);
            menuActions = new DrivingMenu(style, menu, new Rect(22, 64, 356, 0), 52, 10, 12,
                Close, ToggleAutopilot, ToggleHatch, ResetSimulation, OpenSettings, OpenGuide,
                timer ? (UnityEngine.Events.UnityAction)OpenLapTimes : null, OpenExitConfirmation, setup: OpenSetup, display: OpenDisplay, session: () => session.Toggle(),
                bots: () => OpenSession(true), races: () => OpenSession(false),
#if UNITY_EDITOR
                connect: () => Drive424EditorConnection.Toggle?.Invoke(),
#endif
                replay: () => {
                    if(Drive424RecordingAccess.Current?.Valid!=true){menuActions.SetReplayUnavailable(true);return;}
                    menuActions.SetReplayUnavailable(false);
                    Close();var car=Drive424DrivingVehicle.Resolve(Camera.main) as Perrinn424CarController;Drive424ReplayRuntime.Open(car,overlay.transform);
                });
            if (timer)
            {
                lapTimes = new DrivingLapTimingView(style, launcherParent, overlay.transform, DrivingLapTiming.GetOrCreate(timer), ReturnToMenu);
                Center(lapTimes.Root);
                lapTimes.Root.gameObject.SetActive(false);
            }
            menu.sizeDelta = new Vector2(menu.sizeDelta.x, menuActions.Bottom + 22);
            menu.gameObject.SetActive(false);

            exitConfirmation = DrivingMenuStyle.Rect(overlay.transform, "Desktop exit confirmation", 0, 0, 560, 220);
            Center(exitConfirmation);
            style.Fill(exitConfirmation, DrivingMenuStyle.Background, true);
            style.Label(exitConfirmation, VRDrivingActions.ExitTitle, 24, 24, 292, 52, 30, Color.white, FontStyle.Bold);
            style.Label(exitConfirmation, VRDrivingActions.ExitMessage, 24, 69, 512, 44, 21, DrivingMenuStyle.Muted);
            cancelExit = style.Button(exitConfirmation, DrivingMenu.BackLabel, 24, 136, 248, 58, OpenMenu);
            style.Button(exitConfirmation, DrivingMenu.ExitLabel, 288, 136, 248, 58, ExitDriving);
            exitConfirmation.gameObject.SetActive(false);

            guide = new DrivingGuideView(style, overlay.transform, 0, 0, ReturnToMenu);
            Center(guide.Root);
            guide.Root.gameObject.SetActive(false);
            carSetup=new CarSetupView(style,overlay.transform,ReturnToMenu);Center(carSetup.Root);
            display = new DrivingDisplayView(style, overlay.transform, ReturnToMenu);
            Center(display.Root);
            session = new DrivingSessionView(style, overlay.transform, menuActions, ReturnToMenu);
            Center(session.Root);

            if (inputSettings.inputSetupDialog)
            {
                settingsView = new InputSetupView(inputSettings.inputSetupDialog, overlay.transform, fontDensity: PreferredPanelScale);
                inputSettings.desktopPresentation = settingsView.dialog;
            }
            DrivingMenuBackButton.Place(style, cancelExit);
            if (settingsView != null) controlsBackKey = settingsView.BackKey;
            var background = DrivingMenuStyle.Rect(overlay.transform, "Menu outside area", 0, 0, 0, 0);
            background.anchorMin = Vector2.zero; background.anchorMax = Vector2.one;
            background.offsetMin = background.offsetMax = Vector2.zero;
            style.Fill(background, Color.clear, true);
            background.SetSiblingIndex(menu.GetSiblingIndex());
            backdrop = background.gameObject.AddComponent<DrivingMenuBackdrop>();
            backdrop.Context = () => CanDismiss ? menu.gameObject.activeSelf ? menuActions.Page : ActivePage : null;
            backdrop.Bounds = () => ActivePage;
            backdrop.Close = CloseFromOutside;
            background.gameObject.SetActive(false);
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
#if UNITY_EDITOR
            if (menuActions.Connection) {
                menuActions.SetConnectionState(Drive424EditorConnection.Label, Drive424EditorConnection.Failed);
            }
#endif
            if (Drive424RecordingAccess.Current?.Valid == true) menuActions.SetReplayUnavailable(false);
            bool desktop = !VRCamera.IsVRActive();
            string notice = desktop ? Drive424SpecialTest.Notice : null;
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
            guide.Tick();
            carSetup.Tick();
            session.Tick();
            if (settingsOpen)
            {
                settingsView.Refresh();
                controlsBackKey.Set(settingsView.dialog.closeKey);
                Fit(settingsView.root, ((RectTransform)overlay.transform).rect);
            }
            launcherKey.Set(DrivingMenuShortcuts.OpenKey);
            if (!available) { backdrop.gameObject.SetActive(settingsOpen); return; }
            if (returnFromSettings) ReturnToMenu();
            backdrop.gameObject.SetActive(ActivePage != null);

            if (DrivingMenu.TakeBackKey(DrivingMenuShortcuts.BackKey)) NavigateBack();

            if (UnityInput.GetKeyDown(DrivingMenuShortcuts.OpenKey))
            {
                if (exitConfirmation.gameObject.activeSelf) OpenMenu();
                else if (menu.gameObject.activeSelf || guide.Root.gameObject.activeSelf || LapTimesOpen || carSetup.IsOpen || display.IsOpen || session.IsOpen) Close();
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
            if (carSetup.IsOpen) Fit(carSetup.Root,bounds);
            if (display.IsOpen) Fit(display.Root, bounds);
            if (session.IsOpen) Fit(session.Root, bounds);
        }

        internal void NavigateBack()
        {
            if (carSetup.IsOpen && carSetup.BackFromAssignment()) return;
            if (exitConfirmation.gameObject.activeSelf) OpenMenu();
            else if (guide.Root.gameObject.activeSelf || LapTimesOpen || carSetup.IsOpen || display.IsOpen || session.IsOpen) ReturnToMenu();
            else if (menu.gameObject.activeSelf && !menuActions.NavigateBack()) Close();
        }

        bool LapTimesOpen => lapTimes != null && lapTimes.Root && lapTimes.Root.gameObject.activeSelf;

        void OpenMenu()
        {
            if (actions == null || !actions.CarAvailable) actions = new VRDrivingActions(Camera.main);
            menuActions.ShowHome();
            ReturnToMenu();
        }

        void RefreshActions() => menuActions.Refresh(actions);

        void ReturnToMenu()
        {
            if (actions == null || !actions.CarAvailable) actions = new VRDrivingActions(Camera.main);
            RefreshActions();
            menuActions.SetControlsUnavailable(inputSettings.saveError != null);
            Show(menu, menuActions.Selected);
        }

        RectTransform ActivePage => inputSettings.isSetupOpen && settingsView != null ? settingsView.root
            : menu.gameObject.activeSelf ? menu : exitConfirmation.gameObject.activeSelf ? exitConfirmation
            : guide.Root.gameObject.activeSelf ? guide.Root : LapTimesOpen ? lapTimes.Root
            : carSetup.IsOpen ? carSetup.Root : display.IsOpen ? display.Root : session.IsOpen ? session.Root : null;
        bool CanDismiss => (!carSetup.IsOpen || carSetup.CanDismiss) && !(inputSettings.isSetupOpen &&
            (settingsView.dialog.wheelDetectDialog.gameObject.activeSelf || settingsView.dialog.pedalDetectDialog.gameObject.activeSelf
             || settingsView.dialog.buttonDetectDialog.gameObject.activeSelf));
        void CloseFromOutside()
        {
            if (!CanDismiss) return;
            if (inputSettings.isSetupOpen)
            {
                inputSettings.CloseInputSetup(); settingsWereOpen = false;
                if (inputSettings.saveError != null) { ReturnToMenu(); return; }
            }
            Close();
        }

        void ToggleAutopilot()
        {
            menuActions.SetAutopilotResult(actions.ToggleAutopilot());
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

        void OpenSession(bool bots)
        {
            Show(session.Root, null);
            if (bots) session.OpenBots(); else session.OpenRaces();
        }
        void OpenDisplay() { display.Open(); Show(display.Root, display.Back); }
        void OpenSetup(){carSetup.Open();Show(carSetup.Root,carSetup.Back);}
        void OpenGuide() { guide.Refresh(); Show(guide.Root, guide.Back); }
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
            if (backdrop) backdrop.gameObject.SetActive(true);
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
            backdrop.gameObject.SetActive(false);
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
                    || (carSetup.Root && selection.IsChildOf(carSetup.Root))
                    || (display.Root && selection.IsChildOf(display.Root))
                    || (session.Root && selection.IsChildOf(session.Root))
                    || (LapTimesOpen && selection.IsChildOf(lapTimes.Root)))
                    system.SetSelectedGameObject(null);
            }
            if (menu && menu.gameObject.activeSelf) menu.gameObject.SetActive(false);
            if (exitConfirmation && exitConfirmation.gameObject.activeSelf) exitConfirmation.gameObject.SetActive(false);
            if (guide.Root && guide.Root.gameObject.activeSelf) guide.Root.gameObject.SetActive(false);
            if (LapTimesOpen) lapTimes.Root.gameObject.SetActive(false);
            if (carSetup.IsOpen) carSetup.Root.gameObject.SetActive(false);
            if (display.IsOpen) display.Root.gameObject.SetActive(false);
            session.Close();
        }

        static void Select(Button button)
        {
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(button ? button.gameObject : null);
        }

        static void Center(RectTransform rect)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
        }

        void Fit(RectTransform page, Rect bounds)
        {
            float maximumScale = page == guide.Root ? 1f : PreferredPanelScale;
            float scale = Mathf.Min(maximumScale, bounds.width * .92f / page.rect.width, bounds.height * .92f / page.rect.height);
            page.localScale = Vector3.one * scale;
            if (page == menu) menuActions.FitHeader(overlay.transform.lossyScale.x);
            if (!backButtons.TryGetValue(page, out var buttons))
                backButtons[page] = buttons = page.GetComponentsInChildren<DrivingMenuBackButton>(true);
            float width = Mathf.Clamp(bounds.width * .92f - 160, 128, DrivingMenuBackButton.Width);
            foreach (var button in buttons) button.Fit(overlay.transform.lossyScale.x, width);
        }

        public void Dispose()
        {
            if (backdrop) UnityEngine.Object.Destroy(backdrop.gameObject);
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
            if (carSetup.Root) UnityEngine.Object.Destroy(carSetup.Root.gameObject);
            if (display.Root) UnityEngine.Object.Destroy(display.Root.gameObject);
            if (session.Root) UnityEngine.Object.Destroy(session.Root.gameObject);
            BindTraffic(null);
            lapTimes?.Dispose();
        }
    }
}
