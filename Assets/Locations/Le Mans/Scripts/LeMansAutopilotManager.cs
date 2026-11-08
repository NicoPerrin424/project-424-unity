using System;
using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.Timing;
using Perrinn424.AutopilotSystem;

namespace Perrinn424.LeMans
{
    /// <summary>
    /// Autonomous Multi-Lap Controller for Le Mans (Circuit de la Sarthe).
    /// Orchestrates end-to-end pit-out, 2-lap circuit racing, pit-in, and 10-second pit stop dwell.
    /// Supports manual-only activation via Q key so the player has full driving control by default.
    ///
    /// State Sequence:
    /// 0. Idle:       Manual driving mode. Autopilot is OFF. Press [Q] to engage.
    /// 1. PitExit:    Launches from Pit Box (Z=1360m) under 80 km/h limiter, merges onto circuit past Dunlop.
    /// 2. TrackLap1:  Full race pace around Circuit de la Sarthe. Crosses Start/Finish line.
    /// 3. TrackLap2:  Full race pace Lap 2. Diverges at pit entry before Ford chicanes.
    /// 4. PitIn:      Enters pit lane (80 km/h limiter engaged at Z=926m), decelerates to Pit Box (Z=1360m).
    /// 5. PitStop:    Holds 100% brakes stationary for exactly 10.0 seconds.
    /// 6. Repeats:    Launches back out via PitExit.
    /// </summary>
    public class LeMansAutopilotManager : VehicleBehaviour
    {
        public enum AutopilotState
        {
            Idle,
            PitExit,
            TrackLap1,
            TrackLap2,
            PitIn,
            PitStop
        }

        [Header("Recorded Trajectories")]
        [Tooltip("Full 13.6 km race lap on fast lane")]
        public RecordedLap trackLap;

        [Tooltip("Pit exit trajectory from pit box to Dunlop merge")]
        public RecordedLap pitExitLap;

        [Tooltip("Pit in trajectory from track divergence to pit box stop")]
        public RecordedLap pitInLap;

        [Header("Sequence Parameters")]
        [Tooltip("Run continuous racing laps indefinitely without entering the pit lane ('latih terus')")]
        public bool continuousLaps = true;

        [Tooltip("Number of laps to complete before entering pit lane (only when continuousLaps is false)")]
        public int targetLaps = 2;

        [Tooltip("Stationary dwell duration in pit box (seconds)")]
        public float pitStopDuration = 10.0f;

        [Tooltip("Opt in to autonomous evaluation. Leave disabled for the original Q-to-toggle controls.")]
        public bool autoEngageFromPit = false;

        [Tooltip("Display broadcast HUD banner showing autopilot mode and pit stop timer")]
        public bool showHUD = false;

        [Header("Runtime State")]
        [SerializeField]
        private AutopilotState m_currentState = AutopilotState.Idle;
        public AutopilotState CurrentState => m_currentState;

        [SerializeField]
        private int m_completedLaps = 0;
        public int CompletedLaps => m_completedLaps;

        [SerializeField]
        private float m_pitStopTimer = 0.0f;
        public float PitStopTimer => m_pitStopTimer;

        // Component References
        private Perrinn424CarController m_carController;
        private Autopilot m_autopilot;
        private LeMansPitLimiter m_pitLimiter;
        private LapTimer m_lapTimer;
        private bool m_pendingAutoEngage = false;
        private bool m_isTransitioning = false;
        private bool m_sessionReferenceSelected;

        // Drive 424 owns the verified track reference, including an explicit absence.
        // Pit trajectories remain manoeuvres; they must not replace the manual-driving reference.
        public void SetSessionReference(RecordedLap reference)
        {
            m_sessionReferenceSelected = true;
            trackLap = reference;
            m_pendingAutoEngage = false;
            m_currentState = AutopilotState.Idle;
            if (m_pitLimiter != null) m_pitLimiter.ClearOverride();
        }

        // Dunlop Merge Coordinates: Past Dunlop chicane on straight before Tertre Rouge (Z >= 2020m, X >= 310m)
        // Perfectly matches the end of pitExitLap (Z=2032.7m, X=325.7m) with trackLap (dist=0.62m, yaw=1.07 deg).
        private const float DunlopMergeZ = 2020.0f;
        private const float DunlopMergeX = 310.0f;

        // Pit Entry Divergence Coordinates (before Ford chicane):
        private const float PitEntryDivergenceZMin = 480.0f;
        private const float PitEntryDivergenceZMax = 650.0f;
        private const float PitEntryDivergenceXMax = -35.0f;

