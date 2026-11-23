using UnityEngine;

namespace VehiclePhysics
{
    public enum VRDisplayMode { Auto, Monitor, VR }

    // Local presentation preference only. Freeze it before scene Awake methods;
    // saving a menu choice must never start or stop XR during a drive.
    public static class VRDisplayModeSettings
    {
        const string PreferenceKey = "Drive424.DisplayMode";
        public static VRDisplayMode LaunchMode { get; private set; }
        public static bool AllowsVR => LaunchMode != VRDisplayMode.Monitor;
        public static bool NeedsRelaunch => Selected != LaunchMode;
        public static VRDisplayMode Selected
        {
            get
            {
                int value = PlayerPrefs.GetInt(PreferenceKey, 0);
                return value >= 0 && value <= 2 ? (VRDisplayMode)value : VRDisplayMode.Auto;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BeginLaunch() => LaunchMode = Selected;

        public static void Select(VRDisplayMode mode)
        {
            if (mode < VRDisplayMode.Auto || mode > VRDisplayMode.VR)
                throw new System.ArgumentOutOfRangeException(nameof(mode));
            PlayerPrefs.SetInt(PreferenceKey, (int)mode);
            PlayerPrefs.Save();
        }
    }
}
