using UnityEngine;

namespace Perrinn.Drive424
{
    // Generated local tones, one voice and three short clips. No downloads or queued catch-up.
    public sealed class Drive424RaceAudio
    {
        readonly AudioSource source;
        readonly AudioClip grid, red, green;
        string previous;
        public int CueCount { get; private set; }
        public Drive424RaceAudio(GameObject owner)
        {
            source = owner.AddComponent<AudioSource>(); source.playOnAwake = false;
            source.spatialBlend = 0; source.volume = .3f;
            grid = Tone("Grid warning", 700, .12f); red = Tone("Red light", 1000, .12f); green = Tone("Green light", 1600, .35f);
        }
        public void Step(string cue, bool go)
        {
            if (cue == previous) return;
            previous = cue;
            if (cue == null) return;
            CueCount++;
            source.Stop(); source.clip = go ? green : cue.Contains(":grid:") ? grid : red; source.Play();
        }
        static AudioClip Tone(string name, float frequency, float duration)
        {
            const int rate = 24000;
            var data = new float[Mathf.CeilToInt(rate * duration)];
            for (int i = 0; i < data.Length; i++) {
                float t = i / (float)rate;
                float envelope = Mathf.Min(1, t / .008f) * Mathf.Min(1, (duration - t) / .02f);
                data[i] = Mathf.Sin(2 * Mathf.PI * frequency * t) * envelope;
            }
            var clip = AudioClip.Create(name, data.Length, 1, rate, false); clip.SetData(data, 0); return clip;
        }
        public void Stop() { if (source) source.Stop(); }
        public void Dispose()
        {
            Stop(); Remove(source); Remove(grid); Remove(red); Remove(green);
        }
        static void Remove(Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Object.Destroy(value); else Object.DestroyImmediate(value);
        }
    }
}