        // Pit Box Target Coordinates:
        private const float PitBoxZMin = 1357.0f;
        private const float PitBoxZMax = 1365.0f;

        private void SetAutopilotActive(bool active)
        {
            if (m_autopilot.IsOn != active) m_autopilot.ToggleStatus();
        }

        private static bool IsLeMansScene()
        {
            string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (string.IsNullOrEmpty(sceneName)) return false;
            return sceneName.IndexOf("Le Mans", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public override void OnEnableVehicle()
        {
            try
            {
                if (!IsLeMansScene())
                {
                    enabled = false;
                    return;
                }

                m_carController = vehicle as Perrinn424CarController;
                m_autopilot = GetComponentInChildren<Autopilot>();
                m_pitLimiter = GetComponent<LeMansPitLimiter>();
                m_lapTimer = FindObjectOfType<LapTimer>();

                if (m_lapTimer != null)
                {
                    m_lapTimer.onLap -= HandleLapCompleted;
                    m_lapTimer.onLap += HandleLapCompleted;
                }

                if (m_autopilot != null)
                {
                    m_autopilot.OnStatusChanged -= HandleAutopilotStatusChanged;
                    m_autopilot.OnStatusChanged += HandleAutopilotStatusChanged;
                }

                InitializeStartingState();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[LeMansAutopilotManager] Exception in OnEnableVehicle: {ex.Message}");
            }
        }

        public override void OnDisableVehicle()
        {
            if (m_lapTimer != null)
            {
                m_lapTimer.onLap -= HandleLapCompleted;
            }

            if (m_autopilot != null)
            {
                m_autopilot.OnStatusChanged -= HandleAutopilotStatusChanged;
            }
        }

        private void InitializeStartingState()
        {
            if (m_sessionReferenceSelected)
            {
                SetSessionReference(trackLap);
                if (m_autopilot != null) m_autopilot.SelectReference(trackLap);
                return;
            }
            Vector3 pos = vehicle.transform.position;
            bool inPit = LeMansPitLimiter.IsInsidePitLane(pos);

            m_completedLaps = 0;
            m_pitStopTimer = 0.0f;

            if (inPit)
            {
                if (m_autopilot != null && pitExitLap != null && pitExitLap.samples != null && pitExitLap.samples.Count > 0)
                {
                    m_autopilot.SelectReference(pitExitLap);
                }

                if (autoEngageFromPit)
                {
                    if (m_pitLimiter != null)
                    {
                        m_pitLimiter.SetLimiter(true);
                    }
                    m_currentState = AutopilotState.PitExit;
                    m_pendingAutoEngage = true;
                }
                else
                {
                    if (m_pitLimiter != null)
                    {
                        m_pitLimiter.ClearOverride();
                    }
                    m_currentState = AutopilotState.Idle;
                    m_pendingAutoEngage = false;
                }
            }
            else
            {
                if (m_autopilot != null && trackLap != null && trackLap.samples != null && trackLap.samples.Count > 0)
                {
                    m_autopilot.SelectReference(trackLap);
                }

                if (m_pitLimiter != null)
                {
                    m_pitLimiter.ClearOverride();
                }

                if (autoEngageFromPit)
                {
                    m_currentState = AutopilotState.TrackLap1;
                    m_pendingAutoEngage = true;
                }
                else
                {
                    m_currentState = AutopilotState.Idle;
                    m_pendingAutoEngage = false;
                }
            }

            // Guarantee autopilot is turned off on start when autoEngageFromPit is false
            if (!autoEngageFromPit && m_autopilot != null && m_autopilot.IsOn)
            {
                SetAutopilotActive(false);
            }

            Debug.Log($"[LeMansAutopilotManager] Initialized in {(inPit ? "Pit Lane" : "Race Track")}. State: {m_currentState}, AutoEngage: {autoEngageFromPit}");
        }

        public override void UpdateVehicle()
        {
            if (!IsLeMansScene() || m_carController == null) return;
            if (m_sessionReferenceSelected && trackLap == null) return;

            // Handle initial auto-engagement when spawned in pit box
            if (m_pendingAutoEngage)
            {
                m_pendingAutoEngage = false;
                if (autoEngageFromPit && m_autopilot != null && !m_autopilot.IsOn)
                {
                    Vector3 currentPos = vehicle.transform.position;
                    bool currentlyInPit = LeMansPitLimiter.IsInsidePitLane(currentPos);
                    RecordedLap startLap = currentlyInPit ? pitExitLap : trackLap;
                    if (startLap != null && startLap.samples != null && startLap.samples.Count > 0 && m_autopilot.recordedLap != startLap)
                    {
                        m_autopilot.SelectReference(startLap);
                    }
                    SetAutopilotActive(true);
                }
            }

            Vector3 pos = vehicle.transform.position;

            // When autopilot is NOT running and not in pit stop dwell:
            if ((m_autopilot == null || !m_autopilot.IsOn) && m_currentState != AutopilotState.PitStop)
            {
                // In manual driving mode (Idle):
                if (m_currentState == AutopilotState.Idle)
                {
                    // In manual Idle mode, keep reference lap primed so if the player presses [Q],
                    // autopilot immediately has the right trajectory.
                    bool inPit = LeMansPitLimiter.IsInsidePitLane(pos);
                    RecordedLap desiredLap = inPit && !m_sessionReferenceSelected ? pitExitLap : trackLap;
                    if (m_autopilot != null && desiredLap != null && desiredLap.samples != null && desiredLap.samples.Count > 0 && m_autopilot.recordedLap != desiredLap)
                    {
                        m_autopilot.SelectReference(desiredLap);
                    }

                    return;
                }

                // Respect disengagement and the original controller's safety checks.
                m_currentState = AutopilotState.Idle;
                return;
            }

            float speed = vehicle.speed;

            switch (m_currentState)
            {
                case AutopilotState.PitExit:
                    UpdatePitExit(pos);
                    break;

                case AutopilotState.TrackLap1:
                    UpdateTrackLap1();
                    break;

                case AutopilotState.TrackLap2:
                    UpdateTrackLap2(pos);
                    break;

                case AutopilotState.PitIn:
                    UpdatePitIn(pos, speed);
                    break;

                case AutopilotState.PitStop:
                    UpdatePitStop();
                    break;
            }
        }

        private void UpdatePitExit(Vector3 pos)
        {
            // Pit Limiter: Active until passing green traffic light at Z = 1453m
            if (pos.z <= LeMansPitLimiter.PitExitZ)
            {
                if (m_pitLimiter != null && !m_pitLimiter.pitLimiterActive)
                {
                    m_pitLimiter.SetLimiter(true);
                }
            }
            else
            {
                // Crossing pit exit line: release limiter to accelerate freely
                if (m_pitLimiter != null && m_pitLimiter.pitLimiterActive)
                {
                    m_pitLimiter.SetLimiter(false);
                }
            }

            // Check merge onto circuit after Dunlop chicane on straight before Tertre Rouge (Z >= 2020m, X >= 310m):
            bool atMerge = (pos.z >= DunlopMergeZ && pos.x >= DunlopMergeX);
            if (!atMerge && m_autopilot != null && m_autopilot.ReferenceSample.position.z >= DunlopMergeZ && m_autopilot.ReferenceSample.position.x >= DunlopMergeX)
            {
                atMerge = true;
            }

            if (atMerge)
            {
                TransitionToState(AutopilotState.TrackLap1);
            }
        }

        private void UpdateTrackLap1()
        {
            if (m_pitLimiter != null && m_pitLimiter.pitLimiterActive)
            {
                m_pitLimiter.SetLimiter(false);
            }

            // If continuous laps is disabled, monitor position nearing Ford chicane for pit entry
            if (!continuousLaps && m_completedLaps >= targetLaps - 1)
            {
                Vector3 pos = vehicle.transform.position;
                if (pos.z >= PitEntryDivergenceZMin && pos.z <= PitEntryDivergenceZMax && pos.x <= PitEntryDivergenceXMax)
                {
                    TransitionToState(AutopilotState.PitIn);
                }
            }
        }

        private void UpdateTrackLap2(Vector3 pos)
        {
            if (m_pitLimiter != null && m_pitLimiter.pitLimiterActive)
            {
                m_pitLimiter.SetLimiter(false);
            }

            // Lap 2: If continuous laps is disabled, monitor pit entry divergence
            if (!continuousLaps)
            {
                if (pos.z >= PitEntryDivergenceZMin && pos.z <= PitEntryDivergenceZMax && pos.x <= PitEntryDivergenceXMax)
                {
                    TransitionToState(AutopilotState.PitIn);
                }
            }
        }

        private void UpdatePitIn(Vector3 pos, float speed)
        {
            // Engage Pit Limiter strictly past the pit entry line
            if (pos.z >= LeMansPitLimiter.PitEntryZ)
            {
                if (m_pitLimiter != null && !m_pitLimiter.pitLimiterActive)
                {
                    m_pitLimiter.SetLimiter(true);
                }
            }

            // Detect arrival at Pit Box:
            if (pos.z >= PitBoxZMin && pos.z <= PitBoxZMax && speed < 2.5f)
            {
                TransitionToState(AutopilotState.PitStop);
            }
        }

        private void UpdatePitStop()
        {
            // Apply 100% mechanical brakes and clamp throttle to 0
            vehicle.data.Set(Channel.Custom, Perrinn424Data.EnableProcessedInput, 1);
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputThrottlePosition, 0);
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputBrakePosition, 10000);
            vehicle.data.Set(Channel.Custom, Perrinn424Data.InputSteerAngle, 0);

            m_pitStopTimer += Time.deltaTime;

            if (m_pitStopTimer >= pitStopDuration)
            {
                TransitionToState(AutopilotState.PitExit);
                if (m_autopilot != null && !m_autopilot.IsOn)
                {
                    SetAutopilotActive(true);
                }
            }
        }

