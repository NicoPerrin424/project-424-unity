using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using Perrinn.Drive424;

public sealed class Drive424CollisionConfidenceTests
{
    static Drive424CollisionConfidence Established()
    {
        var confidence = new Drive424CollisionConfidence();
        for (int i = 0; i <= 25; i++) confidence.Observe(true, 0, i * .01);
        Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
        return confidence;
    }
    [Test] public void BriefAgeGapFreezesCreditButNeverEnablesContact()
    {
        var confidence = Established();
        for (int i = 0; i <= 10; i++) {
            Assert.That(confidence.Observe(true, float.PositiveInfinity, .26 + i * .01, true), Is.False);
            Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
        }
        Assert.That(confidence.Observe(true, 0, .36), Is.True);
    }
    [Test] public void AgeGraceExpiryDiscardsCreditAndRequiresFreshSettling()
    {
        var confidence = Established();
        confidence.Observe(true, float.PositiveInfinity, .26, true);
        confidence.Observe(true, float.PositiveInfinity, .36, true);
        Assert.That(confidence.Observe(true, 0, .395), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
        Assert.That(confidence.Observe(true, 0, .465), Is.False);
        Assert.That(confidence.Observe(true, 0, .565), Is.False);
        Assert.That(confidence.Observe(true, 0, .645), Is.True);
    }
    [Test] public void ProlongedAgeFailureForgetsAllCreditAndRequiresNewSettling()
    {
        var confidence = Established();
        for (int i = 0; i <= 23; i++)
            Assert.That(confidence.Observe(true, float.PositiveInfinity, .26 + i * .01, true), Is.False);
        Assert.That(confidence.Fraction, Is.Zero.Within(.00001));
        Assert.That(confidence.Observe(true, 0, .50), Is.False);
        Assert.That(confidence.Fraction, Is.Zero.Within(.00001));
        for (int i = 1; i <= 25; i++) confidence.Observe(true, 0, .50 + i * .01);
        Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
    }
    [TestCase(false, true)] [TestCase(true, false)]
    public void StaleReceiptsAndNonAgeFailuresStillDiscardCreditImmediately(bool fresh, bool ageFailure)
    {
        var confidence = Established();
        confidence.Observe(fresh, float.PositiveInfinity, .26, ageFailure);
        Assert.That(confidence.Fraction, Is.Zero);
        Assert.That(confidence.Observe(true, 0, .27), Is.False);
    }
    [Test] public void ResetAndRewoundOrInterruptedEvaluationStillRequireFullConfidence()
    {
        foreach (double now in new[] {.1, .5}) {
            var confidence = Established();
            Assert.That(confidence.Observe(true, 0, now), Is.False);
            Assert.That(confidence.Fraction, Is.Zero);
        }
        var reset = Established(); reset.Reset();
        Assert.That(reset.Observe(true, 0, .26), Is.False);
        Assert.That(reset.Fraction, Is.Zero);
    }
    [Test] public void AgeExpiryCannotHidePersistentTrackingError()
    {
        var confidence = Established();
        confidence.Observe(true, float.PositiveInfinity, .26, true);
        confidence.Observe(true, float.PositiveInfinity, .36, true);
        Assert.That(confidence.Observe(true, .5f, .395), Is.False);
        Assert.That(confidence.Observe(true, .5f, .46), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
    }
    [Test] public void RetainedAgeCreditStillRequiresClearBoundsAndValidPredictionToEnableContact()
    {
        var staging = new GameObject("Inactive age recovery collision fixture"); staging.SetActive(false);
        var a = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
        a.transform.SetParent(staging.transform); b.transform.SetParent(staging.transform);
        a.AddComponent<Rigidbody>().isKinematic = b.AddComponent<Rigidbody>().isKinematic = true;
        var owner = a.AddComponent<Perrinn424CarController>();
        var remote = b.AddComponent<Perrinn424CarController>();
        owner.enabled = remote.enabled = false;
        var gate = b.AddComponent<Drive424PairCollisions>();
        b.transform.position = Vector3.forward * 10;
        staging.SetActive(true); Physics.SyncTransforms();
        try {
            gate.Configure(owner, remote, null);
            for (int tick = 0; tick <= 25; tick++) gate.Evaluate(true, tick * .01, 0);
            Assert.That(gate.IsColliding, Is.True);
            for (int tick = 26; tick <= 39; tick++) {
                gate.Evaluate(true, tick * .01, float.PositiveInfinity, Drive424PairPredictionFailure.AgeTooOld);
                Assert.That(gate.IsColliding, Is.False);
            }
            b.transform.position = a.transform.position; Physics.SyncTransforms();
            for (int tick = 40; tick <= 90; tick++) {
                gate.Evaluate(true, tick * .01, 0);
                Assert.That(gate.IsColliding, Is.False, "Returning prediction cannot bypass overlap clearance");
            }
            gate.Evaluate(true, 1, 0); // Advance beyond the bounded clearance-check interval.
            Assert.That(gate.Reason, Is.EqualTo(Drive424PairCollisions.GateReason.Overlap));
            b.transform.position = Vector3.forward * 10; Physics.SyncTransforms();
            gate.Evaluate(true, 1.06, 0);
            Assert.That(gate.IsColliding, Is.True);
            gate.Evaluate(true, 1.07, float.PositiveInfinity, Drive424PairPredictionFailure.AgeNegative);
            Assert.That(gate.IsColliding, Is.False);
            Assert.That(gate.Confidence, Is.Zero);
            gate.Evaluate(true, 1.08, 0);
            Assert.That(gate.IsColliding, Is.False, "Invalid clocks still require full requalification");
        } finally { Object.DestroyImmediate(staging); }
    }

}
