using System;

namespace Perrinn424
{
    // Procedural audition with harmonic balance informed by the Jaguar London onboard.
    // Harmonic levels are spectrum-based estimates; shaft order remains uncalibrated.
    // No Unity dependency: the audition tool renders this exact audio engine offline.
    public sealed class MguMotorSound
    {
        readonly double sampleRate;
        readonly double response;
        readonly double frequencyResponse;
        volatile float targetRpm;
        volatile float targetPitch = 1;
        volatile float targetVolume = 1;
        double volume = 1;
        MguSoundDynamics dynamics = MguSoundDynamics.Default;
        volatile float targetDrive;
        volatile float targetRegen;
        double rpm, drive, regen, phase, pitch = 1;
        readonly double textureLowResponse, textureHighResponse;
        double textureLow, textureHigh;
        uint noiseState;

        public MguMotorSound(int sampleRate, uint textureSeed = 424)
        {
            if (sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            this.sampleRate = sampleRate;
            noiseState = textureSeed == 0 ? 424u : textureSeed;
            textureLowResponse = 1 - Math.Exp(-2 * Math.PI * 900 / sampleRate);
            textureHighResponse = 1 - Math.Exp(-2 * Math.PI * Math.Min(6000, sampleRate * .35) / sampleRate);
            response = 1 - Math.Exp(-1.0 / (.025 * sampleRate));
            frequencyResponse = 1 - Math.Exp(-1.0 / (.012 * sampleRate));
        }

        public void SetDynamics(MguSoundDynamics value) { dynamics = value.Normalized; }

        // Main thread writes targets; the audio thread alone owns oscillators and smoothing.
        public void SetOperatingPoint(float signedRpm, float torque, float fullLoadTorque, float soundRpmScale = 1, float pitchMultiplier = 1)
        {
            if (!Finite(signedRpm) || !Finite(torque) || !Finite(fullLoadTorque) || !Finite(soundRpmScale) || soundRpmScale <= 0 || !Finite(pitchMultiplier) || pitchMultiplier <= 0)
            {
                targetDrive = targetRegen = targetRpm = 0;
                return;
            }
            // Current MguCore uses effective axle RPM/torque. Audio-only normalization
            // preserves their mechanical power; it does not alter the physics gearing.
            signedRpm *= soundRpmScale;
            torque /= soundRpmScale;
            float load = Math.Min(1, Math.Abs(torque) / Math.Max(1, fullLoadTorque));
            load = dynamics.Shape(load);
            targetVolume = dynamics.VolumeFor(signedRpm, torque);
            // Mechanical power sign also distinguishes propulsion/regen while reversing.
            bool generating = (double)signedRpm * torque < 0;
            targetDrive = generating ? 0 : load;
            targetRegen = generating ? load : 0;
            targetRpm = Math.Min(30000, Math.Abs(signedRpm));
            targetPitch = pitchMultiplier;
        }

        public void Render(float[] samples) => RenderInterleaved(samples, 1);

        public void RenderInterleaved(float[] samples, int channels, bool multiplyInput = false)
        {
            if (channels < 1 || channels > 8 || samples.Length % channels != 0)
                throw new ArgumentException("Audio buffer must contain complete frames of 1–8 channels.");
            // Capture one target per DSP block, not per streamed AudioClip buffer. No allocations, locks or Unity calls here.
            double nextRpm = targetRpm, nextDrive = targetDrive, nextRegen = targetRegen, nextPitch = targetPitch;
            double nextVolume = targetVolume;
            for (int i = 0; i < samples.Length; i += channels)
            {
                rpm += (nextRpm - rpm) * frequencyResponse;
                drive += (nextDrive - drive) * response;
                regen += (nextRegen - regen) * response;
                pitch += (nextPitch - pitch) * frequencyResponse;
                volume += (nextVolume - volume) * response;
                double shaftHz = rpm * pitch / 60;
                phase += shaftHz / sampleRate;
                phase -= Math.Floor(phase);
                double moving = Math.Min(1, rpm / 350);
                // London rising-pitch windows: upper harmonics roughly 15–30 dB
                // below the main tone. Falling-pitch windows have stronger upper bands.
                double primary = Tone(phase, 6, shaftHz);
                double second = Tone(phase, 12, shaftHz);
                double third = Tone(phase, 18, shaftHz);
                double fourth = Tone(phase, 24, shaftHz);
                double fifth = Tone(phase, 30, shaftHz);
                double sixth = Tone(phase, 36, shaftHz);
                double coast = .025 * primary + .008 * fourth;
                double power = drive * (.22 * primary + .039 * second + .026 * third
                             + .026 * fourth + .011 * fifth + .007 * sixth);
                double braking = regen * (.16 * primary + .048 * second + .045 * third
                               + .027 * fourth + .014 * fifth + .011 * sixth);
                // Independent deterministic texture per axle; no recording is embedded.
                noiseState ^= noiseState << 13;
                noiseState ^= noiseState >> 17;
                noiseState ^= noiseState << 5;
                double noise = noiseState / 2147483647.5 - 1;
                textureLow += (noise - textureLow) * textureLowResponse;
                textureHigh += (noise - textureHigh) * textureHighResponse;
                double texture = (textureHigh - textureLow) * (.006 + .09 * drive + .13 * regen);
                float value = (float)(moving * volume * (coast + power + braking + texture));
                for (int channel = 0; channel < channels; channel++) samples[i + channel] = multiplyInput ? samples[i + channel] * value : value;
            }
        }

        double Tone(double position, int order, double shaftHz)
        {
            // Fade before Nyquist instead of folding upper orders into false low tones.
            double band = Math.Max(0, Math.Min(1, (.48 * sampleRate - shaftHz * order)
                / (.08 * sampleRate)));
            return band * Math.Sin(2 * Math.PI * position * order);
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
