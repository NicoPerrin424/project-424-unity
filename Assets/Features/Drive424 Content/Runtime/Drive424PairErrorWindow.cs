namespace Perrinn.Drive424
{
    // Retains every physics-step extreme until the next plotted point, with constant storage.
    public sealed class Drive424PairErrorWindow
    {
        public struct Sample { public bool observed, finite, invalid; public float last, minimum, maximum; }
        Sample sample;
        public void Observe(float error, bool invalidPrediction)
        {
            sample.observed = true; sample.last = error;
            bool finite = !float.IsNaN(error) && !float.IsInfinity(error) && error >= 0;
            sample.invalid |= invalidPrediction || !finite;
            if (!finite) return;
            if (!sample.finite) { sample.minimum = sample.maximum = error; sample.finite = true; }
            else { if (error < sample.minimum) sample.minimum = error; if (error > sample.maximum) sample.maximum = error; }
        }
        public Sample Take() { var value = sample; sample = default; return value; }
        public void Reset() { sample = default; }
    }
}
