using System;
using UnityEngine;
using Cinemachine;
using Perrinn424.AutopilotSystem;

namespace Perrinn424.CameraSystem
{
    /// <summary>
    /// Authentic TV Broadcast Director for Circuit de la Sarthe (Le Mans).
    /// Orchestrates camera cuts across all 38 official broadcast camera sectors from Assetto Corsa cameras.ini.
    /// Dynamically evaluates camera quality per sector/turn and applies authentic broadcast lens zoom curves.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Perrinn 424/Le Mans Broadcast Director")]
    public class LeMansBroadcastDirector : CinemachineExtension
    {
        [Serializable]
        public struct CameraSector
        {
            public int index;
            public float inPoint;
            public float outPoint;
            public float minFov;
            public float maxFov;
            public bool isFixed;

            public CameraSector(int index, float inPoint, float outPoint, float minFov, float maxFov, bool isFixed)
            {
                this.index = index;
                this.inPoint = inPoint;
                this.outPoint = outPoint;
                this.minFov = minFov;
                this.maxFov = maxFov;
                this.isFixed = isFixed;
            }

            public bool Contains(float progress)
            {
                if (inPoint <= outPoint)
                {
                    return progress >= inPoint && progress <= outPoint;
                }
                else
                {
                    // Sector wraps around finish line
                    return progress >= inPoint || progress <= outPoint;
                }
            }
        }

        [Header("Centerline Reference")]
        public RecordedLap trackCenterline;

        [Header("Debug Status")]
        [SerializeField]
        private float m_currentProgress = 0f;
        public float CurrentProgress => m_currentProgress;

        [SerializeField]
        private int m_activeSectorIndex = 0;
        public int ActiveSectorIndex => m_activeSectorIndex;

        private static Vector3[] s_waypoints;
        private static float[] s_cumDistances;
        private static float s_totalTrackLength = 13561.8f;
        private static RecordedLap s_cachedLap;

        private int m_lastNearestIdx = 0;
        private int m_cameraIndex = -1;

        // 38 Authentic Camera Sectors from Assetto Corsa Le Mans cameras.ini
        public static readonly CameraSector[] Sectors = new CameraSector[]
        {
            new CameraSector(0,  0.000000f, 0.016282f, 27.0f, 44.0f, false), // Pit Straight / Start Finish
            new CameraSector(1,  0.012130f, 0.027170f, 10.0f, 23.0f, false), // Pit Exit / Dunlop Curve Approach
            new CameraSector(2,  0.027170f, 0.051390f, 20.0f, 31.0f, false), // Dunlop Bridge
            new CameraSector(3,  0.051390f, 0.065135f, 8.0f,  40.0f, false), // Dunlop Chicane Left
            new CameraSector(4,  0.065135f, 0.078280f, 7.0f,  11.0f, false), // Dunlop Chicane Exit
            new CameraSector(5,  0.078280f, 0.109730f, 12.0f, 18.0f, false), // The Esses Forest Uphill
            new CameraSector(6,  0.109740f, 0.120790f, 43.0f, 43.0f, true),  // Tertre Rouge Entry (Fixed FOV)
            new CameraSector(7,  0.120800f, 0.154814f, 19.0f, 29.0f, false), // Tertre Rouge Apex & Launch
            new CameraSector(8,  0.154814f, 0.187387f, 15.0f, 25.0f, false), // Mulsanne Straight 1 (Hunaudieres)
            new CameraSector(9,  0.187387f, 0.232177f, 42.0f, 44.0f, false), // Mulsanne Straight 2
            new CameraSector(10, 0.232177f, 0.268847f, 13.0f, 20.0f, false), // First Chicane Approach
            new CameraSector(11, 0.268847f, 0.293299f, 6.0f,  15.0f, false), // First Chicane Entry (Forza Chicane)
            new CameraSector(12, 0.293299f, 0.309632f, 21.0f, 26.0f, false), // First Chicane Exit
            new CameraSector(13, 0.309632f, 0.334103f, 8.0f,  13.0f, false), // Mulsanne Straight Mid
            new CameraSector(14, 0.334103f, 0.378944f, 7.0f,  28.0f, false), // Second Chicane Approach (Michelin)
            new CameraSector(15, 0.378944f, 0.421400f, 10.0f, 24.0f, false), // Second Chicane Complex
            new CameraSector(16, 0.421400f, 0.456363f, 46.0f, 46.0f, true),  // Mulsanne Kink Approach (Fixed FOV)
            new CameraSector(17, 0.456363f, 0.472593f, 19.0f, 28.0f, false), // Mulsanne Kink
            new CameraSector(18, 0.472593f, 0.509233f, 25.0f, 37.0f, false), // Mulsanne Corner Heavy Braking
            new CameraSector(19, 0.509233f, 0.551160f, 9.0f,  22.0f, false), // Mulsanne Corner Sharp Right
            new CameraSector(20, 0.551160f, 0.578375f, 19.0f, 29.0f, false), // Straight to Indianapolis
            new CameraSector(21, 0.578375f, 0.610979f, 21.0f, 32.0f, false), // Indianapolis Approach
            new CameraSector(22, 0.610979f, 0.643564f, 17.0f, 26.0f, false), // Indianapolis Banking & Left Turn
            new CameraSector(23, 0.643564f, 0.688277f, 14.0f, 22.0f, false), // Arnage Corner 90-deg Right
            new CameraSector(24, 0.688277f, 0.716712f, 12.0f, 18.0f, false), // Run to Porsche Curves
            new CameraSector(25, 0.716712f, 0.739100f, 41.0f, 41.0f, true),  // Porsche Curves Entry (Fixed FOV)
            new CameraSector(26, 0.739100f, 0.756540f, 20.0f, 30.0f, false), // Porsche Curve 1
            new CameraSector(27, 0.756540f, 0.773771f, 21.0f, 31.0f, false), // Corvette Corner
            new CameraSector(28, 0.773771f, 0.806346f, 10.0f, 20.0f, false), // Maison Blanche
            new CameraSector(29, 0.806346f, 0.830791f, 17.0f, 47.0f, false), // Ford Chicane Approach 1
            new CameraSector(30, 0.830791f, 0.855230f, 24.0f, 45.0f, false), // Ford Chicane Approach 2
            new CameraSector(31, 0.855230f, 0.871569f, 16.0f, 24.0f, false), // Ford Chicane Complex
            new CameraSector(32, 0.871569f, 0.904117f, 10.0f, 20.0f, false), // Ford Chicane Exit
            new CameraSector(33, 0.904117f, 0.928499f, 9.0f,  17.0f, false), // Pit Entry Divergence / Gantry
            new CameraSector(34, 0.928499f, 0.952892f, 33.0f, 40.0f, false), // Pit Wall Grandstands
            new CameraSector(35, 0.952892f, 0.977284f, 10.0f, 33.0f, false), // Main Grandstands Opposite Pit
            new CameraSector(36, 0.977284f, 0.988640f, 10.0f, 58.0f, false), // Dunlop Curve Approach
            new CameraSector(37, 0.988640f, 1.000000f, 10.0f, 58.0f, false), // Finish Line Crossing / Pit Straight
        };

