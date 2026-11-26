using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VehiclePhysics.UI;

namespace Perrinn424.UI
{
    // Both presentations build these rows. A missing callback omits a
    // mode-specific or circuit-specific action and gives its space to the row.
    internal sealed class DrivingMenu
    {
        static int backFrame = -1;

        // Consume once across the dialog and presentation Update order.
        internal static bool TakeBackKey(VersionCompatibility.UnityKey key)
        {
            if (backFrame == Time.frameCount || !VersionCompatibility.UnityInput.GetKeyDown(key)) return false;
            backFrame = Time.frameCount;
            return true;
        }

        public const string Title = "Menu";
        public const string BackLabel = "Back to menu";
        public const string ExitLabel = "Exit driving";

        readonly Button autopilot, hatch, reset;
        readonly Text autopilotLabel, hatchLabel;
        public Button Resume { get; }
        public float Bottom { get; }
        public Button Connection { get; }

        public DrivingMenu(DrivingMenuStyle style, Transform parent, Rect area, float rowHeight, float rowGap,
            float columnGap, UnityAction resume, UnityAction toggleAutopilot, UnityAction toggleHatch,
            UnityAction resetSimulation, UnityAction settings, UnityAction guide, UnityAction lapTimes,
            UnityAction confirmExit, UnityAction recenter = null, UnityAction setup = null, UnityAction display = null, UnityAction session = null, UnityAction replay = null, UnityAction connect = null)
        {
            float top = area.y;
            Resume = style.Button(parent, "Back to driving", area.x, top, area.width, rowHeight, resume, true);
            top += rowHeight + rowGap;
            if (recenter != null)
            {
                style.Button(parent, "Re-center VR headset position", area.x, top, area.width, rowHeight, recenter);
                top += rowHeight + rowGap;
            }

            autopilot = style.Button(parent, "Autopilot: Off", area.x, top, area.width, rowHeight, toggleAutopilot);
            top += rowHeight + rowGap;
            float half = (area.width - columnGap) / 2;
            hatch = style.Button(parent, "Hatch & headrest off", area.x, top, half, rowHeight, toggleHatch);
            reset = style.Button(parent, "Reset simulation", area.x + half + columnGap, top, half, rowHeight, resetSimulation);
            top += rowHeight + rowGap;

            float width = lapTimes == null ? half : (area.width - 2 * columnGap) / 3;
            style.Button(parent, "Settings", area.x, top, width, rowHeight, settings);
            style.Button(parent, "Driving guide", area.x + width + columnGap, top, width, rowHeight, guide);
            if (lapTimes != null)
                style.Button(parent, "Lap times", area.x + 2 * (width + columnGap), top, width, rowHeight, lapTimes);
            top += rowHeight + rowGap;
            int options = (setup != null ? 1 : 0) + (display != null ? 1 : 0) + (session != null ? 1 : 0);
            if (options > 0)
            {
                float settingsWidth = (area.width - (options - 1) * columnGap) / options;
                float left = area.x;
                if (setup != null) {
                    style.Button(parent, "Car setup", left, top, settingsWidth, rowHeight, setup);
                    left += settingsWidth + columnGap;
                }
                if (display != null) {
                    style.Button(parent, "Display", left, top, settingsWidth, rowHeight, display);
                    left += settingsWidth + columnGap;
                }
                if (session != null) style.Button(parent, "Session", left, top, settingsWidth, rowHeight, session);
                top += rowHeight + rowGap;
            }
            if (replay != null) {
                style.Button(parent, "Replay", area.x, top, area.width, rowHeight, replay);
                top += rowHeight + rowGap;
            }
            style.Button(parent, ExitLabel, area.x, top, area.width, rowHeight, confirmExit);
            top += rowHeight;
#if UNITY_EDITOR
            if (connect != null) {
                style.Fill(DrivingMenuStyle.Rect(parent, "Editor connection rule", area.x, top + rowGap, area.width, 1), DrivingMenuStyle.Line);
                top += 2 * rowGap;
                Connection = style.Button(parent, "Connect to PERRINN", area.x, top, area.width, rowHeight, connect);
                Connection.targetGraphic.color = new Color32(25, 35, 42, 255);
                var connectionLabel = Connection.GetComponentInChildren<Text>();
                connectionLabel.fontStyle = FontStyle.Normal;
                connectionLabel.fontSize = Mathf.RoundToInt(connectionLabel.fontSize * 20f / 23f);
                connectionLabel.color = DrivingMenuStyle.Muted;
                top += rowHeight;
            }
#endif
            Bottom = top;

            autopilotLabel = autopilot.GetComponentInChildren<Text>();
            hatchLabel = hatch.GetComponentInChildren<Text>();
        }

        public void Refresh(VRDrivingActions actions)
        {
            autopilotLabel.text = actions.AutopilotLabel;
            autopilot.interactable = actions.AutopilotAvailable;
            hatchLabel.text = actions.HatchLabel;
            hatch.interactable = actions.HatchActionAvailable;
            reset.interactable = actions.CarAvailable;
        }
    }
}
