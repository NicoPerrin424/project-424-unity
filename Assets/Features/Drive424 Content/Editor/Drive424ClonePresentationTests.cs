using System;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class Drive424ClonePresentationTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Set(object value, string name, object data) => value.GetType()
        .GetField("<" + name + ">k__BackingField", Hidden).SetValue(value, data);
    static Drive424PairClient Peer(double now, float rate = 1)
    {
        var peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        Set(peer, "HasSnapshot", true); Set(peer, "TrackingReceivedAt", now);
        Set(peer, "TrackingState", new Drive424PairProtocol.State { sequence = 4, simulationRate = rate });
        return peer;
    }
    static Drive424TrackingTarget Motion(float yaw = 0) => new Drive424TrackingTarget {
        position = new Vector3(10, 20, 30), rotation = Quaternion.Euler(2, 0, 3),
        velocity = new Vector3(0, 2, 60), angularVelocity = Vector3.up * yaw
    };
    [Test] public void CoastingMovesRatherThanFreezingAndExpiresAtHalfASecondOfSourceAge()
    {
        using var peer = Peer(10);
        var visual = new Drive424ClonePresentation(); visual.Capture(peer, Motion(), 10.1, .1f);
        Assert.That(visual.TryContinue(peer, 10.3, Drive424PairPredictionFailure.AgeTooOld, out var pose), Is.True);
        Assert.That(pose.position.z, Is.EqualTo(42).Within(.001));
        Assert.That(pose.position.y, Is.EqualTo(20.4).Within(.001));
        Assert.That(visual.TryContinue(peer, 10.499, Drive424PairPredictionFailure.NoFreshSnapshot, out _), Is.True);
        Assert.That(visual.TryContinue(peer, 10.501, Drive424PairPredictionFailure.NoFreshSnapshot, out _), Is.False);
    }
    [TestCase(.5f)] [TestCase(-.5f)] [TestCase(.00001f)]
    public void ContinuationUsesTheLastTurnRateWithoutGrowingAcceleration(float yaw)
    {
        using var peer = Peer(10); var visual = new Drive424ClonePresentation();
        var original = Motion(yaw); visual.Capture(peer, original, 10.1, .1f);
        Assert.That(visual.TryContinue(peer, 10.3, Drive424PairPredictionFailure.AgeTooOld, out var pose), Is.True);
        var turn = Quaternion.AngleAxis(yaw * .2f * Mathf.Rad2Deg, Vector3.up);
        Assert.That(Vector3.Distance(pose.velocity, turn * original.velocity), Is.LessThan(.001));
        Assert.That(Quaternion.Angle(pose.rotation, turn * original.rotation), Is.LessThan(.01));
        Assert.That(pose.velocity.magnitude, Is.EqualTo(original.velocity.magnitude).Within(.001));
        Assert.That(pose.position.x * Mathf.Sign(yaw), Is.GreaterThanOrEqualTo(10 * Mathf.Sign(yaw)));
    }
    [Test] public void TransitAgeAndSourceRateBoundTheContinuationIndependentlyOfRenderCadence()
    {
        using var peer = Peer(10, 2); var visual = new Drive424ClonePresentation();
        visual.Capture(peer, Motion(), 10, .2f); // 100 ms of source wall age before receipt.
        Assert.That(visual.TryContinue(peer, 10.3, Drive424PairPredictionFailure.AgeTooOld, out var pose), Is.True);
        Assert.That(pose.position.z, Is.EqualTo(66).Within(.001));
        for (int frame = 1; frame <= 30; frame++)
            visual.TryContinue(peer, 10 + frame * .01, Drive424PairPredictionFailure.AgeTooOld, out _);
        visual.TryContinue(peer, 10.3, Drive424PairPredictionFailure.AgeTooOld, out var repeated);
        Assert.That(repeated.position, Is.EqualTo(pose.position));
        Assert.That(visual.TryContinue(peer, 10.401, Drive424PairPredictionFailure.AgeTooOld, out _), Is.False);
    }
    [Test] public void ReturningOneMetreBehindTheCoastBlendsInsteadOfSnapping()
    {
        using var peer = Peer(10); var visual = new Drive424ClonePresentation();
        var smoothing = new Drive424CorrectionSmoothing(); visual.Capture(peer, Motion(), 10, .05f);
        Func<Drive424TrackingTarget, double, uint, Drive424TrackingTarget> apply = (target, time, sequence) =>
            smoothing.Apply(new Drive424CorrectionSmoothing.Frame { Target = target, ReferenceSequence = sequence,
                PoseSequence = sequence, MotionTime = time, RenderTime = time, SourceRateRatio = 1 }, true, 100);
        apply(Motion(), 10, 4);
        visual.TryContinue(peer, 10.2, Drive424PairPredictionFailure.AgeTooOld, out var coast);
        apply(coast, 10.2, 4);
        visual.TryContinue(peer, 10.21, Drive424PairPredictionFailure.AgeTooOld, out var continued);
        var returned = continued; returned.position.z -= 1;
        var recovered = apply(returned, 10.21, 5);
        Assert.That(Vector3.Distance(recovered.position, continued.position), Is.LessThan(.001), "First correction preserves continuity");
        for (int frame = 1; frame <= 30; frame++) {
            returned.position += returned.velocity * .01f;
            recovered = apply(returned, 10.21 + frame * .01, 5);
        }
        Assert.That(Vector3.Distance(recovered.position, returned.position), Is.LessThan(.02), "100 ms response settles the one metre correction within 300 ms");
    }
    [TestCase(Drive424PairPredictionFailure.ClockNotReady)]
    [TestCase(Drive424PairPredictionFailure.PhysicsTimeRewound)]
    [TestCase(Drive424PairPredictionFailure.AgeNegative)]
    [TestCase(Drive424PairPredictionFailure.AgeNonFinite)]
    [TestCase(Drive424PairPredictionFailure.NoVelocity)]
    public void InvalidTimingAndMissingMotionCannotStartVisualContinuation(Drive424PairPredictionFailure failure)
    {
        using var peer = Peer(10); var visual = new Drive424ClonePresentation();
        visual.Capture(peer, Motion(), 10, .05f);
        Assert.That(visual.TryContinue(peer, 10.2, failure, out _), Is.False);
    }
    [Test] public void ResetOtherPeerAndMissingHistoryCannotReuseAnOldPose()
    {
        using var peer = Peer(10); using var other = Peer(10);
        var visual = new Drive424ClonePresentation(); var failure = Drive424PairPredictionFailure.NoFreshSnapshot;
        Assert.That(visual.TryContinue(peer, 10.1, failure, out _), Is.False);
        visual.Capture(peer, Motion(), 10, .05f);
        Assert.That(visual.TryContinue(other, 10.1, failure, out _), Is.False);
        Assert.That(visual.TryContinue(peer, 9.9, failure, out _), Is.False);
        Set(peer, "ReferenceEpoch", peer.ReferenceEpoch + 1);
        Assert.That(visual.TryContinue(peer, 10.1, failure, out _), Is.False);
        visual.Capture(peer, Motion(), 10, .05f);
        typeof(Drive424PairClient).GetMethod("ResetPeerLease", Hidden).Invoke(peer, null);
        Assert.That(visual.TryContinue(peer, 10.1, failure, out _), Is.False);
    }
    [TestCase(20f)] [TestCase(100f)]
    public void NeitherDetailLevelRendersWithoutUsableDisplayMotion(float distance)
    {
        var root=new GameObject("No motion history");root.SetActive(false);
        using var peer=(Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient),true);
        try {
            root.AddComponent<Rigidbody>();var car=root.AddComponent<Perrinn424CarController>();
            var input=root.AddComponent<Drive424PairInput>();input.Client=peer;
            var graphic=GameObject.CreatePrimitive(PrimitiveType.Cube);graphic.transform.SetParent(root.transform,false);
            Set(peer,"HasSnapshot",true);Set(peer,"ReceivedAt",Drive424PairClient.Now);
            var detail=new Drive424CloneDetail(car,input);
            detail.Step(Vector3.right*distance,Drive424PairClient.Now);
            Assert.That(input.PresentationVisible,Is.False);
            Assert.That(graphic.GetComponent<Renderer>().forceRenderingOff,Is.True);
            Assert.That(peer.HasFreshSnapshot,Is.True,"Fresh packets alone do not imply usable display motion");
        } finally {Object.DestroyImmediate(root);}
    }
    [TestCase(100f)] [TestCase(20f)]
    public void BothDetailLevelsRemainVisibleDuringBriefGapsAndNeverExtendPhysicsPrediction(float distance)
    {
        var root = new GameObject("Inactive dropout rig"); root.SetActive(false);
        using var peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        try {
            var body = root.AddComponent<Rigidbody>(); var car = root.AddComponent<Perrinn424CarController>();
            var input = root.AddComponent<Drive424PairInput>(); input.Client = peer;
            var graphic = GameObject.CreatePrimitive(PrimitiveType.Cube); graphic.transform.SetParent(root.transform, false);
            var renderer = graphic.GetComponent<Renderer>(); double now = Drive424PairClient.Now;
            for (uint seq = 1; seq <= 4; seq++) {
                var state = new Drive424PairProtocol.State { sequence = seq, slot = 1, timed = true, sentAt = now,
                    sourceTime = 10 + seq * .05, simulationRate = 1, position = new Vector3(1000, 1000, 1000 + seq * 3),
                    rotation = Quaternion.identity, velocity = Vector3.forward * 60 };
                typeof(Drive424PairClient).GetMethod("Accept", Hidden).Invoke(peer, new object[] { state, now, 0d });
            }
            var detail = new Drive424CloneDetail(car, input) { CameraObserved = true };
            var observer = peer.Latest.position + Vector3.right * distance;
            Action<double> step = age => {
                Set(peer, "ReceivedAt", Drive424PairClient.Now - age);
                Set(peer, "TrackingReceivedAt", now - .05);
                Set(peer, "TrackingTimeAnchor", new Drive424PairTimeAnchor { valid = true, sequence = peer.TrackingState.sequence,
                    fixedTime = age, wallAge = age, localRate = 1 });
                typeof(Drive424CloneDetail).GetMethod("StepAt", Hidden).Invoke(detail,
                    new object[] { observer, now + age - .05, age, age, 0f });
            };
            step(.05); Assert.That(renderer.forceRenderingOff, Is.False);
            step(.2); Assert.That(renderer.forceRenderingOff, Is.False); Assert.That(detail.PredictionValid, Is.False);
            step(.3); var position = body.position;
            Assert.That(renderer.forceRenderingOff, Is.False); Assert.That(detail.Level, Is.EqualTo(Drive424CloneDetailLevel.Predicted));
            Assert.That(input.PhysicsActive, Is.False); Assert.That(body.detectCollisions, Is.False);
            step(.4); Assert.That(body.position.z, Is.GreaterThan(position.z + 5));
            Assert.That(Drive424PairTargetPrediction.TryPredict(peer, input.ClockMode, now + .35, .4,
                out _, out _, out _, out _, out _), Is.False);
            detail.SetRendering(false); Assert.That(renderer.forceRenderingOff, Is.True);
            detail.SetRendering(true); Assert.That(renderer.forceRenderingOff, Is.False);
            step(.501); Assert.That(renderer.forceRenderingOff, Is.True);
            if (distance == 100) {
                // Fresh receipt must bypass the hidden tier's 200 ms pose throttle.
                detail.CameraObserved = false;
                Set(peer, "ReceivedAt", Drive424PairClient.Now - .05);
                Set(peer, "TrackingReceivedAt", now + .45);
                Set(peer, "TrackingTimeAnchor", new Drive424PairTimeAnchor { valid = true, sequence = peer.TrackingState.sequence,
                    fixedTime = .5, wallAge = .05, localRate = 1 });
                typeof(Drive424CloneDetail).GetMethod("StepAt", Hidden).Invoke(detail,
                    new object[] { observer, now + .5, .5, .5, 0f });
                Assert.That(renderer.forceRenderingOff, Is.False);
                Assert.That(detail.PredictionValid, Is.True);
            }
        } finally { Object.DestroyImmediate(root); }
    }
}
