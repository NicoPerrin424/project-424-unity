using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Perrinn424
{
    internal static class Drive424SteeringSettings
    {
        const string ModelKey = "Drive424.SteeringTests.DirectRack";
        const string LoggingKey = "Drive424.SteeringTests.ExtraLogging";

        const string FeedbackKey = "Drive424.SteeringTests.UnityFeedback";
        internal static bool UnityFeedback => PlayerPrefs.GetInt(FeedbackKey, 0) == 1;
        internal static bool DirectRack => PlayerPrefs.GetInt(ModelKey, 0) == 1;
        internal static bool ExtraLogging => PlayerPrefs.GetInt(LoggingKey, 0) == 1;
        internal static bool Paired { get; set; }

        internal static void Save(bool direct, bool logging, bool unityFeedback)
        {
            PlayerPrefs.SetInt(ModelKey, direct ? 1 : 0);
            PlayerPrefs.SetInt(LoggingKey, logging ? 1 : 0);
            PlayerPrefs.SetInt(FeedbackKey, unityFeedback ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    internal sealed class Drive424SteeringLog
    {
        const int MaximumRows = 9000;
        const double SampleInterval = .02;
        readonly StringBuilder data = new StringBuilder(1024);
        int rows;
        double nextSample;
        readonly double started = Time.fixedTimeAsDouble;

        internal Drive424SteeringLog()
        {
            data.AppendLine("elapsed_s,model,left_steer_deg,right_steer_deg,rack_load_n,rack_command_m,rack_travel_m,wheel_command");
        }

        internal void Sample(Perrinn424CarController car, float load, float command)
        {
            double elapsed = Time.fixedTimeAsDouble - started;
            if (rows >= MaximumRows || elapsed + 1e-6 < nextSample) return;
            ++rows;
            nextSample = Math.Max(nextSample + SampleInterval, elapsed);
            var rack = car.DirectRack;
            string model = rack != null ? "direct" : car.DirectRackFailed ? "fallback" : "v2";
            data.AppendFormat(CultureInfo.InvariantCulture, "{0:F3},{1},{2:R},{3:R},{4:R},{5:R},{6:R},{7:R}\n",
                elapsed, model, car.wheelState[0].steeringAngle, car.wheelState[1].steeringAngle,
                load, rack?.Command ?? float.NaN, rack?.Travel ?? float.NaN, command);
        }

        internal void Save()
        {
            if (rows == 0) return;
            var path = Path.Combine(Application.persistentDataPath, "steering-test.csv");
            var temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, data.ToString());
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("Could not save the local steering test log.");
            }
        }
    }
}
