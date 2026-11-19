#if UNITY_EDITOR
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using UnityEditor;
using Perrinn.Drive424.Editor;
using VehiclePhysics;

public sealed class Drive424DamperStepCorrectionTests
{
    [TestCase(6000f, 5100f)]
    [TestCase(10000f, 7500f)]
    [TestCase(20000f, 10000f)]
    [TestCase(30000f, 7500f)]
    public void CorrectedStepMatchesTwoReferenceScalarVelocityUpdates(float damping, float expected)
    {
        float coefficient;
        Assert.That(Drive424DamperStepCorrection.TryGetCoefficient(damping, 40, .004f, out coefficient), Is.True);
        Assert.That(coefficient, Is.EqualTo(expected).Within(.02f));
        float referenceVelocity = .3f;
        for (int i = 0; i < 2; i++) referenceVelocity -= damping * referenceVelocity / 40 * .002f;
        float correctedVelocity = .3f - coefficient * .3f / 40 * .004f;
        Assert.That(correctedVelocity, Is.EqualTo(referenceVelocity).Within(.00001f));
    }

    [TestCase(.002f)]
    [TestCase(.001f)]
    public void ReferenceAndFinerStepsDoNotRetuneDamping(float step)
    {
        float coefficient;
        Assert.That(Drive424DamperStepCorrection.TryGetCoefficient(20000, 40, step, out coefficient), Is.True);
        Assert.That(coefficient, Is.EqualTo(20000));
    }

    [TestCase(40000f, 40f, .004f)]
    [TestCase(6000f, 0f, .004f)]
    [TestCase(-1f, 40f, .004f)]
    [TestCase(float.NaN, 40f, .004f)]
    [TestCase(6000f, float.PositiveInfinity, .004f)]
    [TestCase(6000f, 40f, 0f)]
    [TestCase(6000f, 40f, float.NaN)]
    [TestCase(6000f, 40f, .01f)]
    [TestCase(6000f, 40f, .003f)]
    public void UnsupportedInputsPreserveTheOriginalCoefficient(float damping, float mass, float step)
    {
        float coefficient;
        Assert.That(Drive424DamperStepCorrection.TryGetCoefficient(damping, mass, step, out coefficient), Is.False);
        if (float.IsNaN(damping)) Assert.That(float.IsNaN(coefficient), Is.True);
        else Assert.That(coefficient, Is.EqualTo(damping));
    }

    [Test]
    public void ActualWheelMassChangesTheCompensation()
    {
        float light, heavy;
        Assert.That(Drive424DamperStepCorrection.TryGetCoefficient(6000, 30, .004f, out light), Is.True);
        Assert.That(Drive424DamperStepCorrection.TryGetCoefficient(6000, 60, .004f, out heavy), Is.True);
        Assert.That(light, Is.EqualTo(4800).Within(.02));
        Assert.That(heavy, Is.EqualTo(5400).Within(.02));
    }

    [Test]
    public void FactoryCreatesOneEnabledCorrectionWithoutChangingSourceOrPhysicsRate()
    {
        var staging = new GameObject("Inactive source for damping default"); staging.SetActive(false);
        float originalStep = Time.fixedDeltaTime;
        try {
            var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var sourceCorrection = source.AddComponent<Drive424DamperStepCorrection>();
            sourceCorrection.enableCorrection = false;
            var car = source.GetComponent<Perrinn424CarController>();
            int originalSubsteps = car.solverSubsteps;
            using (var clone = Drive424SharedCloneFixture.Create(car)) {
                var corrections = clone.Root.GetComponentsInChildren<Drive424DamperStepCorrection>(true);
                Assert.That(corrections.Length, Is.EqualTo(1));
                Assert.That(corrections[0].enableCorrection, Is.True);
                Assert.That(corrections[0].enabled, Is.True);
                Assert.That(sourceCorrection.enableCorrection, Is.False);
                Assert.That(clone.Car.solverSubsteps, Is.EqualTo(originalSubsteps));
                Assert.That(Time.fixedDeltaTime, Is.EqualTo(originalStep));
            }
        } finally { Object.DestroyImmediate(staging); }
    }

    [Test]
    public void ComponentDefaultsOnAndRunsAfterTheAdvancedDamper()
    {
        var root = new GameObject("Inactive damping correction boundary");
        root.SetActive(false);
        float originalStep = Time.fixedDeltaTime;
        try {
            var correction = root.AddComponent<Drive424DamperStepCorrection>();
            var advanced = root.AddComponent<VPAdvancedDamper>();
            Assert.That(correction.enableCorrection, Is.True);
            correction.UpdateVehicleSuspension(); // Reference-rate callback needs no live vehicle.
            Assert.That(correction.UnsupportedEvaluations, Is.Zero);
            Assert.That(correction.GetUpdateOrder(), Is.GreaterThan(advanced.GetUpdateOrder()));
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(originalStep));
        } finally { Object.DestroyImmediate(root); }
    }
}
#endif
