using UnityEngine;
using VehiclePhysics;
using EdyCommonTools;
using System;


namespace Perrinn424
{
    public class MGUAudioUpdater : VehicleBehaviour
    {
        [Serializable]
        public class MGUSettings
        {
            public AudioSource audioSource;
            public float basePitch = 0.0f;
            public float baseVolume = 1.0f;
            public float trqGain = 0.003f;
            public float rpmGain = 0.001f;
            [Min(1)] public float fullLoadTorque = 400;
            [NonSerialized] public AudioSource generatedSource;
            public AudioSource playbackSource => generatedSource != null ? generatedSource : audioSource;
            [NonSerialized] public MguMotorVoice voice;
            [NonSerialized] public AudioLowPassFilter postFilter;
            [NonSerialized] public AudioLowPassFilter originalFilter;
            [NonSerialized] public MguMotorSound motorSound;
            [NonSerialized] public AudioClip runtimeClip;
            [NonSerialized] public AudioClip originalClip;
            [NonSerialized] public bool originalLoop;
            [NonSerialized] public float originalPitch, originalVolume;
            [NonSerialized] public AnimationCurve originalRolloff, originalSpatialBlend;

            // Runtime

            [NonSerialized] public float rpm;
            [NonSerialized] public float mechanical;
        }

        // 2026 is the project default. The Editor tuning tool can audition 2025
        // on runtime instances; that comparison choice must never be serialized.
        [NonSerialized] public bool useReferenceMotorSound = true;
        [Min(.01f), Tooltip("Audio-only axle-to-sound RPM scale. Current physics channels are effective axle RPM, not the historical rotor-RPM recording.")]
        public float referenceRpmScale = 10;
        [Range(.5f, 1.25f), Tooltip("Tonal pitch relative to the corrected audition. Changes pitch without changing torque normalization or the texture blend.")]
        public float referencePitchMultiplier = .85f;
        [Range(0, 1)] public float referenceVolume = 0.65f;
        [Range(0, 1), Tooltip("Original gear-whine level beneath the revised motor, relative to the old sound.")]
        public float referenceGearTexture = MguMotorSoundSettings.DefaultGearTexture;
        public MguSoundDynamics volumeResponse = MguSoundDynamics.Default;
#if UNITY_EDITOR
        public static event Action<MGUAudioUpdater> EditorEnabled;
#endif

        public MGUSettings frontMGU = new MGUSettings();
        public MGUSettings rearMGU = new MGUSettings();


        public override void OnEnableVehicle()
        {
            useReferenceMotorSound = true;
            var settings = MguMotorSoundSettings.LoadProject();
            if (settings != null)
            {
                referencePitchMultiplier = MguMotorSoundSettings.ClampPitch(settings.pitchMultiplier);
                referenceGearTexture = MguMotorSoundSettings.ClampGearTexture(settings.gearTexture);
                volumeResponse = settings.dynamics.Normalized;
            }
#if UNITY_EDITOR
            EditorEnabled?.Invoke(this);
#endif
        }

        public override void UpdateAfterFixedUpdate ()
        {
            if (vehicle.paused) return;

            // Gather updated data from the vehicle

            int[] custom = vehicle.data.Get(Channel.Custom);
            frontMGU.rpm = custom[Perrinn424Data.FrontMguBase + Perrinn424Data.Rpm] / 1000.0f;
            frontMGU.mechanical = custom[Perrinn424Data.FrontMguBase + Perrinn424Data.MguTorque] / 1000.0f;
            rearMGU.rpm = custom[Perrinn424Data.RearMguBase + Perrinn424Data.Rpm] / 1000.0f;
            rearMGU.mechanical = custom[Perrinn424Data.RearMguBase + Perrinn424Data.MguTorque] / 1000.0f;

            // Update the MGU audios

            UpdateMguAudio(frontMGU);
            UpdateMguAudio(rearMGU);
        }


        public override void OnDisableVehicle ()
        {
            ReleaseMotorSound(frontMGU);
            ReleaseMotorSound(rearMGU);
        }


        public override void OnEnterPause ()
        {
            StopMguAudio(frontMGU);
            StopMguAudio(rearMGU);
        }


        void UpdateMguAudio (MGUSettings mgu)
        {
            if (mgu.audioSource == null) return;

            if (useReferenceMotorSound)
            {
                UpdateMotorSound(mgu);
                return;
            }
            if (mgu.runtimeClip != null) ReleaseMotorSound(mgu);

            UpdateLegacyAudio(mgu, 1, MguSoundDynamics.Default);
        }

