using System;
using System.Collections.Generic;
using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    /// <summary>One shared spatial index; no per-car scan of the reference recording.</summary>
    public sealed class Drive424TrafficTrace
    {
        const float CellSize = 10, ProjectionRadius = 25;
        // A segment midpoint can lie up to 10 m beyond its nearest endpoint.
        const int SearchRadius = 4;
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
        public bool TryTime(Vector3 position, out float time) => TrySample(position, out time, out _, out _);
        public bool TrySample(Vector3 position, out float time, out Vector3 point, out float speed)
        {
            time = 0; point = default; speed = 0;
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
            point = Vector3.Lerp(lap[selected].position, lap[selectedEnd].position, ratio);
            speed = Mathf.Lerp(lap[selected].speed, lap[selectedEnd].speed, ratio);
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
    /// <summary>All registered opponents, ordered by signed gap; unknowns keep their former order.</summary>
    public sealed class Drive424TrafficSelection
    {
        public readonly Drive424TrafficEntry?[] Rows = new Drive424TrafficEntry?[Drive424LiveConnection.Capacity - 1];
        readonly List<Drive424TrafficEntry> entries = new List<Drive424TrafficEntry>(Drive424LiveConnection.Capacity - 1);
        readonly Dictionary<string,int> previous = new Dictionary<string,int>();
        public void Clear() {
            previous.Clear();
            for(int i=0;i<Rows.Length;i++)if(Rows[i].HasValue && Rows[i].Value.Id!=null)previous[Rows[i].Value.Id]=i;
            Array.Clear(Rows,0,Rows.Length);entries.Clear();
        }
        public void Consider(Drive424TrafficEntry entry) {
            if(entries.Count<Rows.Length)entries.Add(entry);
        }
        public void Complete() {
            entries.Sort((a,b)=> {
                bool av=!float.IsNaN(a.Gap)&&!float.IsInfinity(a.Gap),bv=!float.IsNaN(b.Gap)&&!float.IsInfinity(b.Gap);
                if(av && bv)return a.Gap.CompareTo(b.Gap);
                if(av!=bv)return av?-1:1;
                int ai=a.Id!=null && previous.TryGetValue(a.Id,out var pa)?pa:int.MaxValue;
                int bi=b.Id!=null && previous.TryGetValue(b.Id,out var pb)?pb:int.MaxValue;
                return ai!=bi?ai.CompareTo(bi):string.CompareOrdinal(a.Id,b.Id);
            });
            for(int i=0;i<entries.Count;i++)Rows[i]=entries[i];
        }
    }
    [Serializable]
    public sealed class Drive424TrafficDriver
    {
        public string accountUid, displayName, avatarUrl, colourId;
        // Exact signed live-seat identity, presentation only; never part of the pair handoff.
        [NonSerialized] public string liveSessionId, liveLeaseId, liveTrackId;
        [NonSerialized] public int liveSlot;
    }
}
