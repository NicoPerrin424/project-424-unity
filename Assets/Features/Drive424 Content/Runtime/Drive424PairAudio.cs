using System;
using UnityEngine;
using VehiclePhysics;
using Perrinn424;

namespace Perrinn.Drive424
{
    // Use the paired car’s simulated motor and wheel states for exterior audio.
    public sealed class Drive424PairAudio : MonoBehaviour
    {
        MGUAudioUpdater[] motors;
        VPTireAudio[] tires;
        Drive424PairInput input;
#if UNITY_EDITOR
        bool editorMotorMuted;
        public void SetEditorMotorMuted(bool muted)
        {
            if (editorMotorMuted == muted) return;
            editorMotorMuted = muted; SetFreshness(input != null && input.Fresh);
        }
#endif

        public void Initialize(MGUAudioUpdater[] remoteMotors, VPTireAudio[] remoteTires, Drive424PairInput remoteInput)
        {
            motors = remoteMotors;
            // VPTireAudio creates its own 3D wheel emitters with the authored distance rolloff.
            tires = Array.FindAll(remoteTires, tire => tire.enabled && tire.tireSkidAudioClip != null);
            foreach (var tire in remoteTires) tire.enabled = false;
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
            fresh &= input != null && input.PhysicsActive;
            if (motors == null) return;
            bool motorFresh = fresh;
#if UNITY_EDITOR
            motorFresh &= !editorMotorMuted;
#endif
            foreach (var motor in motors)
                if (motor != null && motor.enabled != motorFresh) motor.enabled = motorFresh;
            foreach (var tire in tires)
                if (tire != null && tire.enabled != fresh) tire.enabled = fresh;
        }

        void OnDisable() => SetFreshness(false);
    }
}
