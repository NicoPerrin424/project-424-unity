#if UNITY_EDITOR
using System;

namespace Perrinn.Drive424
{
    // Frame counts / elapsed frame time, never an arithmetic mean of reciprocal frame times.
    public sealed class Drive424FpsHistory
    {
        public const int Capacity = 101;
        public const double GraphSeconds = 10, AverageSeconds = 2, SampleSeconds = .1, SettleSeconds = 1;
        public struct Point {
            public double Time, Seconds;
            public int Frames, Segment;
            public Drive424CloneDetailLevel Mode;
            public float Fps, Average;
            public bool Settling;
        }
        readonly Point[] points = new Point[Capacity];
        int next, count, frames, segment;
        double seconds, nextSample, settleUntil;
        bool initialized, bucketSettling;
        Drive424CloneDetailLevel mode;
        public int Count => count;
        public float Fps { get; private set; } = float.NaN;
        public float Average { get; private set; } = float.NaN;
        public Point At(int index) => points[(next - count + index + Capacity) % Capacity];
        public bool Settling(double now) => initialized && now < settleUntil;
        public void Break(double now, Drive424CloneDetailLevel selected)
        {
            initialized = true; mode = selected; segment++;
            frames = 0; seconds = 0; nextSample = now + SampleSeconds;
            settleUntil = now + SettleSeconds; bucketSettling = true;
            Fps = Average = float.NaN;
        }
        public void Observe(double now, double frameSeconds, Drive424CloneDetailLevel selected)
        {
            if (double.IsNaN(now) || double.IsInfinity(now) || double.IsNaN(frameSeconds)
                || double.IsInfinity(frameSeconds) || frameSeconds <= 0) return;
            if (!initialized || selected != mode) { Break(now, selected); return; }
            frames++; seconds += frameSeconds; bucketSettling |= now < settleUntil;
            if (now < nextSample) return;
            var point = new Point { Time = now, Seconds = seconds, Frames = frames, Segment = segment,
                Mode = mode, Fps = (float)(frames / seconds), Settling = bucketSettling, Average = float.NaN };
            points[next] = point; next = (next + 1) % Capacity; count = Math.Min(count + 1, Capacity);
            double totalFrames = 0, totalSeconds = 0;
            for (int i = count - 1; i >= 0; i--) {
                var sample = At(i);
                if (sample.Segment != segment || now - sample.Time >= AverageSeconds) break;
                if (sample.Settling) continue;
                double duration = Math.Min(sample.Seconds, Math.Max(0, sample.Time - (now - AverageSeconds)));
                totalFrames += sample.Frames * duration / sample.Seconds;
                totalSeconds += duration;
            }
            Fps = point.Fps; Average = totalSeconds > 0 ? (float)(totalFrames / totalSeconds) : float.NaN;
            point.Average = Average; points[(next + Capacity - 1) % Capacity] = point;
            frames = 0; seconds = 0; bucketSettling = false; nextSample = now + SampleSeconds;
        }
    }
}
#endif
