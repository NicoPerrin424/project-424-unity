using System;
namespace Perrinn.Drive424
{
    public sealed class Drive424CollisionConfidence
    {
        public const double RequiredSeconds = .25, ErrorDecay = 2, MaximumEvaluationGap = .15;
        public const double ErrorGraceSeconds = .06, AgeGraceSeconds = .10;
        double credit, previous, errorSince = -1, ageSince = -1;
        bool initialized;
        public float Fraction => (float)(credit / RequiredSeconds);
        public bool InErrorGrace { get; private set; }
        public bool InAgeGrace { get; private set; }
        public bool Observe(bool fresh, float error, double now, bool preserveBriefAgeFailure = false)
        {
            double elapsed = initialized ? now - previous : 0;
            bool gap = double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < 0 || elapsed > MaximumEvaluationGap;
            previous = now; initialized = true; InErrorGrace = InAgeGrace = false;
            if (gap) { credit = 0; elapsed = 0; errorSince = ageSince = -1; }
            if (ageSince >= 0 && now - ageSince > AgeGraceSeconds + .000001) credit = 0;
            if (!fresh) { credit = 0; errorSince = ageSince = -1; return false; }
            if (float.IsNaN(error) || float.IsInfinity(error) || error < 0) {
                errorSince = -1;
                if (preserveBriefAgeFailure) {
                    if (ageSince < 0) ageSince = now;
                    InAgeGrace = now - ageSince <= AgeGraceSeconds + .000001;
                    if (!InAgeGrace) credit = 0;
                } else { credit = 0; ageSince = -1; }
                return false; // Prediction is invalid: contact is always disabled during the gap.
            }
            bool returningFromAgeGap = ageSince >= 0;
            ageSince = -1;
            if (returningFromAgeGap) elapsed = 0; // Invalid time cannot earn confidence.
            if (error > Drive424PairCollisions.MaximumPredictionError) {
                if (errorSince < 0) errorSince = now;
                InErrorGrace = now - errorSince < ErrorGraceSeconds - .000001;
                if (InErrorGrace) return credit >= RequiredSeconds - .000001;
                credit = Math.Max(0, credit - ErrorDecay * elapsed); return false;
            }
            errorSince = -1;
            credit = Math.Min(RequiredSeconds, credit + elapsed);
            return credit >= RequiredSeconds - .000001;
        }
        public void Reset() {
            credit = previous = 0; initialized = false; errorSince = ageSince = -1;
            InErrorGrace = InAgeGrace = false;
        }
    }
}
