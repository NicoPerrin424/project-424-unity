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
        float[] tireVolumes;
        float tireGain = 1;
        bool audioFresh;
        bool BotBlending => input != null && input.Client != null
            && input.Client.Latest.replayBot && input.Client.Latest.botBlending;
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
            tireVolumes = Array.ConvertAll(tires, tire => tire.skidMaxVolume);
            foreach (var tire in remoteTires) tire.enabled = false;
            input = remoteInput;
            foreach (var motor in motors)
            {
                motor.enabled = false;
                PrepareAxle(motor.frontMGU.audioSource);
                PrepareAxle(motor.rearMGU.audioSource);
                // A replay seek may clone the owner's audio hierarchy while slow motion
                // has deactivated it. This independent gate owns the clone's audio state.
                motor.gameObject.SetActive(true);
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

        void Update()
        {
            SetFreshness(input != null && input.Fresh);
            AdvanceTireFade(Time.unscaledDeltaTime);
        }

        public void AdvanceTireFade(float elapsed)
        {
            if (!audioFresh) return;
            bool blending = BotBlending;
            tireGain = Mathf.MoveTowards(tireGain, blending ? 0 : 1,
                Mathf.Max(0, elapsed) / (blending ? .3f : 1f));
            ApplyTireGain();
        }

        void ApplyTireGain()
        {
            for (int i = 0; i < tires.Length; i++)
                if (tires[i] != null) tires[i].skidMaxVolume = tireVolumes[i] * tireGain;
        }

        public void SetFreshness(bool fresh)
        {
            // Match solo driving: simulation sound is available only at normal speed.
            // The replay Play/Pause controls also change Time.timeScale directly.
            fresh &= input != null && input.PhysicsActive && Time.timeScale == 1;
            if (motors == null) return;
            // A new/recreated blending bot starts silent, avoiding a one-frame squeal.
            if (fresh && !audioFresh) tireGain = BotBlending ? 0 : 1;
            audioFresh = fresh;
            ApplyTireGain();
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
