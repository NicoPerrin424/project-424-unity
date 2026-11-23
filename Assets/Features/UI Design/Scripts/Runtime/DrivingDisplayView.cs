using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VehiclePhysics;

namespace Perrinn424.UI
{
    internal sealed class DrivingDisplayView
    {
        public const int Height = 400;
        public readonly RectTransform Root;
        public readonly Button Back;
        readonly Button[] choices = new Button[3];
        readonly Text status;
        readonly Text description;
        public bool IsOpen => Root.gameObject.activeSelf;
        public Button[] Buttons { get; }

        public DrivingDisplayView(DrivingMenuStyle style, Transform parent, UnityAction back)
        {
            Root = DrivingMenuStyle.Rect(parent, "Display settings", 0, 0, 820, Height);
            style.Fill(Root, DrivingMenuStyle.Background, true);
            style.Label(Root, "Display", 32, 24, 756, 48, 34, Color.white, FontStyle.Bold);
            string[] labels = { "Auto", "Monitor", "VR" };
            for (int i = 0; i < choices.Length; i++)
            {
                var mode = (VRDisplayMode)i;
                choices[i] = style.Button(Root, labels[i], 32 + i * 256, 100, 244, 64, () => Select(mode));
            }
            choices[2].interactable = Application.platform != RuntimePlatform.OSXPlayer;
            description = style.Label(Root, "", 32, 184, 756, 48, 23, DrivingMenuStyle.Muted);
            status = style.Label(Root, "", 32, 240, 756, 64, 23, DrivingMenuStyle.Muted);
            Back = style.Button(Root, DrivingMenu.BackLabel, 32, 324, 756, 52, back);
            Buttons = Root.GetComponentsInChildren<Button>(true);
            Root.gameObject.SetActive(false);
        }

        public void Open()
        {
            Root.gameObject.SetActive(true);
            Refresh();
        }

        void Select(VRDisplayMode mode)
        {
            VRDisplayModeSettings.Select(mode);
            Refresh();
        }

        void Refresh()
        {
            var selected = VRDisplayModeSettings.Selected;
            description.text = Application.platform == RuntimePlatform.OSXPlayer ? "VR requires Windows."
                : selected == VRDisplayMode.Auto ? "Detect a VR headset at launch."
                : selected == VRDisplayMode.Monitor ? "Use the monitor, even with a VR headset connected."
                : "Use a connected VR headset at launch.";
            status.text = VRDisplayModeSettings.NeedsRelaunch
                ? "Applies next launch. Close and relaunch Drive 424." : "";
            RefreshPresentation(null);
        }

        public void RefreshPresentation(Button hovered)
        {
            for (int i = 0; i < choices.Length; i++)
            {
                bool selected = i == (int)VRDisplayModeSettings.Selected;
                var button = choices[i];
                var colour = selected || button == hovered ? DrivingMenuStyle.Highlight : DrivingMenuStyle.ButtonColor;
                button.targetGraphic.color = colour;
                var colours = button.colors;
                colours.normalColor = button.transition == Selectable.Transition.None ? colour : Color.white;
                button.colors = colours;
            }
        }
    }
}
