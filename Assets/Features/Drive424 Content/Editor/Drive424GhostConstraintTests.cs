#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public class Drive424GhostConstraintTests
{
    static Drive424EchoProtocol.Snapshot State(uint sequence, double time, Vector3 position, Vector3 velocity) =>
        new Drive424EchoProtocol.Snapshot { sequence = sequence, sentAt = time, position = position, velocity = velocity, rotation = Quaternion.identity };
    static Drive424GhostConstraintSettings Limits() => new Drive424GhostConstraintSettings {
        LongitudinalAcceleration = 10, LateralAcceleration = 10, VerticalAcceleration = 20,
        AngularAccelerationDegrees = 100, PositionTolerance = 0, RotationToleranceDegrees = 0 };
    [Test]
    public void Legal360KphMotionMatchesBaselineWithoutTrailingOrRateLimitingForwardSpeed()
    {
        var filter = new Drive424GhostConstraints(); var limits = Limits();
        var first = State(1, 0, Vector3.zero, Vector3.forward * 100);
        filter.Pose(first, .04, limits, out _, out _);
        var next = State(2, .02, Vector3.forward * 2, first.velocity);
        filter.Pose(next, .06, limits, out var position, out _);
        Drive424EchoProtocol.Predict(next, .04f, out var baseline, out _);
        Assert.That(Vector3.Distance(position, baseline), Is.LessThan(.00001));
        Assert.That(filter.LimitedSnapshots, Is.Zero);
    }
    [Test]
    public void ImpossibleSidewaysCorrectionAndVelocityAreBoundedOncePerSnapshot()
    {
        var filter = new Drive424GhostConstraints(); var limits = Limits();
        filter.Pose(State(1, 0, Vector3.zero, Vector3.forward * 100), 0, limits, out _, out _);
        var next = State(2, .02, new Vector3(1, 0, 2), new Vector3(50, 0, 100));
        filter.Pose(next, .02, limits, out var position, out _);
        Assert.That(position.x, Is.EqualTo(.002).Within(.00001));
        Assert.That(filter.RejectedPosition, Is.EqualTo(.998).Within(.00001));
        filter.Pose(next, .04, limits, out position, out _);
        Assert.That(position.x, Is.EqualTo(.006).Within(.00001));
        Assert.That(position.z, Is.EqualTo(4).Within(.00001));
        Assert.That(filter.LimitedSnapshots, Is.EqualTo(1));
    }
    [Test]
    public void PhysicallyAllowedCornerAccelerationPassesWithoutBlending()
    {
        var filter = new Drive424GhostConstraints(); var limits = Limits();
        filter.Pose(State(1, 0, Vector3.zero, Vector3.forward * 100), 0, limits, out _, out _);
        var next = State(2, .02, new Vector3(.0008f, 0, 2), new Vector3(.08f, 0, 100));
        filter.Pose(next, .02, limits, out var position, out _);
        Assert.That(position, Is.EqualTo(next.position)); Assert.That(filter.Limited, Is.False);
    }
    [Test]
    public void RotationSpikesAreLimitedAndExplicitResetAcceptsANewReference()
    {
        var filter = new Drive424GhostConstraints(); var limits = Limits();
        filter.Pose(State(1, 0, Vector3.zero, Vector3.zero), 0, limits, out _, out _);
        var next = State(2, .02, Vector3.zero, Vector3.zero); next.rotation = Quaternion.Euler(0, 90, 0);
        next.angularVelocity = Vector3.up * 100;
        filter.Pose(next, .02, limits, out _, out var rotation);
        Assert.That(Quaternion.Angle(Quaternion.identity, rotation), Is.LessThan(.03));
        Assert.That(filter.Limited, Is.True);
        filter.Reset(); filter.Pose(next, .02, limits, out _, out rotation);
        Assert.That(Quaternion.Angle(rotation, next.rotation), Is.LessThan(.001));
        Assert.That(filter.LimitedSnapshots, Is.Zero);
    }
    [Test]
    public void LongGapsReseedAndInvalidSettingsCannotProduceNonFinitePoses()
    {
        var filter = new Drive424GhostConstraints(); var limits = Limits();
        limits.LongitudinalAcceleration = float.NaN; limits.PositionTolerance = float.PositiveInfinity;
        filter.Pose(State(1, 0, Vector3.zero, Vector3.forward * 100), 0, limits, out _, out _);
        filter.Pose(State(2, .02, new Vector3(0, 0, 2.01f), Vector3.forward * 101), .06, limits, out var position, out _);
        Assert.That(float.IsNaN(position.z), Is.False); Assert.That(float.IsInfinity(position.z), Is.False);
        filter.Pose(State(3, 1, Vector3.forward * 100, Vector3.zero), 1, limits, out position, out _);
        Assert.That(position.z, Is.EqualTo(100));
    }
}
#endif
