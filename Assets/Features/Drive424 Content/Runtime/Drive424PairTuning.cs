using System;
using System.IO;
using Path = System.IO.Path;
using UnityEngine;
using Perrinn424.AutopilotSystem;

namespace Perrinn.Drive424
{
    // Read-only snapshot of the experiment's saved defaults; never writes its settings.
    public static class Drive424PairTuning
    {
        [Serializable] sealed class Settings { public int version; public float kp, ki, kd, maxForceP, maxForceI, maxForceD, max; }
        public static void Apply(PositionCorrector target)
        {
#if UNITY_EDITOR
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "../ProjectSettings/Drive424ClonePid.json"));
#else
            string path = Path.Combine(Application.streamingAssetsPath, "Drive424PairPid.json");
#endif
            if (!File.Exists(path)) return;
            try {
                if (new FileInfo(path).Length > 8192) throw new InvalidDataException();
                var data = JsonUtility.FromJson<Settings>(File.ReadAllText(path));
                if (data == null || data.version != 1) throw new InvalidDataException();
                foreach (float value in new[] { data.kp, data.ki, data.kd, data.maxForceP, data.maxForceI, data.maxForceD, data.max })
                    if (float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > 1e9f) throw new InvalidDataException();
                target.kp = data.kp; target.ki = data.ki; target.kd = data.kd; target.maxForceP = data.maxForceP;
                target.PlanarIntegralLimit = data.maxForceI; target.maxForceD = data.maxForceD; target.max = data.max;
            } catch { Debug.LogWarning("Paired-car tuning unavailable; using the car's authored correction settings."); }
        }
    }
}
