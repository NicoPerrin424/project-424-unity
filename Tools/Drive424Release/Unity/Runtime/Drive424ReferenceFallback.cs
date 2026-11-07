using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Perrinn424.AutopilotSystem;
using Perrinn424.TelemetryLapSystem;
using UnityEngine;

namespace Perrinn.Drive424
{
    // A reference-only conversion preserves its source identity; it grants no competition eligibility.
    public static class Drive424ReferenceFallback
    {
        [Serializable] class Source { public string competitionId, assetId, packageSha256, format; }
        [Serializable] class Header {
            public string targetCompetitionId, trackId;
            public Source source;
            public int count, stride, frequency;
            public float lapTime;
        }
        public static RecordedLap Read(BinaryReader reader, int length, Drive424LapSession session)
        {
            int size = reader.ReadInt32();
            if (size < 2 || size > 4096 || 12 + size > length) throw new InvalidDataException("Invalid fallback header.");
            var header = JsonUtility.FromJson<Header>(Encoding.UTF8.GetString(reader.ReadBytes(size)));
            if (header == null || header.source == null || header.targetCompetitionId != session.competition.id || header.trackId != session.trackId
                || !Hex(header.source.competitionId) || !Hex(header.source.assetId) || !Hex(header.source.packageSha256)
                || header.count < 2 || header.count > 180000 || header.frequency < 1 || header.frequency > 1000
                || (header.stride != 15 && header.stride != 16) || length != 12 + size + header.count * header.stride * 4
                || !Finite(header.lapTime) || header.lapTime <= 0 || header.lapTime > 1800
                || (header.stride == 16 ? header.source.format != "unity-recorded-lap-yaml" : header.source.format != "telemetry-v1"))
                throw new InvalidDataException("Invalid fallback reference.");
            var samples = new List<Sample>(header.count); var times = new List<float>(header.count);
            float previous = -1;
            for (int i = 0; i < header.count; i++) {
                var row = new float[header.stride];
                for (int col = 0; col < row.Length; col++) {
                    row[col] = reader.ReadSingle();
                    if (!Finite(row[col])) throw new InvalidDataException("Invalid fallback sample.");
                }
                if (row[0] <= previous || row[0] < 0 || row[0] > header.lapTime + .1f) throw new InvalidDataException("Invalid fallback timing.");
                previous = row[0]; times.Add(row[0]);
                bool legacy = header.stride == 16; int control = legacy ? 10 : 9;
                samples.Add(new Sample { speed = row[2], position = new Vector3(row[3],row[4],row[5]),
                    rotation = legacy ? new Quaternion(row[6],row[7],row[8],row[9]) : Quaternion.Euler(row[6],row[7],row[8]),
                    gear = (int)row[control], steeringAngle = row[control+1],
                    throttle = row[control+2] * (legacy ? 1f : 100f), brake = row[control+3] * (legacy ? 1f : 100f),
                    drsPosition = row[control+4] * (legacy ? 1f : 100f), liftAndCoast = (int)row[control+5] });
            }
            if (Math.Abs(previous-header.lapTime) > Math.Max(.1f,3f/header.frequency)) throw new InvalidDataException("Incomplete fallback.");
            var result = ScriptableObject.CreateInstance<RecordedLap>();
            result.samples = samples; result.sampleTimes = times; result.lapTime = header.lapTime; result.frequency = header.frequency;
            return result;
        }
        static bool Hex(string value) => value != null && Regex.IsMatch(value,"^[a-f0-9]{64}$");
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
