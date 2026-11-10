using NUnit.Framework;
using Perrinn424;

public class Perrinn424PedalGearToggleTests
{
    Perrinn424PedalGearToggle toggle;
    int direction;

    [SetUp]
    public void SetUp()
    {
        toggle = new Perrinn424PedalGearToggle();
        direction = 1;
    }

    bool Step(float throttle, bool brake = true, float speed = 0)
    {
        return toggle.Update(throttle, brake, speed, ref direction);
    }

    void Press()
    {
        Step(0);
        Assert.That(Step(.5f), Is.True);
        Assert.That(direction, Is.EqualTo(1), "Selection changes only on release.");
    }

    [Test]
    public void CompleteGesturesAlternateAndHoldingThrottleDoesNotRepeat()
    {
        Press();
        for (int i = 0; i < 20; i++) Assert.That(Step(.5f), Is.True);
        Assert.That(direction, Is.EqualTo(1));
        Assert.That(Step(0), Is.True);
        Assert.That(direction, Is.EqualTo(-1));
        Assert.That(Step(0, false), Is.False);
        Assert.That(Step(.5f, false), Is.False, "Normal reverse driving is available.");
        Step(0);
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(1));
    }

    [Test]
    public void StartupHoldWithoutDriverBrakeNeverArms()
    {
        Step(0, false);
        Assert.That(Step(.5f, false), Is.False);
        Step(0, false);
        Assert.That(direction, Is.EqualTo(1));
    }

    [Test]
    public void BrakeAppliedWithThrottleAlreadyHeldRequiresFreshPress()
    {
        Step(.5f, false);
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(1));
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(-1));
    }

    [Test]
    public void BrakeReleaseCancelsAndBlocksPropulsionUntilThrottleRelease()
    {
        Press();
        Assert.That(Step(.5f, false), Is.True);
        Assert.That(Step(.5f, false), Is.True);
        Assert.That(Step(0, false), Is.True);
        Assert.That(direction, Is.EqualTo(1));
        Assert.That(Step(.5f, false), Is.False);
    }

    [TestCase(.11f)]
    [TestCase(-.11f)]
    public void MovementCancelsGestureInEitherDirection(float speed)
    {
        Press();
        Assert.That(Step(.5f, true, speed), Is.True);
        Step(0);
        Assert.That(direction, Is.EqualTo(1), "Stopping again cannot finish a cancelled gesture.");
    }

    [TestCase(.11f)]
    [TestCase(-.11f)]
    public void MovingCarCannotArm(float speed)
    {
        Step(0, true, speed);
        Step(.5f, true, speed);
        Step(0, true, speed);
        Assert.That(direction, Is.EqualTo(1));
    }

    [Test]
    public void PedalNoiseDoesNotPressOrPrematurelyRelease()
    {
        Step(.005f);
        Step(.09f);
        Step(.005f);
        Assert.That(direction, Is.EqualTo(1));
        Step(.1f);
        Assert.That(Step(.02f), Is.True);
        Assert.That(direction, Is.EqualTo(1));
        Step(.01f);
        Assert.That(direction, Is.EqualTo(-1));
    }

    [Test]
    public void NeutralAndExplicitGearChangesCancelPendingToggle()
    {
        Press();
        direction = 0;
        Assert.That(Step(.5f), Is.True);
        Step(0);
        Assert.That(direction, Is.Zero);
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.Zero);
        direction = 1;
        Press();
        direction = -1;
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(-1));
    }

    [Test]
    public void ResetDiscardsGestureAndRequiresANewZeroBeforeArming()
    {
        Press();
        toggle.Reset();
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(1));
        Step(.5f);
        Step(0);
        Assert.That(direction, Is.EqualTo(-1));
    }
}