        // Shared with the lightweight graphics car so the recorded gear layer keeps the same mix.
        public static void UpdateLegacyAudio(MGUSettings mgu, float blend, MguSoundDynamics dynamics)
        {
            float gain = dynamics.VolumeFor(mgu.rpm, mgu.mechanical);
            if (blend <= 0 || gain <= 0) { mgu.audioSource.Stop(); return; }
            mgu.audioSource.pitch = mgu.basePitch + Mathf.Abs(mgu.rpm) * mgu.rpmGain;
            // Apply Unity's legacy 0–1 clamp before the blend, otherwise high torque
            // could turn a small texture percentage into full-volume old sound.
            float baseline = Mathf.Clamp01(mgu.baseVolume);
            float legacy = Mathf.Clamp01(mgu.baseVolume + Mathf.Abs(mgu.mechanical) * mgu.trqGain);
            float load = Mathf.InverseLerp(baseline, 1, legacy);
            mgu.audioSource.volume = Mathf.Lerp(baseline, 1, dynamics.Shape(load)) * blend * gain;

            // Moving the AudioListener around a source with zero or nearly-zero pitch causes artifacts.
            // The audio source is muted in such chase to prevent that

            float absPitch = MathUtility.FastAbs(mgu.audioSource.pitch);
            if (absPitch < 0.05f)
            {
                mgu.audioSource.volume *= absPitch / 0.05f;
            }

            // Ensure it's playing

    		if (!mgu.audioSource.isPlaying)
                mgu.audioSource.Play();
        }


        void UpdateMotorSound(MGUSettings mgu)
        {
            AudioSource source = mgu.audioSource;
            if (mgu.runtimeClip == null)
            {
                mgu.originalClip = source.clip;
                mgu.originalLoop = source.loop;
                mgu.originalPitch = source.pitch;
                mgu.originalVolume = source.volume;
                mgu.originalRolloff = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                mgu.originalSpatialBlend = source.GetCustomCurve(AudioSourceCurveType.SpatialBlend);
                SetMotorDistanceCurves(source);
                mgu.originalFilter = source.GetComponent<AudioLowPassFilter>();
                int sampleRate = AudioSettings.outputSampleRate;
                if (sampleRate < 8000) sampleRate = 48000;
                mgu.motorSound = new MguMotorSound(sampleRate, mgu == frontMGU ? 424u : 425u);
                mgu.motorSound.SetDynamics(volumeResponse);
                mgu.motorSound.SetOperatingPoint(mgu.rpm, mgu.mechanical, mgu.fullLoadTorque, referenceRpmScale, referencePitchMultiplier);
                // A unity-valued carrier transports native spatial gain through the DSP
                // generator. Zero input must stay zero, including at distance or mute.
                mgu.runtimeClip = AudioClip.Create("424 motor reference audition", 1024,
                    1, sampleRate, false);
                var carrier = new float[1024];
                for (int i = 0; i < carrier.Length; i++) carrier[i] = 1;
                mgu.runtimeClip.SetData(carrier, 0);
                var host = new GameObject("424 motor DSP voice");
                host.hideFlags = HideFlags.DontSave;
                host.transform.SetParent(source.transform, false);
                mgu.generatedSource = host.AddComponent<AudioSource>();
                CopySpatialSettings(source, mgu.generatedSource);
                mgu.voice = host.AddComponent<MguMotorVoice>();
                mgu.voice.sound = mgu.motorSound;
                // Explicit effect order: generator, then the cockpit low-pass filter.
                mgu.postFilter = host.AddComponent<AudioLowPassFilter>();
                source.Stop();
                mgu.generatedSource.clip = mgu.runtimeClip;
                mgu.generatedSource.loop = true;
            }
            mgu.motorSound.SetDynamics(volumeResponse);
            mgu.motorSound.SetOperatingPoint(mgu.rpm, mgu.mechanical, mgu.fullLoadTorque, referenceRpmScale, referencePitchMultiplier);
            if (!mgu.voice.isActiveAndEnabled) { mgu.generatedSource.Stop(); return; }
            // Do not assign spatialBlend here: its setter replaces the copied
            // distance-dependent SpatialBlend curve with a constant, leaving a
            // non-attenuating 2D motor tone outside the cockpit.
            mgu.generatedSource.mute = source.mute;
            mgu.generatedSource.pitch = 1;
            mgu.voice.gain = Mathf.Clamp01(referenceVolume);
            mgu.postFilter.enabled = mgu.originalFilter != null && mgu.originalFilter.enabled && !source.bypassEffects;
            if (mgu.originalFilter != null)
            {
                mgu.postFilter.cutoffFrequency = mgu.originalFilter.cutoffFrequency;
                mgu.postFilter.lowpassResonanceQ = mgu.originalFilter.lowpassResonanceQ;
            }
            mgu.generatedSource.volume = 1;
            if (!mgu.generatedSource.isPlaying) mgu.generatedSource.Play();
            UpdateLegacyAudio(mgu, MguMotorSoundSettings.ClampGearTexture(referenceGearTexture), volumeResponse);
        }

