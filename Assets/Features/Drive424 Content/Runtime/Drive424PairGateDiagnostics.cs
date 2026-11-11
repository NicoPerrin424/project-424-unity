using System;
using Blocker = Perrinn.Drive424.Drive424PairCollisions.Blocker;

namespace Perrinn.Drive424
{
    // Simulation-time occupancy retains every physics-step transition without emitting an event per step.
    public sealed class Drive424PairGateDiagnostics
    {
        readonly double[] seconds = new double[8];
        Drive424PairCollisions.GateReason previous;
        bool hasPrevious;
        public static string[] BlockerNames() => Enum.GetNames(typeof(Blocker));
        public static string[] FailureNames() => Enum.GetNames(typeof(Drive424PairPredictionFailure));
        readonly double[] blockerSeconds = new double[BlockerNames().Length];
        readonly double[] failureSeconds = new double[FailureNames().Length];
        readonly int[] disableCounts = new int[BlockerNames().Length];
        readonly int[] failureDisableCounts = new int[FailureNames().Length];
        public double AgeLimitWithNewerSnapshotSeconds { get; private set; }
        public int Transitions { get; private set; }
        public void Observe(Drive424PairCollisions.GateReason reason, double stepSeconds)
        {
            if (hasPrevious && previous != reason) Transitions++;
            hasPrevious = true; previous = reason; seconds[(int)reason] += stepSeconds;
        }
        public double Seconds(Drive424PairCollisions.GateReason reason) => seconds[(int)reason];
        public void ObserveBlocker(Blocker blocker, Drive424PairPredictionFailure failure, bool newerSnapshot, double stepSeconds)
        {
            blockerSeconds[(int)blocker] += stepSeconds;
            if (blocker != Blocker.InvalidPrediction) return;
            failureSeconds[(int)failure] += stepSeconds;
            if (newerSnapshot && failure == Drive424PairPredictionFailure.AgeTooOld)
                AgeLimitWithNewerSnapshotSeconds += stepSeconds;
        }
        public void CountDisable(Blocker blocker, Drive424PairPredictionFailure failure)
        {
            disableCounts[(int)blocker]++;
            if (blocker == Blocker.InvalidPrediction) failureDisableCounts[(int)failure]++;
        }
        public void AddDetails(ref Drive424PairCapture.Sample sample)
        {
            // Each queued sample owns its snapshot. Round to microseconds to keep the journal compact.
            sample.collisionBlockerSeconds = Array.ConvertAll(blockerSeconds, value => Math.Round(value, 6));
            sample.collisionPredictionFailureSeconds = Array.ConvertAll(failureSeconds, value => Math.Round(value, 6));
            sample.collisionDisableCounts = (int[])disableCounts.Clone();
            sample.collisionPredictionDisableCounts = (int[])failureDisableCounts.Clone();
            sample.collisionAgeLimitWithNewerSnapshotSeconds = Math.Round(AgeLimitWithNewerSnapshotSeconds, 6);
        }
    }
}
