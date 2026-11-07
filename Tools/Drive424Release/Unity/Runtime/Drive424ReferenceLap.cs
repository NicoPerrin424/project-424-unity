using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Perrinn424.AutopilotSystem;
using Perrinn424.TelemetryLapSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    public static class Drive424ReferenceLap
    {
        [Serializable] class Header { public int schemaVersion, stride; public TelemetryLapMetadata recording; }
        public static RecordedLap Read(string path, string hash, Drive424LapSession session)
        {
            if (session == null || !File.Exists(path) || new FileInfo(path).Length > 16 * 1024 * 1024 + 8192)
                throw new InvalidDataException("Reference unavailable.");
            byte[] bytes = File.ReadAllBytes(path);
            using (var sha = System.Security.Cryptography.SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() != hash)
                    throw new InvalidDataException("Reference verification failed.");
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                string format = Encoding.ASCII.GetString(reader.ReadBytes(8));
                if (format == "D424REF1") return Drive424ReferenceFallback.Read(reader, bytes.Length, session);
                if (format != "D424LAP1") throw new InvalidDataException("Invalid reference format.");
                int size = reader.ReadInt32();
                if (size < 2 || size > 32768 || 12 + size > bytes.Length) throw new InvalidDataException("Invalid reference header.");
                var header = JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(reader.ReadBytes(size)));
                var lap = header?.recording;
                if (header == null || header.schemaVersion != 1 || header.stride != 15 || lap == null
                    || lap.competitionId != session.competition.id || lap.setupFingerprint != session.competition.setupFingerprint
                    || lap.trackId != session.trackId || lap.count < 2 || lap.count > 180000 || lap.frequency < 1 || lap.frequency > 1000
                    || !Finite(lap.lapTime) || lap.lapTime <= 0 || lap.lapTime > 1800 || bytes.Length != 12 + size + lap.count * 60
                    || !lap.valid || !lap.completed || !lap.eligible || !lap.officialSetupOnly || lap.autopilotUsed || lap.ideal)
                    throw new InvalidDataException("Incompatible reference.");
                var samples = new List<Sample>(lap.count); var times = new List<float>(lap.count);
                float previous = -1;
                for (int i = 0; i < lap.count; i++)
                {
                    var row = new float[15];
                    for (int col = 0; col < 15; col++) { row[col] = reader.ReadSingle(); if (!Finite(row[col])) throw new InvalidDataException("Invalid reference sample."); }
                    if (row[0] <= previous || row[0] < 0 || row[0] > lap.lapTime + .1f) throw new InvalidDataException("Invalid reference timing.");
                    previous = row[0]; times.Add(row[0]);
                    samples.Add(new Sample { speed = row[2], position = new Vector3(row[3], row[4], row[5]),
                        rotation = Quaternion.Euler(row[6], row[7], row[8]), gear = (int)row[9], steeringAngle = row[10],
                        throttle = row[11] * 100f, brake = row[12] * 100f, drsPosition = row[13] * 100f, liftAndCoast = (int)row[14] });
                }
                if (Math.Abs(previous - lap.lapTime) > Math.Max(.1f, 3f / lap.frequency)) throw new InvalidDataException("Incomplete reference.");
                var result = ScriptableObject.CreateInstance<RecordedLap>();
                result.samples = samples; result.sampleTimes = times; result.lapTime = lap.lapTime; result.frequency = lap.frequency; result.timestamp = lap.timeStamp;
                return result;
            }
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
