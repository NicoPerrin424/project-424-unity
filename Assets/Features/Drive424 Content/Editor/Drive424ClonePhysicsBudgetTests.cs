using NUnit.Framework;
using Perrinn.Drive424;

public sealed class Drive424ClonePhysicsBudgetTests
{
    [Test] public void SelectsOnlyTheNearestTwoOfNineClones()
    {
        var budget = new Drive424ClonePhysicsBudget(10);
        budget.Select(new[] {float.NaN, 40, 20, 5, 30, 8, 50, 60, 70, 80});
        for (int i = 0; i < 10; i++) Assert.That(budget.Allows(i), Is.EqualTo(i == 3 || i == 5));
    }
    [Test] public void IncumbentKeepsItsSlotUntilChallengerIsMoreThanTwoMetresCloser()
    {
        var budget = new Drive424ClonePhysicsBudget(3);
        budget.Select(new[] {5f, 10f, 11f});
        foreach (float distance in new[] {9f, 8f, 8.1f}) {
            budget.Select(new[] {5f, 10f, distance});
            Assert.That(budget.Allows(1), Is.True);
            Assert.That(budget.Allows(2), Is.False);
        }
        budget.Select(new[] {5f, 10f, 7.9f});
        Assert.That(budget.Allows(1), Is.False);
        Assert.That(budget.Allows(2), Is.True);
        budget.Select(new[] {5f, 7f, 7.9f});
        Assert.That(budget.Allows(2), Is.True, "No immediate switch back");
    }
    [Test] public void MissingStaleOrIneligiblePeersReleaseSlotsAndEmptySelectionClearsAll()
    {
        var budget = new Drive424ClonePhysicsBudget(5);
        budget.Select(new[] {1f, 2f, 3f, 4f, 5f});
        budget.Select(new[] {float.NaN, float.PositiveInfinity, 3f, 4f, -1f});
        for (int i = 0; i < 5; i++) Assert.That(budget.Allows(i), Is.EqualTo(i == 2 || i == 3));
        budget.Select(new[] {float.NaN, float.NaN, float.NaN, float.NaN, float.NaN});
        for (int i = 0; i < 5; i++) Assert.That(budget.Allows(i), Is.False);
        budget.Select(new[] {float.NaN, 7f, float.NaN, float.NaN, float.NaN});
        for (int i = 0; i < 5; i++) Assert.That(budget.Allows(i), Is.EqualTo(i == 1));
    }
    [Test] public void EqualDistancesHaveStableSlotOrder()
    {
        var budget = new Drive424ClonePhysicsBudget(4);
        for (int repeat = 0; repeat < 20; repeat++) {
            budget.Select(new[] {10f, 10f, 10f, 10f});
            for (int i = 0; i < 4; i++) Assert.That(budget.Allows(i), Is.EqualTo(i < 2));
        }
    }
}
