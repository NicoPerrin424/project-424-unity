namespace Perrinn.Drive424
{
    // Simulation-time occupancy retains every physics-step transition without emitting an event per step.
    public sealed class Drive424PairGateDiagnostics
    {
        readonly double[] seconds = new double[8];
        Drive424PairCollisions.GateReason previous;
        bool hasPrevious;
        public int Transitions { get; private set; }
        public void Observe(Drive424PairCollisions.GateReason reason, double stepSeconds)
        {
            if (hasPrevious && previous != reason) Transitions++;
            hasPrevious = true; previous = reason; seconds[(int)reason] += stepSeconds;
        }
        public double Seconds(Drive424PairCollisions.GateReason reason) => seconds[(int)reason];
    }
}
