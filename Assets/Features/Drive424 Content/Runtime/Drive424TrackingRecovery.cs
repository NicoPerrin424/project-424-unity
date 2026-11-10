namespace Perrinn.Drive424
{
    public sealed class Drive424TrackingRecovery
    {
        public const float PositionResetDistance = 2.5f;
        int count;
        double firstTime, lastTime;
        public bool ShouldReset(bool fresh, bool newReference, double simulationTime, float error)
        {
            if (!fresh || float.IsNaN(error) || float.IsInfinity(error) || error <= PositionResetDistance) {
                Reset(); return false;
            }
            if (!newReference) return false;
            if (count > 0 && simulationTime <= lastTime) Reset();
            if (count == 0) firstTime = simulationTime;
            lastTime = simulationTime; count++;
            if (count < 3 || simulationTime - firstTime < .1 - .000001) return false;
            Reset(); return true;
        }
        public void Reset() { count = 0; firstTime = lastTime = 0; }
    }
}
