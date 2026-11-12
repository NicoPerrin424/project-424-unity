using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Perrinn424
{
    internal static class Drive424SteeringSettings
    {
        const string LoggingKey = "Drive424.SteeringTests.ExtraLogging";

        const string FeedbackKey = "Drive424.SteeringTests.UnityFeedback";
        internal static bool UnityFeedback => PlayerPrefs.GetInt(FeedbackKey, 0) == 1;
        internal static bool DirectRack { get; private set; }
        internal static bool ExtraLogging => PlayerPrefs.GetInt(LoggingKey, 0) == 1;
        internal static int Revision { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSteeringModel() => DirectRack = false;

        internal static void Save(bool direct, bool logging, bool unityFeedback)
        {
            DirectRack = direct;
            PlayerPrefs.SetInt(LoggingKey, logging ? 1 : 0);
            PlayerPrefs.SetInt(FeedbackKey, unityFeedback ? 1 : 0);
            PlayerPrefs.Save();
            ++Revision;
        }
    }

    internal sealed class Drive424SteeringLog
    {
        const int MaximumRows = 9000;
        const int RowsPerWrite = 50;
        const double SampleInterval = .02;
        readonly StringBuilder pending = new StringBuilder(4096);
        readonly string path;
        readonly string feedback;
        readonly double started = Time.fixedTimeAsDouble;
        Task write = Task.CompletedTask;
        volatile bool failed;
        int rows, pendingRows;
        double nextSample;

        internal string Status => failed ? "Log error" : rows >= MaximumRows ? "Log saved" : "Log on";

        internal Drive424SteeringLog(bool direct, bool unityFeedback)
        {
            feedback = unityFeedback ? "unity_test" : "standard";
            string time = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string model = direct ? "direct" : "v2";
            path = Path.Combine(Application.persistentDataPath, $"steering-test-{time}-{model}-{Guid.NewGuid():N}.csv");
            pending.AppendLine("elapsed_s,model,left_steer_deg,right_steer_deg,rack_load_n,rack_command_m,rack_travel_m,wheel_command,speed_kmh,ffb_profile");
        }

        internal void Sample(Perrinn424CarController car, float load, float command)
        {
            double elapsed = Time.fixedTimeAsDouble - started;
            if (failed || rows >= MaximumRows || elapsed + 1e-6 < nextSample) return;
            ++rows;
            ++pendingRows;
            nextSample = Math.Max(nextSample + SampleInterval, elapsed);
            var rack = car.DirectRack;
            string model = rack != null ? "direct" : car.DirectRackFailed ? "fallback" : "v2";
            pending.AppendFormat(CultureInfo.InvariantCulture, "{0:F3},{1},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R},{8:R},{9}\n",
                elapsed, model, car.wheelState[0].steeringAngle, car.wheelState[1].steeringAngle,
                load, rack?.Command ?? float.NaN, rack?.Travel ?? float.NaN, command, car.speed * 3.6f, feedback);
            if (rows == 1 || rows == MaximumRows || pendingRows >= RowsPerWrite)
                Flush(rows == MaximumRows);
        }

        void Flush(bool final)
        {
            if (failed || pendingRows == 0 || (!final && !write.IsCompleted)) return;
            string batch = pending.ToString();
            pending.Clear();
            pendingRows = 0;
            // Serialize batches so a fast mode change cannot race a previous write.
            write = write.ContinueWith(_ => Append(batch), TaskScheduler.Default);
        }

        void Append(string batch)
        {
            if (failed) return;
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