        public void TransitionToState(AutopilotState newState)
        {
            if (m_sessionReferenceSelected && trackLap == null) return;
            if (m_isTransitioning) return;
            m_isTransitioning = true;

            try
            {
                m_currentState = newState;
                Debug.Log($"[LeMansAutopilotManager] Transitioning to state: {newState}");

                switch (newState)
                {
                    case AutopilotState.PitExit:
                        m_pitStopTimer = 0.0f;
                        m_completedLaps = 0;
                        if (m_pitLimiter != null) m_pitLimiter.SetLimiter(true);
                        if (m_autopilot != null && pitExitLap != null && m_autopilot.recordedLap != pitExitLap)
                        {
                            m_autopilot.SelectReference(pitExitLap);
                        }
                        if (m_autopilot != null && !m_autopilot.IsOn)
                        {
                            SetAutopilotActive(true);
                        }
                        break;

                    case AutopilotState.TrackLap1:
                        if (m_pitLimiter != null) m_pitLimiter.SetLimiter(false);
                        if (m_autopilot != null && trackLap != null && m_autopilot.recordedLap != trackLap)
                        {
                            m_autopilot.SelectReference(trackLap);
                        }
                        if (m_autopilot != null && !m_autopilot.IsOn)
                        {
                            SetAutopilotActive(true);
                        }
                        break;

                    case AutopilotState.TrackLap2:
                        m_completedLaps = 1;
                        if (m_pitLimiter != null) m_pitLimiter.SetLimiter(false);
                        if (m_autopilot != null && trackLap != null && m_autopilot.recordedLap != trackLap)
                        {
                            m_autopilot.SelectReference(trackLap);
                        }
                        if (m_autopilot != null && !m_autopilot.IsOn)
                        {
                            SetAutopilotActive(true);
                        }
                        break;

                    case AutopilotState.PitIn:
                        if (m_autopilot != null && pitInLap != null && m_autopilot.recordedLap != pitInLap)
                        {
                            m_autopilot.SelectReference(pitInLap);
                        }
                        if (m_autopilot != null && !m_autopilot.IsOn)
                        {
                            SetAutopilotActive(true);
                        }
                        break;

                    case AutopilotState.PitStop:
                        m_pitStopTimer = 0.0f;
                        // In pit stop, temporarily disengage autopilot steering/throttle input so mechanical brake clamp operates
                        if (m_autopilot != null && m_autopilot.IsOn)
                        {
                            SetAutopilotActive(false);
                        }
                        break;

                    case AutopilotState.Idle:
                        if (m_pitLimiter != null) m_pitLimiter.ClearOverride();
                        break;
                }
            }
            finally
            {
                m_isTransitioning = false;
            }
        }

