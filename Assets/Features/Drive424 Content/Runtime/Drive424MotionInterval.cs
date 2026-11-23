using System;

namespace Perrinn.Drive424
{
    // Packet cadence/gap bounds use wall time; physical derivatives retain source time.
    internal static class Drive424MotionInterval
    {
        internal const float MinimumWallSeconds = .01f, MaximumWallSeconds = .15f;

        public static double WallSeconds(double simulationSeconds, float simulationRate)
        {
            // Untimed legacy snapshots and existing local callers omit the rate.
            return simulationSeconds / (simulationRate == 0 ? 1 : simulationRate);
        }

        public static bool Usable(double simulationSeconds, float simulationRate)
        {
            double wallSeconds = WallSeconds(simulationSeconds, simulationRate);
            return simulationSeconds > 0 && !double.IsInfinity(simulationSeconds)
                && !float.IsNaN(simulationRate) && !float.IsInfinity(simulationRate) && simulationRate >= 0
                && wallSeconds >= MinimumWallSeconds - 1e-8 && wallSeconds <= MaximumWallSeconds + 1e-8;
        }
    }
}
