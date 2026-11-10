using System;
using UnityEngine;

namespace Perrinn424
{
    // Runs in the actual DSP block, avoiding AudioClip streaming read-ahead of RPM targets.
    [AddComponentMenu(""), RequireComponent(typeof(AudioSource))]
    public sealed class MguMotorVoice : MonoBehaviour
    {
        [NonSerialized] public MguMotorSound sound;
        public volatile float gain;

        void OnDisable()
        {
            var source = GetComponent<AudioSource>();
            if (source != null) source.Stop();
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            var current = sound;
            if (current == null) { Array.Clear(data, 0, data.Length); return; }
            // The unity-valued carrier has already received any native per-channel
            // gain (distance/pan/mute). Preserve it instead of replacing the buffer.
            current.RenderInterleaved(data, channels, true);
            float level = gain;
            for (int i = 0; i < data.Length; i++) data[i] *= level;
        }
    }
}
