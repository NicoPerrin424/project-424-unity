#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Local diagnostic format only. Never contains admission tickets, account IDs or network endpoints.
    [Serializable]
    public sealed class Drive424LocalReplayData
    {
        public const int MaximumSamples = 2600, MaximumBytes = 4 * 1024 * 1024;
        public const double MaximumSeconds = 60;
        public int version = 1;
        public string scenePath;
        public double duration;
        public Sample[] samples;
        [Serializable]
        public struct Sample
        {
            public double time, age;
            public int car;
            public uint epoch;
            public Drive424PairProtocol.State state;
        }
        public void Validate()
        {
            if (version != 1 || string.IsNullOrEmpty(scenePath) || !Finite(duration) || duration <= 0
                || duration > MaximumSeconds || samples == null || samples.Length == 0 || samples.Length > MaximumSamples)
                throw new InvalidDataException("Invalid or oversized local replay.");
            double previous = -1;
            var sequences = new uint[2]; var epochs = new uint[2]; var counts = new int[2];
            foreach (var sample in samples) {
                var state = sample.state;
                float norm = Quaternion.Dot(state.rotation, state.rotation);
                if (sample.car < 0 || sample.car > 1 || !Finite(sample.time) || sample.time < 0 || sample.time < previous || sample.time > duration
                    || !Finite(sample.age) || sample.age < 0 || sample.age > .25 || !state.timed || state.sequence == 0
                    || !Finite(state.sourceTime) || state.sourceTime < 0 || Math.Abs(state.simulationRate - 1) > .001f
                    || !Finite(state.position) || state.position.sqrMagnitude > 1e12f
                    || !Finite(state.velocity) || state.velocity.sqrMagnitude > 22500
                    || !Finite(state.angularVelocity) || state.angularVelocity.sqrMagnitude > 900
                    || !Finite(norm) || Math.Abs(norm - 1) > .01 || Math.Abs((int)state.steer) > 10000
                    || state.throttle > 10000 || state.brake > 10000 || state.gear < 0 || state.gear > 2
                    || !Finite(state.simulationRate) || !Finite(state.poseAge) || state.poseAge < 0 || state.poseAge > .25
                    || state.ackSequence != 0 || state.ackReceivedAt != 0 || state.sentAt != 0)
                    throw new InvalidDataException("Invalid replay motion or timeline.");
                int car = sample.car;
                if (++counts[car] > MaximumSamples / 2 || (sample.epoch == epochs[car] && state.sequence <= sequences[car]))
                    throw new InvalidDataException("Duplicate or excessive replay samples.");
                if (counts[car] > 1 && sample.epoch < epochs[car]) throw new InvalidDataException("Replay epoch moved backwards.");
                epochs[car] = sample.epoch; sequences[car] = state.sequence; previous = sample.time;
            }
        }
        public static Drive424LocalReplayData Load(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (stream.Length > MaximumBytes) throw new InvalidDataException("Replay exceeds 4 MiB.");
                using (var reader = new StreamReader(stream, Encoding.UTF8)) {
                    var result = JsonUtility.FromJson<Drive424LocalReplayData>(reader.ReadToEnd());
                    if (result == null) throw new InvalidDataException("Replay is empty.");
                    result.Validate(); return result;
                }
            }
        }
        public void Save(string path)
        {
            Validate(); byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(this));
            if (bytes.Length > MaximumBytes) throw new InvalidDataException("Replay exceeds 4 MiB.");
            // A new file only: never overwrite an existing capture.
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes, 0, bytes.Length);
        }
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}
#endif
