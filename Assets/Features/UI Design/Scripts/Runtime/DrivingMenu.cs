using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VehiclePhysics.UI;

namespace Perrinn424.UI
{
    // One hierarchy and action contract for the desktop and cockpit presentations.
    internal sealed class DrivingMenu
    {
        static int backFrame = -1;
        internal static bool TakeBackKey(VersionCompatibility.UnityKey key)
        {
            if (backFrame == Time.frameCount || !VersionCompatibility.UnityInput.GetKeyDown(key)) return false;
            backFrame = Time.frameCount;
            return true;
        }

        public const string Title = "Menu";
        public const string BackLabel = "Back to menu";
        public const string ExitLabel = "Exit driving";
        public static readonly Color Background = new Color32(23, 33, 44, 255);
        static readonly Color Raised = new Color32(38, 52, 67, 255);
        static readonly Color SelectedColour = new Color32(52, 69, 82, 255);
        static readonly Color Muted = new Color32(170, 183, 197, 255);
        static readonly Color Error = new Color32(252, 165, 165, 255);
        readonly DrivingMenuStyle style;
        readonly Transform parent;
        readonly Rect area;
        readonly float height, gap;
        readonly GameObject home;
        readonly Text brand;
        readonly Dictionary<string, GameObject> groups = new Dictionary<string, GameObject>();
        readonly Dictionary<string, Button> entries = new Dictionary<string, Button>();
        readonly Dictionary<DrivingKeycap, DrivingMenuShortcut> shortcuts = new Dictionary<DrivingKeycap, DrivingMenuShortcut>();
        readonly Dictionary<RectTransform, Vector2> groupPositions = new Dictionary<RectTransform, Vector2>();
        float headerClearance = -1;
        readonly Dictionary<Button, Color> inks = new Dictionary<Button, Color>();
        readonly Button autopilot, hatch, reset, controls, replayButton, sessionButton, botsButton;
        static readonly string[] SessionCircuits = { "Nordschleife", "Silverstone", "Le Mans", "Goodwood" };
        readonly Text[] sessionCounts = new Text[SessionCircuits.Length];
        public bool SessionOpen => Group == "Session" && groups["Session"].activeInHierarchy;
        readonly Text autopilotLabel, hatchLabel;
        readonly DrivingMenuSwitch switchGraphic;
        bool autopilotFailed;
        public Button Resume { get; }
        public float Bottom { get; }
        public Button Connection { get; }
        public Button Selected { get; private set; }
        public string Group { get; private set; }
        public Transform Page => Group == null ? home.transform : groups[Group].transform;

