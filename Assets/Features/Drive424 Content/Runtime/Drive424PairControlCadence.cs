using System;
namespace Perrinn.Drive424
{
    public enum Drive424PairControlRate { PhysicsStep, Hz100, Hz50, Hz25 }
    public sealed class Drive424PairControlCadence
    {
        double next, previous;
        bool initialized;
        public static int Hertz(Drive424PairControlRate rate) {
            switch (rate) {
                case Drive424PairControlRate.PhysicsStep: return 0;
                case Drive424PairControlRate.Hz100: return 100;
                case Drive424PairControlRate.Hz50: return 50;
                case Drive424PairControlRate.Hz25: return 25;
                default: throw new ArgumentOutOfRangeException(nameof(rate));
            }
        }
        public bool Tick(Drive424PairControlRate rate, double simulationTime, float physicsStep, out float elapsed, bool force = false)
        {
            int hz = Hertz(rate); elapsed = physicsStep;
            if (initialized && simulationTime < previous) Reset();
            if (!force && hz > 0 && initialized && simulationTime + .00000001 < next) return false;
            if (hz > 0 && initialized) elapsed = (float)Math.Min(.15, Math.Max(physicsStep, simulationTime - previous));
            previous = simulationTime; next = simulationTime + (hz == 0 ? physicsStep : 1d / hz); initialized = true;
            return true; // One update only: never replay missed controller ticks after a hitch.
        }
        public void Reset() { initialized = false; next = previous = 0; }
    }
}
