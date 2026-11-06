using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.Timing;

namespace Perrinn424
{
    /// <summary>Numeric HUD readouts. The mini dash retains speed, delta and DRS.</summary>
    public class OnboardHudDisplay : VehicleBehaviour
    {
        public Text throttle;
        public Text brake;
        public Text batteryTemperature;
        public Text idealLap;
        public RawImage rearView;

        int throttleId = -1;
        int brakeId = -1;
        int temperatureId = -1;
        float nextRefresh;
        LapTimer timer;

        public override void OnEnableVehicle()
        {
            throttleId = brakeId = temperatureId = -1;
            timer = vehicle.GetComponentInChildren<LapTimer>();
            nextRefresh = 0;
            Set(throttle, "--");
            Set(brake, "--");
            Set(batteryTemperature, "--");
            Set(idealLap, "--:--.---");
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
            Set(idealLap, timer != null ? FormatIdealLap(timer.idealLapTime, timer.sectorCount) : "--:--.---");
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
            return string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                total / 60000, total / 1000 % 60, total % 1000);
        }

        static void Set(Text target, string value)
        {
            if (target != null && target.text != value) target.text = value;
        }
    }
}