        public DrivingMenu(DrivingMenuStyle style, Transform parent, Rect area, float rowHeight, float rowGap,
            float columnGap, UnityAction resume, UnityAction toggleAutopilot, UnityAction toggleHatch,
            UnityAction resetSimulation, UnityAction settings, UnityAction guide, UnityAction lapTimes,
            UnityAction confirmExit, UnityAction recenter = null, UnityAction setup = null, UnityAction display = null,
            UnityAction session = null, UnityAction replay = null, UnityAction connect = null,
            UnityAction bots = null, UnityAction races = null)
        {
            this.style = style; this.parent = parent; this.area = area; height = rowHeight; gap = rowGap;
            brand = style.Label(parent, "PERRINN 424", area.x, 22, area.width, 40, 23, Color.white, FontStyle.Bold);
            home = Root("Focused home");
            float y = 0;
            Resume = Add(home.transform, "Back to driving", ref y, resume, primary: true);
            autopilot = Add(home.transform, "Autopilot: Off", ref y, toggleAutopilot, quiet: true);
            autopilotLabel = autopilot.GetComponentInChildren<Text>();
            autopilotLabel.text = "Autopilot";
            float switchWidth = rowHeight * .75f;
            var switchRect = DrivingMenuStyle.Rect(autopilot.transform, "Autopilot switch",
                area.width - switchWidth - 14, rowHeight * .28f, switchWidth, rowHeight * .44f);
            switchGraphic = switchRect.gameObject.AddComponent<DrivingMenuSwitch>();
            switchGraphic.material = autopilot.targetGraphic.material;
            switchGraphic.raycastTarget = false;
            var autopilotCap = DrivingKeycap.Beside(style, autopilot, switchWidth + 26);
            shortcuts.Add(autopilotCap, DrivingMenuShortcut.Autopilot);
            if (recenter != null) Add(home.transform, "Recenter view", ref y, recenter, quiet: true);
            foreach (string group in new[] { "Car", "Session", "Settings" })
            {
                string name = group;
                entries.Add(name, Add(home.transform, name, ref y, () => ShowGroup(name), navigation: true));
            }
            style.Fill(DrivingMenuStyle.Rect(home.transform, "Exit rule", 0, y, area.width, 1), SelectedColour);
            y += rowGap;
            reset = Add(home.transform, "Reset simulation", ref y, resetSimulation, quiet: true);
            Add(home.transform, ExitLabel, ref y, confirmExit, quiet: true);
            float bottom = y - gap;

            y = StartGroup("Car");
            if (setup != null) Add(groups["Car"].transform, "Car setup", ref y, setup, navigation: true);
            hatch = Add(groups["Car"].transform, "Hatch & headrest off", ref y, toggleHatch);
            hatchLabel = hatch.GetComponentInChildren<Text>();
            hatchLabel.resizeTextForBestFit = true;
            hatchLabel.resizeTextMaxSize = hatchLabel.fontSize;
            hatchLabel.resizeTextMinSize = Mathf.RoundToInt(hatchLabel.fontSize * 20f / 23f);
            EndGroup("Car", ref y); bottom = Mathf.Max(bottom, y - gap);

            y = StartGroup("Session");
            if (session != null) sessionButton = Add(groups["Session"].transform, "Join session", ref y, session);
            if (lapTimes != null) Add(groups["Session"].transform, "Lap times", ref y, lapTimes, navigation: true);
            if (replay != null) replayButton = Add(groups["Session"].transform, "Enter replay mode", ref y, replay);
            if (bots != null) {
                botsButton = Add(groups["Session"].transform, "Add bots", ref y, bots, navigation: true);
                botsButton.gameObject.SetActive(false);
            }
            if (races != null) Add(groups["Session"].transform, "Race starts", ref y, races, navigation: true);
            for (int i = 0; i < SessionCircuits.Length; i++) {
                var count = style.Label(groups["Session"].transform, SessionCircuits[i] + " · —", 14, y, area.width - 28, 28, 19, Muted);
                sessionCounts[i] = count;
                groupPositions.Add(count.rectTransform, count.rectTransform.anchoredPosition);
                y += 30;
            }
            EndGroup("Session", ref y); bottom = Mathf.Max(bottom, y - gap);

            y = StartGroup("Settings");
            controls = Add(groups["Settings"].transform, "Controls & inputs", ref y, settings, navigation: true);
            if (display != null) Add(groups["Settings"].transform, "Display", ref y, display, navigation: true);
            if (recenter != null) Add(groups["Settings"].transform, "Recenter view", ref y, recenter, quiet: true);
            Add(groups["Settings"].transform, "Keyboard", ref y, guide, navigation: true);
#if UNITY_EDITOR
            if (connect != null) Connection = Add(groups["Settings"].transform, "Connect to PERRINN", ref y, connect, quiet: true);
#endif
            EndGroup("Settings", ref y); bottom = Mathf.Max(bottom, y - gap);
            Bottom = area.y + bottom;
            ((RectTransform)home.transform).sizeDelta = new Vector2(area.width, bottom);
            foreach (var shortcut in shortcuts) shortcut.Key.Set(DrivingMenuShortcuts.Key(shortcut.Value));
            ShowHome();
        }

