using System;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Perrinn.Drive424
{
    [CreateAssetMenu(fileName = "424 Car Settings", menuName = "PERRINN/Drive 424/Car Settings")]
    public sealed class Drive424CarSettings : ScriptableObject
    {
        [Min(1)] public int settingsVersion = 1;
        [Range(0, 1)] public float reverseGearLimiter = 0.06f;

        public Drive424CarSettingsData Export()
        {
            var data = new Drive424CarSettingsData { schemaVersion = 1, carId = "424", settingsVersion = settingsVersion,
                reverseGearLimiter = reverseGearLimiter };
            data.Validate();
            return data;
        }
    }

    [Serializable]
    public sealed class Drive424CarSettingsData
    {
        public int schemaVersion;
        public string carId;
        public int settingsVersion;
        public float reverseGearLimiter;

        public static Drive424CarSettingsData Parse(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 16384) throw new InvalidOperationException("Invalid car settings size.");
            var names = Regex.Matches(json, "\"([^\"]+)\"\\s*:").Cast<Match>().Select(match => match.Groups[1].Value).ToArray();
            var expected = new[] { "schemaVersion", "carId", "settingsVersion", "reverseGearLimiter" };
            if (names.Length != expected.Length || !names.OrderBy(name => name).SequenceEqual(expected.OrderBy(name => name)))
                throw new InvalidOperationException("Unsupported or duplicate car settings fields.");
            var data = JsonUtility.FromJson<Drive424CarSettingsData>(json);
            if (data == null) throw new InvalidOperationException("Invalid car settings.");
            data.Validate();
            return data;
        }

        public void Validate()
        {
            if (schemaVersion != 1 || carId != "424" || settingsVersion < 1 || settingsVersion > 1000000
                || float.IsNaN(reverseGearLimiter) || float.IsInfinity(reverseGearLimiter) || reverseGearLimiter < 0 || reverseGearLimiter > 1)
                throw new InvalidOperationException("Car settings are incompatible or outside their supported ranges.");
        }

        public void Apply(Perrinn424CarController car)
        {
            Validate();
            if (car == null) throw new ArgumentNullException(nameof(car));
            car.reverseGearLimiter = reverseGearLimiter;
        }
    }
}
