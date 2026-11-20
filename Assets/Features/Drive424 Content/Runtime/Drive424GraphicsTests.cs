using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    public enum Drive424GraphicsOption { AntiAliasing, Shadows, ShadowResolution, ShadowDistance, ShadowCascades }

    // Only the five experimental values are captured/restored; the quality tier is never switched.
    public sealed class Drive424GraphicsSettings : IDisposable
    {
        readonly int antiAliasing = QualitySettings.antiAliasing;
        readonly ShadowQuality shadows = QualitySettings.shadows;
        readonly ShadowResolution resolution = QualitySettings.shadowResolution;
        readonly float distance = QualitySettings.shadowDistance;
        readonly int cascades = QualitySettings.shadowCascades;
        static readonly float[][] Values = {
            new float[] { 0, 2, 4, 8 }, new float[] { 0, 1, 2 }, new float[] { 0, 1, 2, 3 },
            new float[] { 50, 100, 150, 200, 400 }, new float[] { 1, 2, 4 }
        };

        public float Default(Drive424GraphicsOption option)
        {
            switch (option) {
                case Drive424GraphicsOption.AntiAliasing: return antiAliasing;
                case Drive424GraphicsOption.Shadows: return (int)shadows;
                case Drive424GraphicsOption.ShadowResolution: return (int)resolution;
                case Drive424GraphicsOption.ShadowDistance: return distance;
                case Drive424GraphicsOption.ShadowCascades: return cascades;
                default: throw new ArgumentOutOfRangeException(nameof(option));
            }
        }

        public static float Current(Drive424GraphicsOption option)
        {
            switch (option) {
                case Drive424GraphicsOption.AntiAliasing: return QualitySettings.antiAliasing;
                case Drive424GraphicsOption.Shadows: return (int)QualitySettings.shadows;
                case Drive424GraphicsOption.ShadowResolution: return (int)QualitySettings.shadowResolution;
                case Drive424GraphicsOption.ShadowDistance: return QualitySettings.shadowDistance;
                case Drive424GraphicsOption.ShadowCascades: return QualitySettings.shadowCascades;
                default: throw new ArgumentOutOfRangeException(nameof(option));
            }
        }

        public bool Changed {
            get {
                for (int i = 0; i < Values.Length; i++)
                    if (!Mathf.Approximately(Current((Drive424GraphicsOption)i), Default((Drive424GraphicsOption)i))) return true;
                return false;
            }
        }

        public bool CanAdjust(Drive424GraphicsOption option, int direction)
            => !Mathf.Approximately(Current(option), Next(option, direction));

        float Next(Drive424GraphicsOption option, int direction)
        {
            float current = Current(option), next = current;
            float[] candidates = Values[(int)option];
            // Include the exact launch value, even if a future release uses a different default.
            foreach (float candidate in candidates) Consider(candidate);
            Consider(Default(option));
            return next;

            void Consider(float value)
            {
                if (direction < 0 && value < current && (next == current || value > next)) next = value;
                if (direction > 0 && value > current && (next == current || value < next)) next = value;
            }
        }

        public void Adjust(Drive424GraphicsOption option, int direction) => Set(option, Next(option, direction));

        static void Set(Drive424GraphicsOption option, float value)
        {
            if (Mathf.Approximately(Current(option), value)) return;
            switch (option) {
                case Drive424GraphicsOption.AntiAliasing: QualitySettings.antiAliasing = (int)value; break;
                case Drive424GraphicsOption.Shadows: QualitySettings.shadows = (ShadowQuality)(int)value; break;
                case Drive424GraphicsOption.ShadowResolution: QualitySettings.shadowResolution = (ShadowResolution)(int)value; break;
                case Drive424GraphicsOption.ShadowDistance: QualitySettings.shadowDistance = value; break;
                case Drive424GraphicsOption.ShadowCascades: QualitySettings.shadowCascades = (int)value; break;
            }
        }

        public void Lighter()
        {
            // Never make an already lighter launch configuration more expensive.
            Set(Drive424GraphicsOption.AntiAliasing, Mathf.Min(antiAliasing, 2));
            Set(Drive424GraphicsOption.Shadows, Mathf.Min((int)shadows, (int)ShadowQuality.HardOnly));
            Set(Drive424GraphicsOption.ShadowResolution, Mathf.Min((int)resolution, (int)ShadowResolution.High));
            Set(Drive424GraphicsOption.ShadowDistance, Mathf.Min(distance, 100));
            Set(Drive424GraphicsOption.ShadowCascades, Mathf.Min(cascades, 2));
        }

        public void Restore()
        {
            for (int i = 0; i < Values.Length; i++) {
                var option = (Drive424GraphicsOption)i;
                Set(option, Default(option));
            }
        }

        public void Dispose() => Restore();
    }

    // Owned by the existing live runtime, shared by monitor/VR menus, never saved to disk.
    public sealed class Drive424GraphicsTests : MonoBehaviour
    {
        Drive424LiveRuntime runtime;
        public Drive424GraphicsSettings Settings { get; private set; }
        internal bool Allowed => Access != null && Access.Admin && Access.Fresh && !Access.Busy;
        internal Drive424ReplayControl Access => runtime && runtime.Running ? runtime.Connection.Replay : null;

        internal static Drive424GraphicsTests Find()
        {
            var owner = FindObjectOfType<Drive424LiveRuntime>();
            if (!owner || !owner.Running) return null;
            return owner.GetComponent<Drive424GraphicsTests>() ?? owner.gameObject.AddComponent<Drive424GraphicsTests>();
        }

        void Awake()
        {
            runtime = GetComponent<Drive424LiveRuntime>();
            Settings = new Drive424GraphicsSettings();
        }

        internal void Adjust(Drive424GraphicsOption option, int direction)
        {
            if (Allowed) Settings.Adjust(option, direction);
        }
        internal void Lighter() { if (Allowed) Settings.Lighter(); }
        internal void Restore() => Settings?.Restore();
        void Update() { if (!runtime || !runtime.Running || Access == null || (Access.Fresh && !Access.Admin)) Restore(); }
        void OnDisable() => Restore();
    }
}