        GameObject Root(string name) => DrivingMenuStyle.Rect(parent, name, area.x, area.y, area.width, 0).gameObject;
        float StartGroup(string name)
        {
            var root = Root(name + " choices"); groups.Add(name, root);
            style.Label(root.transform, name, 0, 24 - area.y, area.width - 204, 40, 28, Color.white);
            return 16;
        }
        void EndGroup(string name, ref float y)
        {
            var back = DrivingMenuBackButton.Create(style, groups[name].transform, () => NavigateBack(),
                right: DrivingMenuBackButton.Right - area.x, top: DrivingMenuBackButton.Top - area.y);
            inks.Add(back, Color.white);
            foreach (var button in groups[name].GetComponentsInChildren<Button>(true))
                if (button != back) groupPositions.Add((RectTransform)button.transform, ((RectTransform)button.transform).anchoredPosition);
            ((RectTransform)groups[name].transform).sizeDelta = new Vector2(area.width, y - gap);
        }
        Button Add(Transform root, string name, ref float y, UnityAction action, bool primary = false,
            bool quiet = false, bool navigation = false)
        {
            var button = style.Button(root, name, 0, y, area.width, height, null);
            y += height + gap;
            Color normal = primary ? Perrinn.Drive424.SetupMenuDefinition.Shared.Accent : quiet ? Color.clear : Raised;
            var colours = button.colors;
            colours.normalColor = normal;
            colours.highlightedColor = colours.selectedColor = primary ? Color.Lerp(normal, Color.white, .12f) : SelectedColour;
            colours.pressedColor = Color.Lerp(primary ? normal : Raised, Background, .3f);
            colours.disabledColor = quiet ? Color.clear : Raised;
            button.colors = colours;
            button.targetGraphic.color = button.transition == Selectable.Transition.None ? normal : Color.white;
            var label = button.GetComponentInChildren<Text>();
            label.fontStyle = primary ? FontStyle.Bold : FontStyle.Normal;
            label.alignment = TextAnchor.MiddleLeft;
            float density = label.fontSize / 23f;
            label.rectTransform.anchoredPosition = new Vector2(14, 0);
            label.rectTransform.sizeDelta = new Vector2((area.width - (navigation ? 52 : 28)) * density, height * density);
            DrivingMenuShortcut? shortcut = name == "Back to driving" || name == BackLabel ? DrivingMenuShortcut.Back
                : name == "Hatch & headrest off" ? DrivingMenuShortcut.Hatch : name == "Reset simulation" ? DrivingMenuShortcut.Reset
                : name == "Recenter view" ? DrivingMenuShortcut.Recenter : (DrivingMenuShortcut?)null;
            if (shortcut.HasValue) shortcuts.Add(DrivingKeycap.Beside(style, button), shortcut.Value);
            inks.Add(button, primary ? Perrinn.Drive424.SetupMenuDefinition.Shared.AccentInk : quiet ? Muted : Color.white);
            label.color = inks[button];
            if (navigation) style.Label(button.transform, "›", area.width - 36, 0, 22, height, 23, Muted, alignment: TextAnchor.MiddleCenter);
            button.onClick.AddListener(() => { Selected = button; action?.Invoke(); });
            return button;
        }