        private void HandleLapCompleted(float lapTime, bool valid, float[] sectors, bool[] validSectors)
        {
            m_completedLaps++;
            Debug.Log($"[LeMansAutopilotManager] Lap {m_completedLaps} registered: {lapTime:F2}s");

            // When in manual driving mode, never hijack control into autopilot
            if (m_currentState == AutopilotState.Idle)
            {
                return;
            }

            if (continuousLaps)
            {
                // In continuous mode, continue racing indefinitely on trackLap
                Debug.Log("[LeMansAutopilotManager] Continuous mode active: keeping vehicle on trackLap.");
                if (m_currentState != AutopilotState.TrackLap1 && m_currentState != AutopilotState.TrackLap2)
                {
                    TransitionToState(AutopilotState.TrackLap1);
                }
                return;
            }

            // Multi-lap sequence: Lap 1 complete -> enter Lap 2. Lap 2 complete -> transition handled towards pit in.
            if (m_currentState == AutopilotState.TrackLap1 && m_completedLaps < targetLaps)
            {
                TransitionToState(AutopilotState.TrackLap2);
            }
        }

        private void HandleAutopilotStatusChanged(bool isOn)
        {
            if (m_isTransitioning) return;

            if (isOn)
            {
                // Engaged autopilot (e.g. via Q key or autoEngage)
                EngageAutopilotFromCurrentPosition();
            }
            else
            {
                // Autopilot was turned off - switch to manual driving (Idle) unless in active pit stop dwell
                if (m_currentState != AutopilotState.PitStop)
                {
                    m_currentState = AutopilotState.Idle;
                    Debug.Log("[LeMansAutopilotManager] Autopilot disengaged. Switched to manual driving (Idle).");
                }
            }
        }