        // Keep the authored near-car mix, but remove the distant 2D component
        // and the custom rolloff's permanent floor. Applied to both 2026 layers.
        static void SetMotorDistanceCurves(AudioSource source)
        {
            var blend = source.GetCustomCurve(AudioSourceCurveType.SpatialBlend);
            var keys = blend.keys;
            if (keys.Length == 0) keys = new[] { new Keyframe(0, 1) };
            var last = keys[keys.Length - 1];
            last.value = 1; last.inTangent = last.outTangent = 0;
            keys[keys.Length - 1] = last;
            blend.keys = keys;
            source.SetCustomCurve(AudioSourceCurveType.SpatialBlend, blend);
            if (source.rolloffMode == AudioRolloffMode.Custom)
            {
                var rolloff = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                var fading = new System.Collections.Generic.List<Keyframe>();
                foreach (var key in rolloff.keys)
                    if (key.time < 1) fading.Add(key);
                fading.Add(new Keyframe(1, 0, 0, 0));
                rolloff.keys = fading.ToArray();
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff);
            }
        }

        static void CopySpatialSettings(AudioSource source, AudioSource target)
        {
            target.playOnAwake = false;
            target.outputAudioMixerGroup = source.outputAudioMixerGroup;
            target.priority = source.priority;
            target.spatialBlend = source.spatialBlend;
            target.spatialize = source.spatialize;
            target.spatializePostEffects = source.spatializePostEffects;
            target.dopplerLevel = source.dopplerLevel;
            target.spread = source.spread;
            target.panStereo = source.panStereo;
            target.minDistance = source.minDistance;
            target.maxDistance = source.maxDistance;
            target.rolloffMode = source.rolloffMode;
            target.reverbZoneMix = source.reverbZoneMix;
            target.velocityUpdateMode = source.velocityUpdateMode;
            // The generator must run; bypass only the optional post-filter.
            target.bypassEffects = false;
            target.bypassListenerEffects = source.bypassListenerEffects;
            target.bypassReverbZones = source.bypassReverbZones;
            target.ignoreListenerPause = source.ignoreListenerPause;
            target.ignoreListenerVolume = source.ignoreListenerVolume;
            target.mute = source.mute;
            foreach (AudioSourceCurveType curve in Enum.GetValues(typeof(AudioSourceCurveType)))
                target.SetCustomCurve(curve, source.GetCustomCurve(curve));
        }

        void ReleaseMotorSound(MGUSettings mgu)
        {
            StopMguAudio(mgu);
            if (mgu.runtimeClip == null) return;
            if (mgu.generatedSource != null)
            {
                mgu.generatedSource.Stop();
                if (mgu.voice != null) mgu.voice.enabled = false;
                Destroy(mgu.generatedSource.gameObject);
            }
            mgu.generatedSource = null;
            mgu.voice = null;
            mgu.postFilter = null;
            mgu.originalFilter = null;
            if (mgu.audioSource != null)
            {
                mgu.audioSource.clip = mgu.originalClip;
                mgu.audioSource.loop = mgu.originalLoop;
                mgu.audioSource.pitch = mgu.originalPitch;
                mgu.audioSource.volume = mgu.originalVolume;
                mgu.audioSource.SetCustomCurve(AudioSourceCurveType.CustomRolloff, mgu.originalRolloff);
                mgu.audioSource.SetCustomCurve(AudioSourceCurveType.SpatialBlend, mgu.originalSpatialBlend);
            }
            Destroy(mgu.runtimeClip);
            mgu.runtimeClip = null;
            mgu.motorSound = null;
            mgu.originalClip = null;
            mgu.originalRolloff = mgu.originalSpatialBlend = null;
        }


        void StopMguAudio (MGUSettings mgu)
        {
            if (mgu.audioSource != null) mgu.audioSource.Stop();
            if (mgu.generatedSource != null) mgu.generatedSource.Stop();
        }
    }

}