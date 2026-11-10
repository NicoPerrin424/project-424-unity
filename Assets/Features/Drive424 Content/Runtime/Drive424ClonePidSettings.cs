#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEngine;
using Perrinn424.AutopilotSystem;
using Path = System.IO.Path;

namespace Perrinn.Drive424.Editor
{
    // Shared, version-controlled Editor defaults; never changes the source autopilot.
    [Serializable]
    public sealed class Drive424ClonePidSettings
    {
        public const string ProjectPath = "ProjectSettings/Drive424ClonePid.json";
        public static string ProjectFilePath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ProjectPath));
        const int MaximumBytes = 8192;
        public const float MaximumValue = 1000000000f;
        public int version;
        public float kp, ki, kd, maxForceP, maxForceI, maxForceD, max;

        public static Drive424ClonePidSettings Capture(PositionCorrector corrector)
        {
            var settings = new Drive424ClonePidSettings {
                version = 1, kp = corrector.kp, ki = corrector.ki, kd = corrector.kd,
                maxForceP = corrector.maxForceP, maxForceI = corrector.PlanarIntegralLimit,
                maxForceD = corrector.maxForceD, max = corrector.max
            };
            settings.Validate();
            return settings;
        }
        void Validate()
        {
            if (version != 1) throw new InvalidDataException("Unsupported car two PID settings version.");
            foreach (float value in new[] { kp, ki, kd, maxForceP, maxForceI, maxForceD, max })
                if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > MaximumValue)
                    throw new InvalidDataException("Car two PID settings must be finite, nonnegative and at most 1e9.");
        }
        public void Apply(PositionCorrector corrector)
        {
            Validate();
            corrector.kp = kp; corrector.ki = ki; corrector.kd = kd;
            corrector.maxForceP = maxForceP; corrector.PlanarIntegralLimit = maxForceI;
            corrector.maxForceD = maxForceD; corrector.max = max;
        }
        public static Drive424ClonePidSettings Load(string path = null)
        {
            path = path ?? ProjectFilePath;
            if (!File.Exists(path)) return null;
            using (var stream = File.OpenRead(path)) {
                if (stream.Length > MaximumBytes) throw new InvalidDataException("Car two PID settings file is too large.");
                using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                    var buffer = new char[MaximumBytes + 1];
                    int count = reader.ReadBlock(buffer, 0, buffer.Length);
                    if (count > MaximumBytes) throw new InvalidDataException("Car two PID settings file is too large.");
                    var settings = JsonUtility.FromJson<Drive424ClonePidSettings>(new string(buffer, 0, count));
                    if (settings == null) throw new InvalidDataException("Missing car two PID settings.");
                    settings.Validate();
                    return settings;
                }
            }
        }
        public void Save(string path = null)
        {
            path = path ?? ProjectFilePath;
            Validate();
            string json = JsonUtility.ToJson(this, true) + "\n";
            if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new InvalidDataException("Car two PID settings file is too large.");
            string fullPath = Path.GetFullPath(path);
            string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, json, new UTF8Encoding(false));
                // Replace only after a complete write; a failed save preserves existing defaults.
                if (File.Exists(fullPath)) File.Replace(temporary, fullPath, null);
                else File.Move(temporary, fullPath);
            } finally {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        public static void ApplyProjectDefaults(PositionCorrector corrector)
        {
            try { Load()?.Apply(corrector); }
            catch (Exception exception) {
                Debug.LogWarning("Car two PID defaults could not be loaded; using the source autopilot settings. " + exception.Message);
            }
        }
    }
}
#endif
