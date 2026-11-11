using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Perrinn424.UI
{
    internal sealed class DrivingGuideView
    {
        public const int Width = 820;
        public const int Height = 660;
        public readonly RectTransform Root;
        public readonly Button Back;

        static readonly (string Key, string Action)[] Driving = {
            ("M", "Toggle the desktop menu"),
            ("I", "Configure controls"),
            ("Q", "Toggle autopilot"),
            ("C", "Change camera"),
            ("T", "Cycle desktop telemetry"),
            ("Shift + ↑/↓", "Adjust time scale"),
            ("Backspace", "Restart simulation")
        };

        static readonly (string Key, string Action)[] Cockpit = {
            ("E", "Toggle steering wheel"),
            ("+ / −", "Adjust field of view"),
            ("6 / 7", "Adjust view height"),
            ("8 / 9", "Adjust view angle"),
            ("4 / 5", "Minidashboard height"),
            ("K", "Toggle hatch & headrest"),
            ("H", "Recenter the VR headset")
        };

        public DrivingGuideView(DrivingMenuStyle style, Transform parent, float x, float y, UnityAction back)
        {
            Root = DrivingMenuStyle.Rect(parent, "Driving guide", x, y, Width, Height);
            style.Fill(Root, DrivingMenuStyle.Background, true);
            style.Fill(DrivingMenuStyle.Rect(Root, "Header rule", 32, 82, 756, 2), DrivingMenuStyle.Line);
            style.Label(Root, "Driving guide", 32, 19, 570, 48, 34, Color.white, FontStyle.Bold);
            Back = style.Button(Root, "Back to menu", 606, 22, 182, 46, back);

            style.Label(Root, "Getting started", 32, 98, 756, 32, 23, DrivingMenuStyle.Accent, FontStyle.Bold);
            style.Label(Root, "Assign your controls in Settings, then press Gear Up to engage D.",
                32, 134, 756, 34, 23, Color.white);
            style.Label(Root, "In VR, point and pull the trigger or use a mouse to select menu items.",
                32, 171, 756, 34, 22, DrivingMenuStyle.Muted);
            style.Fill(DrivingMenuStyle.Rect(Root, "Section rule", 32, 225, 756, 2), DrivingMenuStyle.Line);

            style.Label(Root, "Keyboard shortcuts", 32, 244, 756, 36, 26, Color.white, FontStyle.Bold);
            AddColumn(style, "Driving", Driving, 32);
            AddColumn(style, "Cockpit", Cockpit, 424);
            style.Label(Root, $"Hatch and headrest removal is available below {Perrinn424CadHatch.RemovalSpeedLimitKph:0.#} km/h.",
                32, 623, 756, 23, 18, DrivingMenuStyle.Muted);
        }

        void AddColumn(DrivingMenuStyle style, string title, (string Key, string Action)[] shortcuts, int left)
        {
            style.Label(Root, title, left, 286, 364, 30, 22, DrivingMenuStyle.Accent, FontStyle.Bold);
            for (int i = 0; i < shortcuts.Length; i++)
            {
                int top = 328 + i * 42;
                var (key, action) = shortcuts[i];
                var cap = DrivingMenuStyle.Rect(Root, "Key " + key, left, top, 116, 34);
                style.Fill(cap, DrivingMenuStyle.ButtonColor);
                style.Label(cap, key, 4, 0, 108, 34, 18, Color.white, FontStyle.Bold, TextAnchor.MiddleCenter);
                style.Label(Root, action, left + 128, top, 236, 34, 19, Color.white);
            }
        }
    }
}
