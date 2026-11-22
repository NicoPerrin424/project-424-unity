using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    // One bounded, local report. No account identifiers, source paths or network data.
    public sealed class Drive424PerformanceReport
    {
        public const double MaximumSeconds = 360;
        public const int MaximumFrames = 120000;
        public const long MaximumBytes = 64 * 1024 * 1024;

        [Serializable] public struct Frame
        {
            public string type;
            public double seconds, frameMs;
            public float mainThreadMs, renderThreadMs, xrGpuMs;
            public long gcBytes, drawCalls, triangles;
            public int fixedSteps, freshPeers, confirmedOwnedBots, gcCollections;
            public float timeScale, shadowDistance, eyeScale;
            public int msaa, shadows, shadowResolution, shadowCascades, eyeWidth, eyeHeight;
            public bool focused, adminStatusFresh;
        }

        [Serializable] sealed class End
        {
            public string type = "end", reason;
            public int frames;
            public double seconds;
            public bool complete;
        }

        readonly List<Frame> frames = new List<Frame>(MaximumFrames);
        public int Count => frames.Count;
        public string StopReason { get; private set; }

        public bool Add(Frame frame)
        {
            if (StopReason != null) return false;
            if (frame.seconds >= MaximumSeconds) { StopReason = "six-minute limit"; return false; }
            if (frames.Count >= MaximumFrames) { StopReason = "frame limit"; return false; }
            frame.type = "frame";
            frames.Add(frame);
            return true;
        }

        // Runs after sampling stops, off the Unity thread. JsonUtility supports plain data off-thread.
        public void Write(string path, string header, string reason, double seconds)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(file, new UTF8Encoding(false))) {
                long bytes = 0;
                void Line(string value) { writer.WriteLine(value); bytes += Encoding.UTF8.GetByteCount(value) + Encoding.UTF8.GetByteCount(writer.NewLine); }
                Line(header);
                int written = 0;
                foreach (var frame in frames) {
                    string line = JsonUtility.ToJson(frame);
                    // Reserve room for the explicit completion/truncation record.
                    if (bytes + Encoding.UTF8.GetByteCount(line) + 1024 >= MaximumBytes) { reason = "byte limit"; break; }
                    Line(line); written++;
                }
                Line(JsonUtility.ToJson(new End { reason = reason, frames = written, seconds = seconds, complete = written == frames.Count }));
            }
        }
    }
}