        protected override void Awake()
        {
            base.Awake();
            if (m_cameraIndex < 0)
            {
                m_cameraIndex = ParseCameraIndex(gameObject.name);
            }
            InitializeCenterline();
        }

        private void InitializeCenterline()
        {
            if (trackCenterline == null)
            {
#if UNITY_EDITOR
                trackCenterline = UnityEditor.AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_track_lap.asset");
                if (trackCenterline == null)
                {
                    trackCenterline = UnityEditor.AssetDatabase.LoadAssetAtPath<RecordedLap>("Assets/Locations/Le Mans/Data/Le Mans_autopilot.asset");
                }
#endif
            }

            if (s_waypoints != null && s_waypoints.Length > 1 && s_cachedLap == trackCenterline)
            {
                return;
            }

            if (trackCenterline != null && trackCenterline.Count > 1)
            {
                s_cachedLap = trackCenterline;
                int n = trackCenterline.Count;
                s_waypoints = new Vector3[n];
                s_cumDistances = new float[n];
                s_cumDistances[0] = 0f;

                for (int i = 0; i < n; i++)
                {
                    s_waypoints[i] = trackCenterline[i].position;
                    if (i > 0)
                    {
                        s_cumDistances[i] = s_cumDistances[i - 1] + Vector3.Distance(s_waypoints[i], s_waypoints[i - 1]);
                    }
                }

                s_totalTrackLength = s_cumDistances[n - 1] + Vector3.Distance(s_waypoints[0], s_waypoints[n - 1]);
            }
        }

        public float CalculateTrackProgress(Vector3 position)
        {
            if (s_waypoints == null || s_waypoints.Length < 2)
            {
                InitializeCenterline();
                if (s_waypoints == null || s_waypoints.Length < 2) return 0f;
            }

            int n = s_waypoints.Length;
            int bestIdx = m_lastNearestIdx;
            if (bestIdx >= n) bestIdx = 0;
            float bestDistSq = (s_waypoints[bestIdx] - position).sqrMagnitude;

            // Search local window (+- 60 samples, ~75m)
            int window = 60;
            for (int offset = -window; offset <= window; offset++)
            {
                int idx = (m_lastNearestIdx + offset + n) % n;
                float dSq = (s_waypoints[idx] - position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = idx;
                }
            }

            // Global fallback if local error is large (e.g. teleport / respawn)
            if (bestDistSq > 10000f) // > 100m
            {
                for (int i = 0; i < n; i += 10)
                {
                    float dSq = (s_waypoints[i] - position).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }
                for (int i = Mathf.Max(0, bestIdx - 10); i <= Mathf.Min(n - 1, bestIdx + 10); i++)
                {
                    float dSq = (s_waypoints[i] - position).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }
            }

            m_lastNearestIdx = bestIdx;

            // Fractional interpolation between bestIdx and next
            int nextIdx = (bestIdx + 1) % n;
            Vector3 p0 = s_waypoints[bestIdx];
            Vector3 p1 = s_waypoints[nextIdx];
            Vector3 seg = p1 - p0;
            float segLenSq = seg.sqrMagnitude;
            float frac = 0f;
            if (segLenSq > 0.001f)
            {
                frac = Mathf.Clamp01(Vector3.Dot(position - p0, seg) / segLenSq);
            }

            float d0 = s_cumDistances[bestIdx];
            float d1 = (nextIdx == 0) ? s_totalTrackLength : s_cumDistances[nextIdx];
            float currentDist = Mathf.Lerp(d0, d1, frac);

            return Mathf.Clamp01(currentDist / s_totalTrackLength);
        }

