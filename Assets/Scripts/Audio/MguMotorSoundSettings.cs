using UnityEngine;

namespace Perrinn424
{
    public sealed class MguMotorSoundSettings : ScriptableObject
    {
        public const string ResourceName = "Drive424/MotorSoundSettings";
        public const float DefaultPitch = .85f;
        public const float DefaultGearTexture = .2f;
        public const float MinPitch = .5f;
        public const float MaxPitch = 1.25f;

        [Range(MinPitch, MaxPitch)] public float pitchMultiplier = DefaultPitch;
        [Range(0, 1)] public float gearTexture = DefaultGearTexture;
        public MguSoundDynamics dynamics = MguSoundDynamics.Default;

        public static MguMotorSoundSettings LoadProject() => Resources.Load<MguMotorSoundSettings>(ResourceName);

        public static float ClampPitch(float value) => float.IsNaN(value) || float.IsInfinity(value)
            ? DefaultPitch : Mathf.Clamp(value, MinPitch, MaxPitch);

        public static float ClampGearTexture(float value) => float.IsNaN(value) || float.IsInfinity(value)
            ? DefaultGearTexture : Mathf.Clamp01(value);

        void OnValidate()
        {
            pitchMultiplier = ClampPitch(pitchMultiplier);
            gearTexture = ClampGearTexture(gearTexture);
            dynamics = dynamics.Normalized;
        }
    }
}
