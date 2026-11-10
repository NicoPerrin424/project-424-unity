using System;

namespace Perrinn424
{
    [Serializable]
    public struct MguSoundDynamics
    {
        public float powerVolume;
        public float regenVolume;
        public float torqueResponse;

        public static MguSoundDynamics Default => new MguSoundDynamics {
            powerVolume = 1, regenVolume = 1, torqueResponse = 1
        };

        public MguSoundDynamics Normalized => new MguSoundDynamics {
            powerVolume = Clamp(powerVolume, 0, 2),
            regenVolume = Clamp(regenVolume, 0, 2),
            torqueResponse = Clamp(torqueResponse, .25f, 2)
        };

        public float VolumeFor(float rpm, float torque) => (double)rpm * torque < 0
            ? Normalized.regenVolume : Normalized.powerVolume;

        public float Shape(float load) => (float)Math.Pow(Math.Max(0, Math.Min(1, load)), Normalized.torqueResponse);

        static float Clamp(float value, float min, float max) => float.IsNaN(value) || float.IsInfinity(value)
            ? 1 : Math.Max(min, Math.Min(max, value));
    }
}