        protected override void PostPipelineStageCallback(
            CinemachineVirtualCameraBase vcam,
            CinemachineCore.Stage stage, ref CameraState state, float deltaTime)
        {
            if (stage != CinemachineCore.Stage.Finalize && stage != CinemachineCore.Stage.Aim) return;

            // Resolve target position: prioritize live transform of LookAt target
            Vector3 targetPos = Vector3.zero;
            if (vcam != null && vcam.LookAt != null)
            {
                targetPos = vcam.LookAt.position;
            }
            else if (state.ReferenceLookAt != Vector3.zero)
            {
                targetPos = state.ReferenceLookAt;
            }

            if (targetPos == Vector3.zero) return;

            // Ensure state ReferenceLookAt is kept in sync with actual target position
            state.ReferenceLookAt = targetPos;

            Vector3 camPos = state.RawPosition;
            Vector3 toTarget = targetPos - camPos;
            float distance = toTarget.magnitude;

            // Authentic broadcast camera tracking: aim directly at the vehicle
            if (toTarget.sqrMagnitude > 0.001f)
            {
                state.RawOrientation = Quaternion.LookRotation(toTarget, Vector3.up);
            }

            if (stage == CinemachineCore.Stage.Finalize)
            {
                // If this is the root manager object (e.g. "Le Mans TV Cameras"), do not overwrite child camera shot quality
                int camIdx = (m_cameraIndex >= 0) ? m_cameraIndex : ParseCameraIndex(vcam != null ? vcam.Name : gameObject.name);
                if (camIdx < 0) return;

                // Compute current normalized progress along Circuit de la Sarthe
                m_currentProgress = CalculateTrackProgress(targetPos);

                if (camIdx < Sectors.Length)
                {
                    CameraSector sector = Sectors[camIdx];
                    bool inSector = sector.Contains(m_currentProgress);

                    if (inSector)
                    {
                        m_activeSectorIndex = camIdx;

                        // Calculate position within sector to form a smooth parabolic bell curve
                        float span = sector.outPoint >= sector.inPoint
                            ? (sector.outPoint - sector.inPoint)
                            : (1.0f - sector.inPoint + sector.outPoint);
                        float dFromIn = m_currentProgress >= sector.inPoint
                            ? (m_currentProgress - sector.inPoint)
                            : (1.0f + m_currentProgress - sector.inPoint);
                        float progressInSector = Mathf.Clamp01(dFromIn / Mathf.Max(0.0001f, span));

                        // Peak quality in center of sector (1000 at edge, 1100 at center)
                        float bell = 1.0f - Mathf.Abs(progressInSector - 0.5f) * 2.0f;
                        state.ShotQuality = 1000.0f + bell * 100.0f;

                        // Authentic Broadcast Lens FOV Zooming
                        if (sector.isFixed)
                        {
                            state.Lens.FieldOfView = sector.minFov;
                        }
                        else
                        {
                            // Dynamic telephoto zoom: zoom in when distant, wide when passing by
                            float t = Mathf.Pow(Mathf.Clamp01((distance - 20.0f) / 140.0f), 0.5f);
                            state.Lens.FieldOfView = Mathf.Lerp(sector.maxFov, sector.minFov, t);
                        }
                    }
                    else
                    {
                        // Camera is outside its authentic sector -> fallback distance-based quality
                        // Never use 0.0f so if the car is in a micro-gap or off-track, the closest camera tracks it
                        state.ShotQuality = 1.0f / Mathf.Max(1.0f, distance);
                    }
                }
                else
                {
                    // Fallback for non-indexed cameras
                    state.ShotQuality = 1.0f / Mathf.Max(1.0f, distance);
                }
            }
        }

        private static int ParseCameraIndex(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            int start = name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase);
            if (start < 0) return -1;
            start += 6;
            while (start < name.Length && name[start] == ' ') start++;

            int end = start;
            while (end < name.Length && char.IsDigit(name[end])) end++;

            if (end > start)
            {
                if (int.TryParse(name.Substring(start, end - start), out int result))
                {
                    return result;
                }
            }
            return -1;
        }
    }
}
