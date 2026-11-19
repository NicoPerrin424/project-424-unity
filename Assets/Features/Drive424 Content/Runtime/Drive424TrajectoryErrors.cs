#if UNITY_EDITOR
using System.Collections.Generic;
using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Horizontal nearest-segment projection: vertical error must not slide the match
    // uphill/downhill. Both inputs and recorded samples are vehicle-root world origins.
    public sealed class Drive424TrajectoryErrors
    {
        public const int MaximumSamples = 180000, MaximumCandidates = 2048;
        const float CellSize = 10, MaximumDistance = 20;
        struct Segment { public Vector3 A, Delta; public float LengthSquared, Time; public Quaternion RotationA, RotationB; }
        readonly List<Segment> segments = new List<Segment>();
        readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();
        readonly float[] distances = new float[MaximumCandidates], times = new float[MaximumCandidates];
        readonly float duration;
        public bool Valid { get; private set; }
        public Drive424TrajectoryErrors(RecordedLap lap)
        {
            if (!lap || lap.samples == null || lap.Count < 3 || lap.Count > MaximumSamples
                || !Finite(lap.lapTime) || lap.lapTime <= 0 || !Finite(lap.frequency) || lap.frequency <= 0) return;
            duration = lap.lapTime;
            for (int i = 0; i < lap.Count; i++) {
                Vector3 a = lap[i].position, delta = lap[(i + 1) % lap.Count].position - a;
                if (!Finite(a) || !Finite(delta)) return;
                float length = delta.x * delta.x + delta.z * delta.z;
                // Never bridge a teleport, missing section, or a non-looping recording.
                if (length < .000001f || delta.sqrMagnitude > 400) continue;
                int index = segments.Count;
                segments.Add(new Segment { A = a, Delta = delta, LengthSquared = length, Time = i / lap.frequency,
                    RotationA = lap[i].rotation, RotationB = lap[(i + 1) % lap.Count].rotation });
                var key = Cell(a + delta * .5f);
                if (!cells.TryGetValue(key, out var bucket)) cells.Add(key, bucket = new List<int>());
                bucket.Add(index);
            }
            Valid = segments.Count > 0;
        }
        // Same displayed root origins, expressed in the original car's right/up/forward frame.
        // No nearest-point projection: longitudinal lag and shared deviations from the lap remain visible.
        public static bool TryMeasurePose(Vector3 referencePosition,Quaternion referenceRotation,
            Vector3 position,Quaternion rotation,out Vector2 error,out float longitudinal,out Vector3 angles)
        {
            error=new Vector2(float.NaN,float.NaN);longitudinal=float.NaN;
            angles=new Vector3(float.NaN,float.NaN,float.NaN);
            if(!Finite(referencePosition)||!Finite(position)||!ValidRotation(referenceRotation)||!ValidRotation(rotation))return false;
            var inverse=Quaternion.Inverse(referenceRotation.normalized);
            Vector3 offset=inverse*(position-referencePosition);
            if(!Finite(offset)||!TryAttitude(inverse*rotation.normalized,out var relativeAngles))return false;
            error=new Vector2(offset.x,offset.y);longitudinal=offset.z;angles=relativeAngles;
            return true;
        }
        static Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));
        public bool TryMeasure(Vector3 origin, out Vector2 error)
            => TryMeasure(origin, out error, out _);
        public bool TryMeasure(Vector3 origin, out Vector2 error, out Vector3 forward)
            => TryMeasure(origin, out error, out forward, out _);
        public bool TryMeasure(Vector3 origin, Quaternion rotation, out Vector2 error, out Vector3 angles)
        {
            angles = new Vector3(float.NaN, float.NaN, float.NaN);
            bool valid = TryMeasure(origin, out error, out _, out var reference);
            if (valid && TryAttitude(reference, out var recorded) && TryAttitude(rotation, out var actual))
                angles = new Vector3(Mathf.DeltaAngle(recorded.x, actual.x), Mathf.DeltaAngle(recorded.y, actual.y),
                    Mathf.DeltaAngle(recorded.z, actual.z));
            return valid;
        }
        bool TryMeasure(Vector3 origin, out Vector2 error, out Vector3 forward, out Quaternion reference)
        {
            reference = default; forward = Vector3.zero;
            error = new Vector2(float.NaN, float.NaN);
            if (!Valid || !Finite(origin)) return false;
            var centre = Cell(origin); int visited = 0, selected = -1;
            float best = MaximumDistance * MaximumDistance, ratio = 0;
            // 49 cells, at most 2,048 candidate segments, independent of lap length.
            for (int x = -3; x <= 3; x++) for (int z = -3; z <= 3; z++) {
                if (!cells.TryGetValue(centre + new Vector2Int(x, z), out var bucket)) continue;
                foreach (int index in bucket) {
                    if (visited == MaximumCandidates) return false;
                    var s = segments[index]; Vector3 offset = origin - s.A;
                    float t = Mathf.Clamp01((offset.x * s.Delta.x + offset.z * s.Delta.z) / s.LengthSquared);
                    Vector3 difference = offset - s.Delta * t;
                    float distance = difference.x * difference.x + difference.z * difference.z;
                    distances[visited] = distance; times[visited++] = s.Time;
                    if (distance < best) { best = distance; selected = index; ratio = t; }
                }
            }
            if (selected < 0) return false;
            var segment = segments[selected];
            // A crossing/overpass with two equally near horizontal branches is ambiguous.
            // Leave a gap instead of inventing a vertical error against the wrong branch.
            for (int i = 0; i < visited; i++)
                if (distances[i] <= best + .01f && Mathf.Abs(Drive424TrafficTrace.Gap(times[i], segment.Time, duration)) > 5) return false;
            if (ValidRotation(segment.RotationA) && ValidRotation(segment.RotationB))
                reference = Quaternion.Lerp(segment.RotationA.normalized, segment.RotationB.normalized, ratio);
            Vector3 differenceToLine = origin - (segment.A + segment.Delta * ratio);
            float lateral = (differenceToLine.x * segment.Delta.z - differenceToLine.z * segment.Delta.x)
                / Mathf.Sqrt(segment.LengthSquared);
            forward = new Vector3(segment.Delta.x, 0, segment.Delta.z) / Mathf.Sqrt(segment.LengthSquared);
            error = new Vector2(lateral, differenceToLine.y); // +right, +world-up, metres.
            return Finite(error.x) && Finite(error.y);
        }
        static bool ValidRotation(Quaternion q)
        {
            float magnitude = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return Finite(magnitude) && magnitude > .000001f;
        }
        static bool TryAttitude(Quaternion rotation, out Vector3 attitude)
        {
            attitude = default;
            if (!ValidRotation(rotation)) return false;
            rotation = rotation.normalized;
            Vector3 forward = rotation * Vector3.forward, right = rotation * Vector3.right, up = rotation * Vector3.up;
            float horizontal = Mathf.Sqrt(forward.x * forward.x + forward.z * forward.z);
            if (horizontal < .0001f) return false; // Heading and roll are undefined when pointing vertically.
            // Heading-independent pitch/roll, followed by right-positive yaw, in degrees.
            attitude = new Vector3(Mathf.Atan2(forward.y, horizontal) * Mathf.Rad2Deg,
                Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg, Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);
            return true;
        }
        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
    }

    public sealed class Drive424TrajectoryHistory
    {
        public const int Capacity = 101;
        public const double Seconds = 10, Interval = .1, CaptureInterval = 1d / 120;
        public struct Point {
            public double Time;
            public int Segment;
            public Vector2 Physics, Graphics, PhysicsMin, PhysicsMax, GraphicsMin, GraphicsMax;
            public Vector3 PhysicsAngles, GraphicsAngles, PhysicsAnglesMin, PhysicsAnglesMax, GraphicsAnglesMin, GraphicsAnglesMax;
            public bool PhysicsAnglesGap, GraphicsAnglesGap;
            public bool PhysicsGap, GraphicsGap, PhysicsLongitudinalGap, GraphicsLongitudinalGap;
            public float PhysicsLongitudinal, GraphicsLongitudinal;
            public float PhysicsLongitudinalMin, PhysicsLongitudinalMax, GraphicsLongitudinalMin, GraphicsLongitudinalMax;
        }
        readonly Point[] points = new Point[Capacity];
        int next, count, segment;
        double nextSample, nextBucket;
        static Vector3 MissingAngles => new Vector3(float.NaN, float.NaN, float.NaN);
        static Vector2 Missing => new Vector2(float.NaN, float.NaN);
        public int Count => count;
        public Point At(int i) => points[(next - count + i + Capacity) % Capacity];
        public bool Due(double now) => now >= nextSample;
        public void Clear() { next = count = 0; Break(); }
        public void Break() { segment++; nextSample = nextBucket = 0; }
        public void Add(double now, Vector2 physics, Vector2 graphics,
            float physicsLongitudinal = float.NaN, float graphicsLongitudinal = float.NaN,
            Vector3? physicsAngles = null, Vector3? graphicsAngles = null)
        {
            if (double.IsNaN(now) || double.IsInfinity(now) || !Due(now)) return;
            bool newBucket = count == 0 || now >= nextBucket;
            int index = newBucket ? next : (next - 1 + Capacity) % Capacity;
            var point = newBucket ? new Point {
                Segment = segment, PhysicsMin = Missing, PhysicsMax = Missing,
                GraphicsMin = Missing, GraphicsMax = Missing,
                PhysicsAnglesMin = MissingAngles, PhysicsAnglesMax = MissingAngles, GraphicsAnglesMin = MissingAngles, GraphicsAnglesMax = MissingAngles,
                PhysicsLongitudinalMin = float.NaN, PhysicsLongitudinalMax = float.NaN,
                GraphicsLongitudinalMin = float.NaN, GraphicsLongitudinalMax = float.NaN
            } : points[index];
            point.PhysicsAngles = physicsAngles ?? MissingAngles; point.GraphicsAngles = graphicsAngles ?? MissingAngles;
            point.PhysicsAnglesMin = Bounds(point.PhysicsAnglesMin, point.PhysicsAngles, true);
            point.PhysicsAnglesMax = Bounds(point.PhysicsAnglesMax, point.PhysicsAngles, false);
            point.GraphicsAnglesMin = Bounds(point.GraphicsAnglesMin, point.GraphicsAngles, true);
            point.GraphicsAnglesMax = Bounds(point.GraphicsAnglesMax, point.GraphicsAngles, false);
            point.PhysicsAnglesGap |= !Finite(point.PhysicsAngles.x) || !Finite(point.PhysicsAngles.y) || !Finite(point.PhysicsAngles.z);
            point.GraphicsAnglesGap |= !Finite(point.GraphicsAngles.x) || !Finite(point.GraphicsAngles.y) || !Finite(point.GraphicsAngles.z);
            point.PhysicsLongitudinal = physicsLongitudinal; point.GraphicsLongitudinal = graphicsLongitudinal;
            point.PhysicsLongitudinalMin = Bound(point.PhysicsLongitudinalMin, physicsLongitudinal, true);
            point.PhysicsLongitudinalMax = Bound(point.PhysicsLongitudinalMax, physicsLongitudinal, false);
            point.GraphicsLongitudinalMin = Bound(point.GraphicsLongitudinalMin, graphicsLongitudinal, true);
            point.GraphicsLongitudinalMax = Bound(point.GraphicsLongitudinalMax, graphicsLongitudinal, false);
            point.PhysicsLongitudinalGap |= !Finite(physicsLongitudinal);
            point.GraphicsLongitudinalGap |= !Finite(graphicsLongitudinal);
            point.Time = now; point.Physics = physics; point.Graphics = graphics;
            point.PhysicsMin = Bounds(point.PhysicsMin, physics, true);
            point.PhysicsMax = Bounds(point.PhysicsMax, physics, false);
            point.GraphicsMin = Bounds(point.GraphicsMin, graphics, true);
            point.GraphicsMax = Bounds(point.GraphicsMax, graphics, false);
            point.PhysicsGap |= !Finite(physics.x) || !Finite(physics.y);
            point.GraphicsGap |= !Finite(graphics.x) || !Finite(graphics.y);
            points[index] = point;
            if (newBucket) {
                next = (next + 1) % Capacity; count = System.Math.Min(count + 1, Capacity);
                nextBucket = now + Interval;
            }
            nextSample = now + CaptureInterval; // No catch-up sampling or allocation.
        }
        static Vector3 Bounds(Vector3 prior, Vector3 value, bool minimum) =>
            new Vector3(Bound(prior.x, value.x, minimum), Bound(prior.y, value.y, minimum), Bound(prior.z, value.z, minimum));
        static Vector2 Bounds(Vector2 prior, Vector2 value, bool minimum) =>
            new Vector2(Bound(prior.x, value.x, minimum), Bound(prior.y, value.y, minimum));
        static float Bound(float prior, float value, bool minimum)
        {
            if (!Finite(value)) return prior;
            if (!Finite(prior)) return value;
            return minimum ? Mathf.Min(prior, value) : Mathf.Max(prior, value);
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public struct AxisSample { public float Value, Min, Max; public bool Gap; }
        public static AxisSample Read(Point point, int axis, bool graphics)
        {
            if (axis == 2) return new AxisSample {
                Value = graphics ? point.GraphicsLongitudinal : point.PhysicsLongitudinal,
                Min = graphics ? point.GraphicsLongitudinalMin : point.PhysicsLongitudinalMin,
                Max = graphics ? point.GraphicsLongitudinalMax : point.PhysicsLongitudinalMax,
                Gap = graphics ? point.GraphicsLongitudinalGap : point.PhysicsLongitudinalGap
            };
            if (axis >= 3) {
                int component = axis - 3;
                Vector3 angles = graphics ? point.GraphicsAngles : point.PhysicsAngles;
                Vector3 low = graphics ? point.GraphicsAnglesMin : point.PhysicsAnglesMin;
                Vector3 high = graphics ? point.GraphicsAnglesMax : point.PhysicsAnglesMax;
                return new AxisSample { Value = angles[component], Min = low[component], Max = high[component],
                    Gap = graphics ? point.GraphicsAnglesGap : point.PhysicsAnglesGap };
            }
            Vector2 value = graphics ? point.Graphics : point.Physics;
            Vector2 min = graphics ? point.GraphicsMin : point.PhysicsMin;
            Vector2 max = graphics ? point.GraphicsMax : point.PhysicsMax;
            return new AxisSample { Value = value[axis], Min = min[axis], Max = max[axis],
                Gap = graphics ? point.GraphicsGap : point.PhysicsGap };
        }
        public bool TryBounds(double now, bool vertical, bool graphics, out Vector2 bounds)
            => TryBounds(now, vertical ? 1 : 0, graphics, out bounds);
        public bool TryBounds(double now, int axis, bool graphics, out Vector2 bounds)
        {
            bounds = new Vector2(float.PositiveInfinity, float.NegativeInfinity);
            for (int i = 0; i < count; i++) {
                var point = At(i); if (point.Time > now || now - point.Time > Seconds) continue;
                var sample = Read(point, axis, graphics);
                float low = sample.Min, high = sample.Max;
                if (Finite(low)) bounds.x = Mathf.Min(bounds.x, low);
                if (Finite(high)) bounds.y = Mathf.Max(bounds.y, high);
            }
            return !float.IsPositiveInfinity(bounds.x);
        }
        public float Range(double now, bool vertical) => Range(now, vertical ? 1 : 0);
        public float Range(double now, int axis)
        {
            float maximum = .01f;
            if (TryBounds(now, axis, false, out var physics)) maximum = Mathf.Max(maximum, Mathf.Max(Mathf.Abs(physics.x), Mathf.Abs(physics.y)));
            if (TryBounds(now, axis, true, out var graphics)) maximum = Mathf.Max(maximum, Mathf.Max(Mathf.Abs(graphics.x), Mathf.Abs(graphics.y)));
            float step = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(maximum)));
            return Mathf.Ceil(maximum / step) * step;
        }
    }
}
#endif
