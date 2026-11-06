using System;
using System.Collections.Generic;
using System.Globalization;
using Perrinn424.AutopilotSystem;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424
{
    /// <summary>Numeric HUD readouts. The mini dash retains speed, delta and DRS.</summary>
    public class OnboardHudDisplay : VehicleBehaviour
    {
        public Text headsetLevel;
        public Text headsetLevelUnit;
        public Text throttle;
        public Text brake;
        public Text batteryTemperature;
        public Text framesPerSecond;
        public Text referenceLap;
        public Text recordedDate;
        public Text idealLap;
        public RawImage rearView;

        int throttleId = -1;
        int brakeId = -1;
        int temperatureId = -1;
        float nextRefresh;
        float nextReferenceRefresh;
        LapTimer timer;
        BaseAutopilot reference;
        FPSCounter fpsCounter;
        readonly List<XRNodeState> trackingNodes = new List<XRNodeState>();
        static readonly Color LevelColour = new Color32(105, 230, 161, 255);
        static readonly Color TiltedColour = new Color32(255, 194, 107, 255);
        static readonly Color UnavailableColour = new Color32(167, 176, 184, 255);

        public override void OnEnableVehicle()
        {
            throttleId = brakeId = temperatureId = -1;
            timer = FindTimingSource();
            reference = vehicle.GetComponentInChildren<BaseAutopilot>();
            fpsCounter = new FPSCounter();
            nextRefresh = 0;
            nextReferenceRefresh = 0;
            SetHeadsetLevel(float.NaN);
            Set(throttle, "--");
            Set(brake, "--");
            Set(batteryTemperature, "--");
            Set(idealLap, "--:--.---");
            Set(framesPerSecond, "--");
            RefreshReference();
        }

        void Update()
        {
            // Tracking remains live while the vehicle or simulation is paused.
            RefreshHeadsetLevel();
            // Count rendered updates using unscaled time, as the original FPS display did.
            if (fpsCounter == null) return;
            fpsCounter.Update();
            Set(framesPerSecond, fpsCounter.Current > 0 ? fpsCounter.Current.ToString("0", CultureInfo.InvariantCulture) : "--");
            // Both branches expose the selected recording's metadata, but only the
            // Le Mans Autopilot has a reference-change event. Poll it on unscaled
            // time so the display also stays current while physics is paused.
            if (Time.unscaledTime >= nextReferenceRefresh)
            {
                nextReferenceRefresh = Time.unscaledTime + .25f;
                RefreshReference();
                if (timer == null || !timer.isActiveAndEnabled) timer = FindTimingSource();
                Set(idealLap, timer != null ? FormatIdealLap(timer.idealLapTime, timer.sectorCount) : "--:--.---");
            }
        }

        void RefreshHeadsetLevel()
        {
            if (headsetLevel == null) return;
            float degrees = float.NaN;
            if (XRSettings.enabled && XRSettings.isDeviceActive)
            {
                InputTracking.GetNodeStates(trackingNodes);
                foreach (var node in trackingNodes)
                {
                    if (node.nodeType != XRNode.CenterEye || !node.tracked) continue;
                    if (node.TryGetRotation(out Quaternion rotation)) degrees = CalculateHeadsetTilt(rotation);
                    break;
                }
            }
            SetHeadsetLevel(degrees);
        }

        void SetHeadsetLevel(float degrees)
        {
            bool available = !float.IsNaN(degrees) && !float.IsInfinity(degrees);
            Color colour = !available ? UnavailableColour : degrees <= 1f ? LevelColour : TiltedColour;
            Set(headsetLevel, FormatHeadsetTilt(degrees));
            if (headsetLevel != null) headsetLevel.color = colour;
            if (headsetLevelUnit != null) headsetLevelUnit.color = colour;
        }

        public static float CalculateHeadsetTilt(Quaternion trackingRotation)
        {
            // Raw tracking space is gravity-aligned. Camera/car rotations and the H-key
            // recenter offset must not become the reference for a physical level reading.
            // Head-up tilt combines pitch and roll, while ignoring heading (yaw).
            return Vector3.Angle(trackingRotation * Vector3.up, Vector3.up);
        }

        public static string FormatHeadsetTilt(float degrees)
        {
            return float.IsNaN(degrees) || float.IsInfinity(degrees)
                ? "--" : degrees.ToString("0", CultureInfo.InvariantCulture);
        }

        public LapTimer FindTimingSource()
        {
            // Timing gates and their LapTimer belong to the track, outside the car.
            var owner = vehicle != null ? vehicle : GetComponentInParent<VehicleBase>();
            if (owner == null) return null;
            var local = owner.GetComponentInChildren<LapTimer>();
            if (local != null && local.isActiveAndEnabled) return local;

            LapTimer sameScene = null;
            int sameSceneCount = 0;
            var timers = FindObjectsOfType<LapTimer>();
            foreach (var candidate in timers)
            {
                if (!candidate.isActiveAndEnabled || candidate.gameObject.scene != owner.gameObject.scene) continue;
                sameScene = candidate;
                ++sameSceneCount;
            }
            if (sameSceneCount == 1) return sameScene;
            // A separately loaded track scene may own the only active timer.
            LapTimer onlyActive = null;
            int activeCount = 0;
            foreach (var candidate in timers)
            {
                if (!candidate.isActiveAndEnabled) continue;
                onlyActive = candidate;
                ++activeCount;
            }
            return sameSceneCount == 0 && activeCount == 1 ? onlyActive : null;
        }

        void RefreshReference()
        {
            if (reference == null || reference is Autopilot autopilot && autopilot.recordedLap == null)
            {
                Set(referenceLap, "--:--.---");
                Set(recordedDate, "--");
                return;
            }
            Set(referenceLap, FormatReferenceLap(reference.Duration));
            Set(recordedDate, FormatRecordedDate(reference.Timestamp));
        }

        public override void UpdateAfterFixedUpdate()
        {
            if (Time.time < nextRefresh) return;
            nextRefresh = Time.time + .05f;
            if (throttleId < 0) throttleId = vehicle.telemetry.GetChannelIndex("Throttle");
            if (brakeId < 0) brakeId = vehicle.telemetry.GetChannelIndex("Brake");
            if (temperatureId < 0) temperatureId = vehicle.telemetry.GetChannelIndex("BatteryTemperature");
            var values = vehicle.telemetry.latest.values;
            Set(throttle, FormatReading(Read(values, throttleId), true));
            Set(brake, FormatReading(Read(values, brakeId), true));
            Set(batteryTemperature, FormatReading(Read(values, temperatureId), false));
        }

        static float Read(float[] values, int index)
        {
            return values != null && index >= 0 && index < values.Length ? values[index] : float.NaN;
        }

        public static string FormatReading(float value, bool percent)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "--";
            return (percent ? Mathf.Clamp01(value) * 100 : value)
                .ToString(percent ? "0" : "0.0", CultureInfo.InvariantCulture);
        }

        public static string FormatIdealLap(LapTime lap, int sectors)
        {
            // A partial set of sectors is not a complete ideal lap.
            if (sectors <= 0 || lap.sectorCount != sectors) return "--:--.---";
            long total = 0;
            foreach (int milliseconds in lap.sectorMs)
            {
                if (milliseconds <= 0) return "--:--.---";
                total += milliseconds;
            }
            return FormatMilliseconds(total);
        }

        public static string FormatReferenceLap(float seconds)
        {
            double milliseconds = Math.Round((double)seconds * 1000);
            if (double.IsNaN(milliseconds) || double.IsInfinity(milliseconds) || milliseconds <= 0 || milliseconds >= long.MaxValue) return "--:--.---";
            return FormatMilliseconds((long)milliseconds);
        }

        public static string FormatRecordedDate(long timestamp)
        {
            if (timestamp <= 0) return "--";
            try { return DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
            catch (ArgumentOutOfRangeException) { return "--"; }
        }

        static string FormatMilliseconds(long total)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                total / 60000, total / 1000 % 60, total % 1000);
        }

        static void Set(Text target, string value)
        {
            if (target != null && target.text != value) target.text = value;
        }
    }
}
