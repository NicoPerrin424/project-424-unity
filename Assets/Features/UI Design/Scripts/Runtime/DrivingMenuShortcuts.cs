using System.Collections.Generic;
using Perrinn.Drive424;
using Perrinn424.AutopilotSystem;
using VehiclePhysics.UI;
using VersionCompatibility;
using VehiclePhysics;

namespace Perrinn424.UI
{
    public enum DrivingMenuShortcut { Open, Back, Autopilot, Hatch, Reset, Recenter }
    public static class DrivingMenuShortcuts
    {
        public const UnityKey OpenKey = UnityKey.M;
        public const UnityKey BackKey = UnityKey.Escape;
        public static UnityKey Key(DrivingMenuShortcut action, VRCamera headset = null)
        {
            switch (action)
            {
                case DrivingMenuShortcut.Open: return OpenKey;
                case DrivingMenuShortcut.Back: return BackKey;
                case DrivingMenuShortcut.Autopilot: return AutopilotInputController.ToggleKey;
                case DrivingMenuShortcut.Hatch: return Perrinn424CadHatch.ToggleKey;
                case DrivingMenuShortcut.Reset: return Drive424SimulationRestart.ShortcutKey;
                case DrivingMenuShortcut.Recenter: return headset ? headset.recenterKey : UnityKey.None;
                default: return UnityKey.None;
            }
        }
        public static IEnumerable<KeyValuePair<UnityKey, string>> Reservations()
        {
            yield return new KeyValuePair<UnityKey, string>(OpenKey, "Open menu");
            yield return new KeyValuePair<UnityKey, string>(BackKey, "UI cancel");
            yield return new KeyValuePair<UnityKey, string>(AutopilotInputController.ToggleKey, "Autopilot");
            yield return new KeyValuePair<UnityKey, string>(Perrinn424CadHatch.ToggleKey, "Hatch & headrest");
            yield return new KeyValuePair<UnityKey, string>(Drive424SimulationRestart.ShortcutKey, "Reset simulation");
        }
    }
}
