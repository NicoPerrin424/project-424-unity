using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn424
{
    internal enum Drive424SteeringModel { V2, DirectRack, DirectRack65, DirectRack8, DirectRack16, KinematicLoadTransfer }

    internal sealed class Drive424SteeringLog
    {
        const int RowsPerWrite = 250;
        const int MaximumPendingRows = 500;
        const double SampleInterval = .004;

        readonly StringBuilder pending = new StringBuilder(4096);
        readonly string path;
        readonly double started = Time.fixedTimeAsDouble;
        Task write = Task.CompletedTask;
        volatile bool failed;
        int rows, pendingRows;
        double nextSample;

        internal bool Failed => failed;

        internal Drive424SteeringLog()
        {
            string time = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            path = Path.Combine(Application.persistentDataPath, $"steering-test-{time}-{Guid.NewGuid():N}.csv");
            pending.AppendLine("elapsed_s,model,left_steer_deg,right_steer_deg,rack_load_n,rack_command_m,rack_travel_m,wheel_command,speed_kmh,ffb_profile,test_lap,lap_elapsed_s,lap_distance_m,rack_spring_n,rack_damper_n,road_rack_n,rack_stiffness_n_per_m,left_kerb,right_kerb,track_grip_pct");
        }

        internal void Sample(Perrinn424CarController car, int lap, Drive424SteeringModel model, double lapElapsed,
            float rackLoad, float wheelCommand, bool unityFeedback, float gripPercent)
        {
            double elapsed = Time.fixedTimeAsDouble - started;
            if (failed || elapsed + 1e-6 < nextSample) return;
            nextSample = Math.Max(nextSample + SampleInterval, elapsed);
            var rack = car.DirectRack;
            string mode = model switch
            {
                Drive424SteeringModel.DirectRack => "direct",
                Drive424SteeringModel.DirectRack65 => "direct_cad_inertia_6_5mn_per_m",
                Drive424SteeringModel.DirectRack8 => "direct_cad_inertia_8mn_per_m",
                Drive424SteeringModel.DirectRack16 => "direct_cad_inertia_16mn_per_m",
                Drive424SteeringModel.KinematicLoadTransfer => "kinematic_load_transfer",
                _ => "v2"
            };
            pending.AppendFormat(CultureInfo.InvariantCulture,
                "{0:F3},{1},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9},{10},{11:F3},{12:R},{13:R},{14:R},{15:R},{16:R},{17},{18},{19:0.#}\n",
                elapsed, mode, car.wheelState[0].steeringAngle, car.wheelState[1].steeringAngle,
                rackLoad, rack?.Command ?? float.NaN, rack?.Travel ?? float.NaN, wheelCommand,
                car.speed * 3.6f, unityFeedback ? "unity_test" : "standard", lap, lapElapsed,
                car.telemetry.latest.distance, rack?.SpringReaction ?? float.NaN, rack?.DampingReaction ?? float.NaN,
                rack == null ? rackLoad : rack.LeftRackContribution + rack.RightRackContribution, rack?.Stiffness ?? float.NaN,
                OnKerb(car.wheelState[0]) ? 1 : 0, OnKerb(car.wheelState[1]) ? 1 : 0, gripPercent);
            ++rows;
            ++pendingRows;
            if (rows == 1 || pendingRows >= RowsPerWrite) Flush(false);
            if (pendingRows >= MaximumPendingRows)
            {
                Flush(true);
                failed = true;
                Debug.LogWarning("Steering test log could not keep up with sampling.");
            }
        }

        static bool OnKerb(VehicleBase.WheelState wheel)
        {
            var collider = wheel.lastGroundHit.collider;
            if (!wheel.grounded || !collider) return false;
            string name = collider.name;
            return name.IndexOf("kerb", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("curb", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Flush(bool final)
        {
            if (pendingRows == 0 || (!final && !write.IsCompleted)) return;
            string batch = pending.ToString();
            pending.Clear();
            pendingRows = 0;
            write = write.ContinueWith(_ => Append(batch), TaskScheduler.Default);
        }

        void Append(string batch)
        {
            try
            {
                File.AppendAllText(path, batch);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                failed = true;
                Debug.LogWarning($"Could not write the steering test log. {error.Message}");
            }
        }

        internal void Close(bool shuttingDown = false)
        {
            Flush(true);
            if (shuttingDown) write.Wait(100);
        }
    }
}