        public void FitHeader(float referenceScale)
        {
            float ratio = referenceScale / Mathf.Max(.000001f, parent.lossyScale.x);
            float extra = Mathf.Max(0, 88 * ratio - area.y - 16);
            if (Mathf.Approximately(headerClearance, extra)) return;
            headerClearance = extra;
            foreach (var control in groupPositions) control.Key.anchoredPosition = control.Value - new Vector2(0, extra);
        }
        public void ShowGroup(string name)
        {
            Group = name; home.SetActive(false); brand.gameObject.SetActive(false);
            foreach (var group in groups) group.Value.SetActive(group.Key == name);
            Selected = groups[name].GetComponentInChildren<Button>();
            Select();
        }
        public void ShowHome()
        {
            Group = null; home.SetActive(true); brand.gameObject.SetActive(true);
            foreach (var root in groups.Values) root.SetActive(false);
            Selected = Resume;
        }
        public bool NavigateBack()
        {
            if (Group == null) return false;
            var entry = entries[Group]; ShowHome(); Selected = entry; Select(); return true;
        }
        public void RestoreSelection()
        {
            if (Selected && Selected.gameObject.activeInHierarchy && EventSystem.current)
                EventSystem.current.SetSelectedGameObject(Selected.gameObject);
        }
        void Select()
        {
            if (Selected && Selected.transition != Selectable.Transition.None && EventSystem.current)
                EventSystem.current.SetSelectedGameObject(Selected.gameObject);
        }
        public void SetConnectionState(string text, bool failed)
        {
            if (!Connection) return;
            Connection.GetComponentInChildren<Text>().text = text;
            inks[Connection] = failed ? Error : Muted;
        }
        public void SetAutopilotResult(bool succeeded) { autopilotFailed = !succeeded; }
        public void SetControlsUnavailable(bool unavailable) => Feedback(controls, "Controls & inputs", unavailable);
        public void SetReplayUnavailable(bool unavailable) { if (replayButton) Feedback(replayButton, "Enter replay mode", unavailable); }
        public void SetSessionState(string label, bool enabled, bool admin, int[] counts, bool unavailable)
        {
            if (sessionButton) {
                sessionButton.GetComponentInChildren<Text>().text = label;
                sessionButton.interactable = enabled;
                inks[sessionButton] = label.Contains("unavailable") || label.Contains("failed") || label.Contains("unconfirmed") ? Error : Color.white;
            }
            if (botsButton) {
                if (!admin && Selected == botsButton) Selected = sessionButton;
                if (!admin && EventSystem.current && EventSystem.current.currentSelectedGameObject == botsButton.gameObject)
                    EventSystem.current.SetSelectedGameObject(sessionButton.gameObject);
                botsButton.gameObject.SetActive(admin);
            }
            for (int i = 0; i < sessionCounts.Length; i++) {
                sessionCounts[i].text = SessionCircuits[i] + " · " + (counts == null ? unavailable ? "unavailable" : "—"
                    : counts[i] + (counts[i] == 1 ? " car" : " cars"));
                sessionCounts[i].gameObject.name = SessionCircuits[i] + (unavailable ? " availability unavailable" : " availability");
                sessionCounts[i].color = unavailable ? Error : Muted;
            }
        }
        void Feedback(Button button, string label, bool unavailable)
        {
            button.GetComponentInChildren<Text>().text = label + (unavailable ? " unavailable" : "");
            inks[button] = unavailable ? Error : Color.white;
            button.GetComponentInChildren<Text>().color = inks[button];
        }
        public void Refresh(VRDrivingActions actions)
        {
            autopilotLabel.text = actions.AutopilotSoloOnly ? "Autopilot · solo only"
                : autopilotFailed || !actions.AutopilotAvailable ? "Autopilot unavailable" : "Autopilot";
            foreach (var shortcut in shortcuts) shortcut.Key.Set(DrivingMenuShortcuts.Key(shortcut.Value, actions.Headset));
            autopilot.interactable = actions.AutopilotAvailable;
            inks[autopilot] = actions.AutopilotSoloOnly ? Muted : autopilotFailed || !actions.AutopilotAvailable ? Error : Color.white;
            switchGraphic.On = actions.AutopilotOn;
            switchGraphic.Available = actions.AutopilotAvailable;
            switchGraphic.SetVerticesDirty();
            hatchLabel.text = actions.HatchLabel;
            hatch.interactable = actions.HatchActionAvailable;
            reset.interactable = actions.CarAvailable;
            RefreshPresentation(null);
        }
        public void RefreshPresentation(Button hovered)
        {
            foreach (var pair in inks)
            {
                var button = pair.Key;
                if (button.transition == Selectable.Transition.None)
                    button.targetGraphic.color = button == hovered ? button.colors.highlightedColor : button.colors.normalColor;
                button.GetComponentInChildren<Text>().color = button.interactable ? pair.Value : pair.Value == Error ? Error : Muted;
            }
        }
    }
}
