using System;
using System.Collections.Generic;
using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    /// <summary>One shared spatial index; no per-car scan of the reference recording.</summary>
    public sealed class Drive424TrafficTrace
    {
        const float CellSize = 10, ProjectionRadius = 15;
        // A segment midpoint can lie up to 10 m beyond its nearest endpoint.
        const int SearchRadius = 3;
        const int MaxSegments = 16384, MaxCandidates = 512;
        readonly RecordedLap lap;
        readonly float[] candidateTimes = new float[MaxCandidates], candidateDistances = new float[MaxCandidates];
        readonly int stride;
        readonly Dictionary<Vector3Int, List<int>> cells = new Dictionary<Vector3Int, List<int>>();
        public bool Valid { get; private set; }
        public Drive424TrafficTrace(RecordedLap reference)
        {
            lap = reference;
            if (!lap || lap.samples == null || lap.Count < 3 || lap.Count > 1048576
                || !Finite(lap.lapTime) || lap.lapTime <= 0 || !Finite(lap.frequency) || lap.frequency <= 0) return;
            stride = Mathf.Max(1, Mathf.CeilToInt(lap.Count / (float)MaxSegments));
            for (int start = 0; start < lap.Count; start += stride) {
                int end = End(start);
                Vector3 a = lap[start].position, b = lap[end].position;
                if (!Finite(a) || !Finite(b)) return;
                // Skip discontinuities and stationary trace portions.
                float length = (b - a).sqrMagnitude;
                if (length < .000001f || length > 400) continue;
                var key = Cell((a + b) * .5f);
                if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<int>());
                bucket.Add(start);
            }
            Valid = cells.Count > 0;
        }
        int End(int start) => start + stride < lap.Count ? start + stride : 0;
        static Vector3Int Cell(Vector3 point) => new Vector3Int(Mathf.FloorToInt(point.x / CellSize), Mathf.FloorToInt(point.y / CellSize), Mathf.FloorToInt(point.z / CellSize));
        public bool TryTime(Vector3 position, out float time)
        {
            time = 0;
            if (!Valid || !Finite(position)) return false;
            float best = ProjectionRadius * ProjectionRadius;
            int selected = -1, visited = 0;
            float ratio = 0;
            var centre = Cell(position);
            for (int x = -SearchRadius; x <= SearchRadius; x++)
            for (int y = -SearchRadius; y <= SearchRadius; y++)
            for (int z = -SearchRadius; z <= SearchRadius; z++) {
                if (!cells.TryGetValue(centre + new Vector3Int(x, y, z), out var bucket)) continue;
                foreach (int start in bucket) {
                    // An exhausted search never publishes a possibly wrong nearest segment.
                    if (++visited > MaxCandidates) return false;
                    Vector3 a = lap[start].position, segment = lap[End(start)].position - a;
                    float t = Mathf.Clamp01(Vector3.Dot(position - a, segment) / segment.sqrMagnitude);
                    float distance = (position - a - segment * t).sqrMagnitude;
                    int endIndex = End(start);
                    float startTime = SampleTime(start), endTime = endIndex == 0 ? lap.lapTime : SampleTime(endIndex);
                    candidateTimes[visited - 1] = Mathf.Lerp(startTime, endTime, t);
                    candidateDistances[visited - 1] = distance;
                    if (distance < best) { best = distance; selected = start; ratio = t; }
                }
            }
            if (selected < 0) return false;
            int selectedEnd = End(selected);
            // Legacy recordings have uniform timing; TimeAt's legacy branch assumes adjacent samples.
            time = Mathf.Lerp(SampleTime(selected), selectedEnd == 0 ? lap.lapTime : SampleTime(selectedEnd), ratio);
            if (!Finite(time) || time < 0 || time > lap.lapTime) return false;
            for (int i = 0; i < visited; i++)
                if (candidateDistances[i] <= best + 1 && Mathf.Abs(Gap(time, candidateTimes[i], lap.lapTime)) > 5) return false;
            return true;
        }
        float SampleTime(int index) => lap.sampleTimes != null && lap.sampleTimes.Count == lap.Count ? lap.sampleTimes[index] : index / lap.frequency;
        public static float Gap(float own, float other, float duration) => Mathf.Repeat(own - other + duration * .5f, duration) - duration * .5f;
        public static string FormatGap(float gap) {
            if (!Finite(gap)) return "—";
            if (Mathf.Abs(gap) < .05f) return "0.0 s";
            return gap.ToString("+0.0;−0.0", System.Globalization.CultureInfo.InvariantCulture) + " s";
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }

    public struct Drive424TrafficEntry
    {
        public string Id;
        public Drive424TrafficDriver Driver;
        public float Gap;
    }
    /// <summary>Streaming selection of two cars each side, without sorting the fleet.</summary>
    public sealed class Drive424TrafficSelection
    {
        public readonly Drive424TrafficEntry?[] Rows = new Drive424TrafficEntry?[4];
        readonly Drive424TrafficEntry?[] previous = new Drive424TrafficEntry?[4];
        readonly List<Drive424TrafficEntry> unavailable = new List<Drive424TrafficEntry>(64);
        public void Clear() {
            Array.Copy(Rows, previous, Rows.Length);
            Array.Clear(Rows, 0, Rows.Length);
            unavailable.Clear();
        }
        public void Consider(Drive424TrafficEntry entry) {
            if (float.IsNaN(entry.Gap)) {
                if (unavailable.Count < 64) unavailable.Add(entry);
                return;
            }
            if (float.IsInfinity(entry.Gap)) return;
            int first = entry.Gap < 0 ? 1 : 2, second = entry.Gap < 0 ? 0 : 3;
            if (!Rows[first].HasValue || Mathf.Abs(entry.Gap) < Mathf.Abs(Rows[first].Value.Gap)) {
                Rows[second] = Rows[first]; Rows[first] = entry;
            } else if (!Rows[second].HasValue || Mathf.Abs(entry.Gap) < Mathf.Abs(Rows[second].Value.Gap)) Rows[second] = entry;
        }
        // An unknown gap has no ahead/behind meaning. Keep its previous row where
        // possible, then fill free rows without displacing measured nearby traffic.
        public void Complete() {
            for (int i = 0; i < Rows.Length; i++) {
                if (Rows[i].HasValue || !previous[i].HasValue) continue;
                int index = unavailable.FindIndex(entry => entry.Id == previous[i].Value.Id);
                if (index < 0) continue;
                Rows[i] = unavailable[index];
                unavailable.RemoveAt(index);
            }
            int next = 0;
            for (int i = 0; i < Rows.Length && next < unavailable.Count; i++)
                if (!Rows[i].HasValue) Rows[i] = unavailable[next++];
        }
    }
    [Serializable]
    public sealed class Drive424TrafficDriver
    {
        public string accountUid, displayName, avatarUrl, colourId;
    }
}
