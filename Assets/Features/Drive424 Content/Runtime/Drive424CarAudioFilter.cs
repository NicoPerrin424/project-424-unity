using UnityEngine;

namespace Perrinn.Drive424
{
    // Appended after any motor generator/cockpit filter. The audio thread reads
    // only one shared volatile gain and does no allocation or Unity API work.
    [AddComponentMenu("")]
    public sealed class Drive424CarAudioFilter : MonoBehaviour
    {
        internal Drive424CarAudioFade.GainState State;
        void OnAudioFilterRead(float[] data, int channels)
        {
            var state = State;
            float gain = state != null ? state.Value : 1;
            if (gain == 1) return;
            for (int i = 0; i < data.Length; i++) data[i] *= gain;
        }
    }
}