        private void EngageAutopilotFromCurrentPosition()
        {
            Vector3 pos = vehicle.transform.position;
            bool inPit = LeMansPitLimiter.IsInsidePitLane(pos);

            if (inPit)
            {
                TransitionToState(AutopilotState.PitExit);
            }
            else if (m_completedLaps >= targetLaps - 1 && pos.z >= PitEntryDivergenceZMin && pos.z <= PitEntryDivergenceZMax && pos.x <= PitEntryDivergenceXMax)
            {
                TransitionToState(AutopilotState.PitIn);
            }
            else
            {
                AutopilotState lapState = (m_completedLaps >= 1) ? AutopilotState.TrackLap2 : AutopilotState.TrackLap1;
                TransitionToState(lapState);
            }
        }

        private void OnGUI()
        {
            if (!showHUD) return; // Autopilot text HUD disabled per user preference

            // Only display when autopilot is actively controlling the car or in pit stop service
            bool isAutopilotOn = (m_autopilot != null && m_autopilot.IsOn) || m_currentState == AutopilotState.PitStop;
            if (!isAutopilotOn || m_currentState == AutopilotState.Idle) return;

            // Compact, non-intrusive broadcast telemetry pill
            int width = 270;
            int height = 26;
            int x = (Screen.width - width) / 2;
            int y = (m_pitLimiter != null && m_pitLimiter.pitLimiterActive) ? 98 : 36;

            string statusText;
            Color accentColor;

            switch (m_currentState)
            {
                case AutopilotState.PitExit:
                    bool inLimiter = vehicle.transform.position.z <= LeMansPitLimiter.PitExitZ;
                    statusText = inLimiter ? "AUTOPILOT • PIT EXIT (80 KM/H)" : "AUTOPILOT • MERGING ONTO TRACK";
                    accentColor = inLimiter ? new Color(0.2f, 0.9f, 0.95f) : new Color(0.3f, 1.0f, 0.5f);
                    break;

                case AutopilotState.TrackLap1:
                    statusText = "AUTOPILOT • LAP 1 / 2 (RACE PACE)";
                    accentColor = new Color(0.25f, 0.95f, 0.35f);
                    break;

                case AutopilotState.TrackLap2:
                    statusText = "AUTOPILOT • LAP 2 / 2 (PITTING SOON)";
                    accentColor = new Color(1.0f, 0.85f, 0.2f);
                    break;

                case AutopilotState.PitIn:
                    bool inPitZone = vehicle.transform.position.z >= LeMansPitLimiter.PitEntryZ;
                    statusText = inPitZone ? "AUTOPILOT • PIT LANE (80 KM/H)" : "AUTOPILOT • PIT ENTRY APPROACH";
                    accentColor = new Color(1.0f, 0.55f, 0.1f);
                    break;

                case AutopilotState.PitStop:
                    float remaining = Mathf.Max(0.0f, pitStopDuration - m_pitStopTimer);
                    statusText = $"AUTOPILOT • SERVICE ({remaining:F1}s / {pitStopDuration:F0}s)";
                    accentColor = new Color(1.0f, 0.25f, 0.25f);
                    break;

                default:
                    return;
            }

            // Dark semi-transparent background
            Color prevBg = GUI.backgroundColor;
            Color prevColor = GUI.color;

            GUI.color = new Color(0.04f, 0.05f, 0.08f, 0.90f);
            GUI.Box(new Rect(x, y, width, height), GUIContent.none);

            // Left status indicator bar
            GUI.color = accentColor;
            GUI.DrawTexture(new Rect(x, y, 4, height), Texture2D.whiteTexture);

            // Label text
            GUIStyle labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            labelStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(x + 6, y, width - 8, height), statusText, labelStyle);

            GUI.color = prevColor;
            GUI.backgroundColor = prevBg;
        }
    }
}
