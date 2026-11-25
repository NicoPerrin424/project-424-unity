using System;
using Cinemachine;
using Perrinn424.AutopilotSystem;
using UnityEngine;

namespace Perrinn424.CameraSystem
{
    /// <summary>One circuit-local director. Fixed lenses, section cuts and bounded progress work.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-100)]
    public sealed class SilverstoneBroadcastDirector : MonoBehaviour
    {
        [Serializable]
        public sealed class Shot
        {
            public string title;
            [Range(0, 1)] public float startProgress;
            public CinemachineVirtualCamera camera;
        }

        public const int ShotCount = 18;
        public const int MaximumReferencePoints = 10000;
        public const int MaximumSearchComparisons = 800;
        public const float EvaluationInterval = .1f;
        public const float MinimumShotSeconds = 4;
        public const float BoundaryHysteresisMetres = 8;
        const int SearchRadius = 32, CoarseStride = 16;
        const float TeleportMetres = 80, LostTrackMetres = 45;

        public RecordedLap reference;
        public Transform target;
        public CinemachineBrain output;
        public Shot[] shots;
        // Replay supplies an unscaled clock so a paused seek can reacquire a shot.
        public Func<float> EvaluationClock { get; set; }
        public int ActiveShotIndex { get; private set; } = -1;
        public float Progress { get; private set; }
        public float LastCutTime { get; private set; }
        public int CutCount { get; private set; }
        public int LastSearchComparisons { get; private set; }
        public bool LastEvaluationRelocated { get; private set; }
        public float TrackLength => totalLength;

        RecordedLap cachedReference;
        Vector3[] points;
        float[] cumulative;
        float totalLength, nextEvaluation, lastEvaluation, nextGlobalSearch, nextWallEvaluation;
        Vector3 lastPosition;
        int nearest = -1;
        bool wasTvActive;

        void OnEnable() { ResetTracking(); }
        void OnDisable()
        {
            if (shots != null)
                foreach (var shot in shots) if (shot != null && shot.camera) shot.camera.Priority = 0;
            cachedReference = null; points = null; cumulative = null;
            ResetTracking();
        }

        public void ResetTracking()
        {
            nearest = -1; ActiveShotIndex = -1; CutCount = 0;
            nextEvaluation = lastEvaluation = nextGlobalSearch = nextWallEvaluation = float.NegativeInfinity;
            LastCutTime = float.NegativeInfinity;
            wasTvActive = false;
        }

        void Update()
        {
            // No progress work in cockpit/follow/VR views. Returning to TV reacquires once.
            if (!target || !output || !output.isActiveAndEnabled) { wasTvActive = false; return; }
            bool entering = !wasTvActive;
            wasTvActive = true;
            // Bound CPU work in real time even when the simulation is sped up.
            // Entering TV is the sole extra evaluation and remains at most once/frame.
            float wallTime = Time.realtimeSinceStartup;
            if (!entering && wallTime < nextWallEvaluation) return;
            nextWallEvaluation = wallTime + EvaluationInterval;
            try { Evaluate(target.position, EvaluationClock?.Invoke() ?? Time.time, entering); }
            catch (InvalidOperationException error)
            {
                Debug.LogError("Silverstone broadcast configuration: " + error.Message, this);
                enabled = false;
            }
        }

        /// <summary>Also used by bounded Editor playback/validation; time is simulation time.</summary>
        public bool Evaluate(Vector3 position, float simulationTime, bool forceReacquire = false)
        {
            if (!Finite(position.x) || !Finite(position.y) || !Finite(position.z) || !Finite(simulationTime))
                throw new InvalidOperationException("Non-finite tracking input.");
            if (!forceReacquire && cachedReference == reference && points != null
                && reference != null && reference.samples != null && points.Length == reference.Count
                && simulationTime >= lastEvaluation && simulationTime < nextEvaluation) return false;
            bool rebuilt = EnsureCache();
            LastSearchComparisons = 0;
            bool relocated = rebuilt || forceReacquire || nearest < 0 || simulationTime < lastEvaluation
                || (position - lastPosition).sqrMagnitude > TeleportMetres * TeleportMetres;
            bool searchGlobally = relocated;
            if (!relocated)
            {
                nearest = Search(position, nearest, SearchRadius);
                searchGlobally = (position - points[nearest]).sqrMagnitude > LostTrackMetres * LostTrackMetres
                    && simulationTime >= nextGlobalSearch;
            }
            if (searchGlobally)
            {
                int previous = nearest;
                nearest = Reacquire(position);
                nextGlobalSearch = simulationTime + 1;
                // Ordinary off-track driving does not repeatedly bypass the shot hold.
                if (previous >= 0 && (position - points[nearest]).sqrMagnitude <= LostTrackMetres * LostTrackMetres)
                {
                    float along = Mathf.Abs(cumulative[previous] - cumulative[nearest]);
                    if (Mathf.Min(along, totalLength - along) > 120) relocated = true;
                }
            }
            Progress = ProjectProgress(position, nearest);
            int desired = ShotAt(Progress);
            LastEvaluationRelocated = relocated;
            if (relocated || ActiveShotIndex < 0)
                Select(desired, simulationTime);
            else if (desired != ActiveShotIndex && simulationTime - LastCutTime >= MinimumShotSeconds
                && !WithinCurrentMargin(Progress)) Select(desired, simulationTime);
            lastPosition = position; lastEvaluation = simulationTime;
            nextEvaluation = simulationTime + EvaluationInterval;
            return true;
        }

