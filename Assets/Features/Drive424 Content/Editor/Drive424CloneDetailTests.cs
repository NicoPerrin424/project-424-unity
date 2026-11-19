using NUnit.Framework;
using Perrinn.Drive424;

public sealed class Drive424CloneDetailTests
{
    [TestCase(-.8f,Drive424CloneDetailLevel.Physics)]
    [TestCase(1f,Drive424CloneDetailLevel.Predicted)]
    [TestCase(-4f,Drive424CloneDetailLevel.Predicted)]
    [TestCase(6f,Drive424CloneDetailLevel.Hidden)]
    public void SignedGapUsesDifferentAheadAndBehindWindows(float gap,Drive424CloneDetailLevel expected)
    {
        Assert.That(new Drive424CloneDetailSettings().Select(150,Drive424CloneDetailLevel.Predicted,gap),Is.EqualTo(expected));
    }
    [Test] public void NearbyCarsOverrideTrackGapAndMissingGapFallsBackToDistance()
    {
        var policy=new Drive424CloneDetailSettings();
        Assert.That(policy.Select(20,Drive424CloneDetailLevel.Hidden,20),Is.EqualTo(Drive424CloneDetailLevel.Physics));
        Assert.That(policy.Select(100,Drive424CloneDetailLevel.Physics),Is.EqualTo(Drive424CloneDetailLevel.Predicted));
        Assert.That(policy.Select(300,Drive424CloneDetailLevel.Predicted),Is.EqualTo(Drive424CloneDetailLevel.Hidden));
        Assert.That(policy.Select(float.NaN,Drive424CloneDetailLevel.Physics,0),Is.EqualTo(Drive424CloneDetailLevel.Hidden));
    }
    [Test] public void HysteresisPreventsRepeatedSwitchesAtGapAndDistanceBoundaries()
    {
        var policy=new Drive424CloneDetailSettings();
        Assert.That(policy.Select(150,Drive424CloneDetailLevel.Physics,-.95f),Is.EqualTo(Drive424CloneDetailLevel.Physics));
        Assert.That(policy.Select(150,Drive424CloneDetailLevel.Predicted,-.95f),Is.EqualTo(Drive424CloneDetailLevel.Predicted));
        Assert.That(policy.Select(150,Drive424CloneDetailLevel.Hidden,-4.5f),Is.EqualTo(Drive424CloneDetailLevel.Hidden));
        Assert.That(policy.Select(150,Drive424CloneDetailLevel.Hidden,-4f),Is.EqualTo(Drive424CloneDetailLevel.Predicted));
        Assert.That(policy.Select(48,Drive424CloneDetailLevel.Predicted),Is.EqualTo(Drive424CloneDetailLevel.Predicted));
        Assert.That(policy.Select(44,Drive424CloneDetailLevel.Predicted),Is.EqualTo(Drive424CloneDetailLevel.Physics));
    }
    [Test] public void EditorTestGapCanExerciseDistantTiersWhileCarsStayOverlaid()
    {
        var policy=new Drive424CloneDetailSettings();
        Assert.That(policy.Select(0,Drive424CloneDetailLevel.Physics,1.5f,true),Is.EqualTo(Drive424CloneDetailLevel.Predicted));
        Assert.That(policy.Select(0,Drive424CloneDetailLevel.Predicted,6,true),Is.EqualTo(Drive424CloneDetailLevel.Hidden));
        Assert.That(policy.Select(0,Drive424CloneDetailLevel.Hidden,0,true),Is.EqualTo(Drive424CloneDetailLevel.Physics));
    }
}
