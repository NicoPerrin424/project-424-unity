using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Perrinn424.AutopilotSystem
{
    public class RecordedLap : ScriptableObject, IReadOnlyList<Sample>
    {
        public long timestamp;
        public float lapTime;
        public float frequency;
        public List<Sample> samples;
        // Runtime references preserve measured time rather than assuming uniform samples.
        [System.NonSerialized] public List<float> sampleTimes;
        [System.NonSerialized] public bool timingBenchmark;
        [System.NonSerialized] public RecordedLap controlRecording;
        public float TimeAt(int start, int end, float ratio)
        {
            if (sampleTimes == null || sampleTimes.Count != Count) return (start + ratio) / frequency;
            float endTime = end < start ? lapTime + sampleTimes[end] : sampleTimes[end];
            return Mathf.Lerp(sampleTimes[start], endTime, ratio);
        }

        public Sample this[int index] => samples[index];

        public int Count => samples.Count;

        public IEnumerator<Sample> GetEnumerator()
        {
            return samples.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return this.GetEnumerator();
        }
    } 
}
