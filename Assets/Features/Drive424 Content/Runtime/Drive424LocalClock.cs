using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Perrinn.Drive424
{
    // Shared only for same-machine handoffs. Mono's Windows Stopwatch has a process-local origin.
    public static class Drive424LocalClock
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long value);
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long value);
        static readonly long frequency = ReadFrequency();
        static long ReadFrequency()
        {
            if (!QueryPerformanceFrequency(out long value) || value <= 0)
                throw new InvalidOperationException("Local performance counter unavailable.");
            return value;
        }
#endif
        public static long Milliseconds
        {
            get {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                if (!QueryPerformanceCounter(out long value))
                    throw new InvalidOperationException("Local performance counter unavailable.");
                return FromCounter(value, frequency);
#else
                return FromCounter(Stopwatch.GetTimestamp(), Stopwatch.Frequency);
#endif
            }
        }
        public static long FromCounter(long value, long frequency)
        {
            if (value < 0 || frequency <= 0 || frequency > long.MaxValue / 1000)
                throw new ArgumentOutOfRangeException();
            return checked(value / frequency * 1000 + value % frequency * 1000 / frequency);
        }
    }
}
