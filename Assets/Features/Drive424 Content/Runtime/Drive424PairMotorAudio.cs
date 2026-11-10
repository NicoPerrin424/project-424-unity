using UnityEngine;
using Perrinn424;

namespace Perrinn.Drive424
{
    // The paired car already simulates its own MGU channels. Only its axle sounds
    // are audible; it must never acquire a second listener or cockpit audio mix.
    public sealed class Drive424PairMotorAudio : MonoBehaviour
    {
        MGUAudioUpdater[] motors;
        Drive424PairInput input;

        public void Initialize(MGUAudioUpdater[] remoteMotors, Drive424PairInput remoteInput)
        {
            motors = remoteMotors;
            input = remoteInput;
            foreach (var motor in motors)
            {
                motor.enabled = false;
                PrepareAxle(motor.frontMGU.audioSource);
                PrepareAxle(motor.rearMGU.audioSource);
            }
        }

        static void PrepareAxle(AudioSource source)
        {
            if (source == null) return;
            source.Stop();
            source.playOnAwake = false;
            source.enabled = true;
            // Other cars are always exterior emitters, including alongside us.
            source.spatialBlend = 1;
            var cockpitFilter = source.GetComponent<AudioLowPassFilter>();
            if (cockpitFilter != null) cockpitFilter.enabled = false;
        }

        void Update() => SetFreshness(input != null && input.Fresh);

        public void SetFreshness(bool fresh)
        {
            if (motors == null) return;
            foreach (var motor in motors)
                if (motor != null && motor.enabled != fresh) motor.enabled = fresh;
        }

        void OnDisable() => SetFreshness(false);
    }
}