        bool EnsureCache()
        {
            if (cachedReference == reference && points != null && reference != null && reference.samples != null && points.Length == reference.Count) return false;
            if (reference == null || reference.samples == null || reference.Count < 100 || reference.Count > MaximumReferencePoints)
                throw new InvalidOperationException("Reference must contain 100–10,000 points.");
            if (shots == null || shots.Length < 1 || shots.Length > ShotCount) throw new InvalidOperationException("Expected one to eighteen broadcast shots.");
            for (int i = 0; i < shots.Length; i++)
            {
                if (shots[i] == null || !shots[i].camera || !Finite(shots[i].startProgress)
                    || shots[i].startProgress < 0 || shots[i].startProgress >= 1
                    || (i == 0 ? shots[i].startProgress != 0 : shots[i].startProgress <= shots[i - 1].startProgress))
                    throw new InvalidOperationException("Shot boundaries must be ordered from zero with a camera each.");
            }
            points = new Vector3[reference.Count]; cumulative = new float[points.Length + 1];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = reference[i].position;
                if (!Finite(points[i].x) || !Finite(points[i].y) || !Finite(points[i].z))
                    throw new InvalidOperationException("Non-finite reference point.");
                if (i > 0) cumulative[i] = cumulative[i - 1] + Vector3.Distance(points[i - 1], points[i]);
            }
            totalLength = cumulative[points.Length] = cumulative[points.Length - 1] + Vector3.Distance(points[points.Length - 1], points[0]);
            if (totalLength < 100 || !Finite(totalLength)) throw new InvalidOperationException("Reference has no usable circuit length.");
            cachedReference = reference; nearest = -1;
            return true;
        }

        int Reacquire(Vector3 position)
        {
            int best = 0; float distance = float.PositiveInfinity;
            for (int i = 0; i < points.Length; i += CoarseStride)
            {
                LastSearchComparisons++;
                float candidate = (position - points[i]).sqrMagnitude;
                if (candidate < distance) { best = i; distance = candidate; }
            }
            return Search(position, best, SearchRadius);
        }

        int Search(Vector3 position, int centre, int radius)
        {
            int best = centre; float distance = float.PositiveInfinity;
            for (int offset = -radius; offset <= radius; offset++)
            {
                int index = Wrap(centre + offset); LastSearchComparisons++;
                float candidate = (position - points[index]).sqrMagnitude;
                if (candidate < distance) { best = index; distance = candidate; }
            }
            return best;
        }

        float ProjectProgress(Vector3 position, int index)
        {
            float bestDistance = float.PositiveInfinity, along = 0;
            for (int segment = index - 1; segment <= index; segment++)
            {
                int first = Wrap(segment), next = Wrap(segment + 1);
                Vector3 delta = points[next] - points[first];
                float fraction = delta.sqrMagnitude > .000001f ? Mathf.Clamp01(Vector3.Dot(position - points[first], delta) / delta.sqrMagnitude) : 0;
                float distance = (position - (points[first] + fraction * delta)).sqrMagnitude;
                if (distance < bestDistance) { bestDistance = distance; along = cumulative[first] + fraction * delta.magnitude; }
            }
            return Mathf.Repeat(along / totalLength, 1);
        }

        int ShotAt(float progress)
        {
            for (int i = shots.Length - 1; i >= 0; i--) if (progress >= shots[i].startProgress) return i;
            return 0;
        }

        bool WithinCurrentMargin(float progress)
        {
            float start = shots[ActiveShotIndex].startProgress;
            float end = shots[(ActiveShotIndex + 1) % shots.Length].startProgress;
            float span = Mathf.Repeat(end - start, 1), offset = Mathf.Repeat(progress - start, 1);
            float margin = BoundaryHysteresisMetres / totalLength;
            return offset <= span + margin || offset >= 1 - margin;
        }

        void Select(int index, float time)
        {
            if (ActiveShotIndex >= 0 && ActiveShotIndex != index) CutCount++;
            for (int i = 0; i < shots.Length; i++) shots[i].camera.Priority = i == index ? 100 : 0;
            ActiveShotIndex = index; LastCutTime = time;
        }

        int Wrap(int index) { return (index + points.Length) % points.Length; }
        static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
