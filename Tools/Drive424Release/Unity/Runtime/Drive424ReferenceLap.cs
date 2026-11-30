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
        [Serializable] class BenchmarkHeader { public string competitionId, trackId; public int count, controlCount; public float lapTime, controlLapTime; }
        static RecordedLap ReadBenchmark(BinaryReader reader, int length, Drive424LapSession session)
        {
            int size = reader.ReadInt32();
            if (length > 256 * 1024 || size < 2 || size > 4096 || 12 + size > length)
                throw new InvalidDataException("Invalid benchmark header.");
            var header = JsonUtility.FromJson<BenchmarkHeader>(Encoding.UTF8.GetString(reader.ReadBytes(size)));
            if (header == null || header.trackId != "goodwood" || session.trackId != "goodwood" ||
                header.competitionId != session.competition?.id || header.lapTime != 42.46f ||
                header.count < 2 || header.count > 4096 || header.controlCount < 2 || header.controlCount > 4096 ||
                !Finite(header.controlLapTime) || header.controlLapTime <= 0 || header.controlLapTime >= header.lapTime ||
                length != 12 + size + 20 * header.count + 60 * header.controlCount)
                throw new InvalidDataException("Incompatible timing benchmark.");
            var samples = new List<Sample>(header.count);
            var times = new List<float>(header.count);
            float previous = -1f;
            for (int i = 0; i < header.count; i++)
            {
                float time = reader.ReadSingle(), speed = reader.ReadSingle();
                var point = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (!Finite(time) || time <= previous || time > header.lapTime + .0001f || (i == 0 && time != 0f) ||
                    !Finite(speed) || speed < 0 || speed > 200 || !Finite(point.x) || !Finite(point.y) || !Finite(point.z))
                    throw new InvalidDataException("Invalid timing benchmark sample.");
                times.Add(time);
                samples.Add(new Sample { speed = speed, position = point, rotation = Quaternion.identity });
                previous = time;
            }
            if (Math.Abs(previous - header.lapTime) > .0001f) throw new InvalidDataException("Incomplete timing benchmark.");
            var result = ScriptableObject.CreateInstance<RecordedLap>();
            result.samples = samples; result.sampleTimes = times; result.lapTime = header.lapTime;
            result.frequency = 25f; result.timingBenchmark = true;
            var controls = new List<Sample>(header.controlCount);
            var controlTimes = new List<float>(header.controlCount);
            previous = -1f;
            var row = new float[15];
            for (int i = 0; i < header.controlCount; i++)
            {
                for (int j = 0; j < row.Length; j++)
                {
                    row[j] = reader.ReadSingle();
                    if (!Finite(row[j])) throw new InvalidDataException("Invalid benchmark control sample.");
                }
                if (row[0] <= previous || row[0] > header.controlLapTime || row[2] < 0 || row[2] > 200 ||
                    row[11] < 0 || row[11] > 1 || row[12] < 0 || row[12] > 1 || row[13] < 0 || row[13] > 1)
                    throw new InvalidDataException("Invalid benchmark control values.");
                previous = row[0];
                controlTimes.Add(row[0]);
                controls.Add(new Sample { speed = row[2], position = new Vector3(row[3], row[4], row[5]),
                    rotation = Quaternion.Euler(row[6], row[7], row[8]), gear = (int)row[9], steeringAngle = row[10],
                    throttle = row[11] * 100f, brake = row[12] * 100f, drsPosition = row[13] * 100f, liftAndCoast = (int)row[14] });
            }
            if (header.controlLapTime - previous > .1f) throw new InvalidDataException("Incomplete benchmark controls.");
            result.controlRecording = ScriptableObject.CreateInstance<RecordedLap>();
            result.controlRecording.samples = controls;
            result.controlRecording.sampleTimes = controlTimes;
            result.controlRecording.lapTime = header.controlLapTime;
            result.controlRecording.frequency = 50f;
            return result;
        }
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
                if (format == "D424BEN1") return ReadBenchmark(reader, bytes.Length, session);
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
                    || !lap.valid || !lap.completed || !lap.eligible || !SetupMatches(lap,session) || lap.autopilotUsed || lap.ideal)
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
        static bool SetupMatches(TelemetryLapMetadata lap, Drive424LapSession session)
        {
            // JsonUtility can materialize an absent inline snapshot. Evidence markers identify the legacy path.
            if (string.IsNullOrEmpty(lap.appliedSetupFingerprint) && !lap.permittedSetupOnly)
                return lap.officialSetupOnly;
            if (!lap.permittedSetupOnly || lap.setupSnapshot == null || string.IsNullOrEmpty(lap.appliedSetupFingerprint)
                || lap.setupSnapshot.Fingerprint() != lap.appliedSetupFingerprint) return false;
            try {
                var baseline = JsonUtility.FromJson<Drive424OfficialSetup>(session.competition.setupJson);
                baseline.Validate();
                return Drive424LapSetup.Permitted(baseline,lap.setupSnapshot.runtimeSetup,lap.setupSnapshot.reverseGearLimiter,lap.setupSnapshot.tcSlipTarget,lap.setupSnapshot.tcStrength,lap.setupSnapshot.brakingSlipTarget,lap.setupSnapshot.brakingStrength,lap.setupSnapshot.schemaVersion,lap.setupSnapshot.pushrodFront,lap.setupSnapshot.pushrodRear);
            } catch { return false; }
        }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
