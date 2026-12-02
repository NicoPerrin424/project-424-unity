using System;
using System.Collections.Generic;
using Perrinn424;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Output-only gain follows visual opacity. It never changes volume settings,
    // distance curves, playback, freshness, pause or bot-blending gates.
    public sealed class Drive424CarAudioFade : IDisposable
    {
        public const int MaximumSources = 64, MaximumWheels = 16;
        internal sealed class GainState { public volatile float Value = 1; }
        sealed class Attachment { public AudioSource Source; public Drive424CarAudioFilter Filter; }
        readonly GainState state = new GainState();
        readonly List<Attachment> attachments = new List<Attachment>();
        readonly MGUAudioUpdater[] motors;
        readonly VPTireAudio[] tires;
        public Drive424CarAudioFade(GameObject car, float initialGain = 1)
        {
            state.Value = Mathf.Clamp01(initialGain);
            motors = car.GetComponentsInChildren<MGUAudioUpdater>(true);
            tires = car.GetComponentsInChildren<VPTireAudio>(true);
            foreach (var source in car.GetComponentsInChildren<AudioSource>(true)) Track(source);
        }
        void Track(AudioSource source)
        {
            if (!source) return;
            foreach (var entry in attachments) if (entry.Source == source) return;
            if (attachments.Count >= MaximumSources) throw new InvalidOperationException("Car audio source budget exceeded.");
            // One filter per source host, including hosts with multiple AudioSources.
            var filter = source.GetComponent<Drive424CarAudioFilter>();
            if (!filter || filter.State == null) filter = source.gameObject.AddComponent<Drive424CarAudioFilter>();
            filter.State = state;
            attachments.Add(new Attachment { Source = source, Filter = filter });
        }
        public void SetGain(float gain)
        {
            state.Value = Mathf.Clamp01(gain);
            if (state.Value == 1) return;
            for (int i = attachments.Count - 1; i >= 0; i--)
                if (!attachments[i].Source || !attachments[i].Filter) attachments.RemoveAt(i);
            // Generated voices and tyre emitters can be recreated on speed/LOD changes.
            // Follow their public references instead of repeatedly scanning the hierarchy.
            foreach (var motor in motors) if (motor) {
                Track(motor.frontMGU.audioSource); Track(motor.frontMGU.generatedSource);
                Track(motor.rearMGU.audioSource); Track(motor.rearMGU.generatedSource);
            }
            foreach (var tire in tires) if (tire && tire.vehicle)
                for (int wheel = 0; wheel < Mathf.Min(MaximumWheels, tire.vehicle.wheelCount); wheel++) Track(tire.GetAudioSource(wheel));
        }
        public void Dispose()
        {
            state.Value = 1;
            foreach (var entry in attachments) if (entry.Filter && entry.Filter.State != null) {
                entry.Filter.State = null;
                if (Application.isPlaying) UnityEngine.Object.Destroy(entry.Filter);
                else UnityEngine.Object.DestroyImmediate(entry.Filter);
            }
            attachments.Clear();
        }
    }
}
