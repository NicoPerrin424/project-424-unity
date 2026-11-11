#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;
using Perrinn.Drive424.Editor;

public class Drive424SharedTrackingTests
{
    static Drive424PairProtocol.State State(uint sequence, double t, Vector3 p, Vector3 v, float heading = 0) => new Drive424PairProtocol.State {
        sequence = sequence, sourceTime = t, sentAt = t + 100, position = p, velocity = v,
        rotation = Quaternion.Euler(15, heading, -12), angularVelocity = new Vector3(.2f, .1f, -.3f),
        timed = true, simulationRate = 1
    };
    [Test]
    public void EchoAndPairAdaptersProduceIdenticalTargetsAcrossIrregularSamplesAndRelocation()
    {
        var echo = new Drive424ReferenceFilter(); var pair = new Drive424TrackingFilter();
        double t = 0;
        for (uint n = 1; n <= 160; n++) {
            t += n % 3 == 0 ? .1 : .05;
            float x = n == 80 ? 5000 : (float)(30 * t + .4 * t * t);
            var state = State(n, t, new Vector3(x, Mathf.Sin((float)t), 2), new Vector3(30 + .8f * (float)t, 0, 0), (float)t * 2);
            var input = new Drive424InputProtocol.State { sequence = n, sentAt = state.sentAt, position = state.position,
                heading = Mathf.DeltaAngle(0, state.rotation.eulerAngles.y), hasHorizontalVelocity = true,
                horizontalVelocity = new Vector2(state.velocity.x, state.velocity.z) };
            Assert.That(pair.Push(Drive424TrackingReference.FromPair(state), t), Is.EqualTo(echo.Push(input, t)));
            foreach (float age in new[] { 0f, .04f, .14f }) {
                pair.PredictMotion(age, out var pp, out var pv, out float ph, out float pw);
                echo.PredictMotion(age, out var ep, out var ev, out float eh, out float ew);
                Assert.That(Vector3.Distance(pp, ep), Is.LessThan(.00001));
                Assert.That(Vector3.Distance(pv, ev), Is.LessThan(.00001));
                Assert.That(ph, Is.EqualTo(eh).Within(.00001)); Assert.That(pw, Is.EqualTo(ew).Within(.00001));
            }
        }
    }
    [Test]
    public void CloneModeKeepsLocalSlopeAndYawOnlyWhileAttitudeExperimentChangesOnlyAttitude()
    {
        var clone = new Drive424TrackingFilter(); var old = new Drive424PairPrediction();
        for (uint n = 1; n <= 4; n++) {
            var state = State(n, n * .05, Vector3.right * (n * 2), Vector3.right * 40, n);
            clone.Push(Drive424TrackingReference.FromPair(state), state.sourceTime); old.Push(state);
        }
        Quaternion local = Quaternion.Euler(-4, 5, 7);
        var baseline = Drive424PairTracking.Predict(Drive424PairTrackingMode.CloneTracking, clone, old, .07f, .07f, local);
        var attitude = Drive424PairTracking.Predict(Drive424PairTrackingMode.FullAttitudeOnly, clone, old, .07f, .07f, local);
        Assert.That(baseline.position, Is.EqualTo(attitude.position)); Assert.That(baseline.velocity, Is.EqualTo(attitude.velocity));
        Assert.That(baseline.angularVelocity.x, Is.Zero); Assert.That(baseline.angularVelocity.z, Is.Zero);
        Assert.That(Quaternion.Angle(baseline.rotation, attitude.rotation), Is.GreaterThan(5));
        float originalTilt = Vector3.Dot(local * Vector3.up, Vector3.up);
        Assert.That(Vector3.Dot(baseline.rotation * Vector3.up, Vector3.up), Is.EqualTo(originalTilt).Within(.00001));
    }
    [Test]
    public void OriginalModeMatchesPreviousPredictorAndDoesNotNeedTheCloneFilter()
    {
        var predictor = new Drive424PairPrediction();
        predictor.Push(State(1, 1, Vector3.zero, Vector3.forward * 20));
        predictor.Push(State(2, 1.05, Vector3.forward, Vector3.forward * 22));
        predictor.Predict(.08f, out var p, out var q, out var v, out var w);
        var actual = Drive424PairTracking.Predict(Drive424PairTrackingMode.OriginalMultiplayer, null, predictor, 0, .08f, Quaternion.identity);
        Assert.That(actual.position, Is.EqualTo(p)); Assert.That(actual.rotation, Is.EqualTo(q));
        Assert.That(actual.velocity, Is.EqualTo(v)); Assert.That(actual.angularVelocity, Is.EqualTo(w));
        var predictionOnly = Drive424PairTracking.Predict(Drive424PairTrackingMode.OriginalPredictionOnly, null, predictor, 0, .08f, Quaternion.identity);
        Assert.That(predictionOnly.position, Is.EqualTo(p)); Assert.That(predictionOnly.velocity, Is.EqualTo(v));
        Assert.That(predictionOnly.angularVelocity.x, Is.Zero); Assert.That(predictionOnly.angularVelocity.z, Is.Zero);
    }
    [Test]
    public void GateAggregationRetainsEveryToggleForTenMinutesWithoutAnEventPerToggle()
    {
        var gates = new Drive424PairGateDiagnostics();
        for (int n = 0; n < 300000; n++) gates.Observe(n % 2 == 0
            ? Drive424PairCollisions.GateReason.TrackingError : Drive424PairCollisions.GateReason.Settling, .002);
        Assert.That(gates.Transitions, Is.EqualTo(299999));
        Assert.That(gates.Seconds(Drive424PairCollisions.GateReason.TrackingError), Is.EqualTo(300).Within(.0001));
        Assert.That(gates.Seconds(Drive424PairCollisions.GateReason.Settling), Is.EqualTo(300).Within(.0001));
    }
    [Test]
    public void TimingCaptureGrantIsBoundToTheExactLaunchAndDeadline()
    {
        const long now = 1800000000000, deadline = now + 600000;
        var admission = new Drive424PairAdmission {
            accountUid = "admin", sessionId = new string('a', 32), trackId = "silverstone",
            slot = 1, expiresAt = now + 28800000, ticket = "test-admission"
        };
        // Public key and signature generated by the callable's Node crypto algorithm.
        const string key = "{\"modulus\":\"neuMZe7GT/ga5WMW6tYjAIN8dxJfEwoD4zF65gzI/To4WGV9B5EAcNdb7YAdSkU2Rgq0zTYtdTWiUNeDT4336xjXLXma1xbR4gSaFBSjIZOq7cUcsqIp7O9yHWAvSt0at23rdXu1YNw83r+vYq83W3vKjVILTY9mMKlg8wktoP5geIeJeaw1KErura7227uB58PsgfvVRzp4KbP8AzLm6HIF6B8ZgQm0xu17Iz0J8sJBThwuBp0PL2vy9yu3nLwSZF8Q8XRlPffYDdFe6a54V/9iWPOTUDpips0sJ8k/6CzSmwNXVpcLJcnWop8ME6iwjvVMImmizunXBvEYPX4ZSw==\",\"exponent\":\"AQAB\"}";
        admission.timingCaptureGrant = "1800000600000.lUYAb8L82ykuk4iFxMjVoEOI4gxeFtvICTf5K6CXNdJ8koQuu0MxbZ3Wr61Fei23073ly7uAKTcuuPyLgLu2z9MsSIakklrChz8iDNHP1AlVZ535SqHsxS4e/xqPEyg/qRtQM/D15tO0zpD/m+9wLR68VnYIvI08Mjhkab5GG+BcMizbbr3gbmpCaIiKGKiim5myrFnnvNrtpPuJHcePVtv4Sdc9wA+/1pRfuXFnNri8AYXDuLxTXwMFKaruvSkgcUwg5/bX2stHe1m7/L4bKA5xluC03U4YwlX9p7uhuDA90580VyFGxPrItLJWW4dHkUhzD8t9EHu6QUHjfEr+Bg==";
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.EqualTo(deadline));
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, deadline), Is.Zero);
        admission.trackId = "le-mans";
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.Zero);
        admission.trackId = "silverstone";
        admission.ticket = "different-launch";
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.Zero);
        admission.timingCaptureGrant = null;
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.Zero);
    }
    [Test]
    public void LiveTimingGrantBindsTheProtocolAndExactSeatLease()
    {
        const long now = 1800000000000, deadline = now + 600000;
        var admission = new Drive424PairAdmission {
            protocol = "D4S1", accountUid = "admin", sessionId = new string('a', 32), trackId = "silverstone",
            slot = 4, expiresAt = now + 28800000, leaseId = new string('b', 32), ticket = "test-admission"
        };
        // Public key and signature from the server's Node crypto algorithm.
        const string key = "{\"modulus\":\"rxoEhLO1igJwDg4VvhfhCc6TLSrmURRRt+hOVpAP8C6CSn0VBsD+gLoWIVqtLFHJfI9CcsC1vTGPdxH8ImGshjOloZYdiSRxtd/v+Jpi6B+O18Q9oW1fuo67XVHNTRqZZ7A7AMdVPkFFY3G4/6y8NldA37ZQn8Zyu0LuWWfquotQyA6NTVVo9fB4j/c2aL6tGdS/VRH/W2F3wfbrUnZALvGVIPTT2iaHdoeHheXultINIET8t26SLwYVz0ICFFEN83n8kxD7Kvs6JMVRqHo5J21N9OAA1D21IymNl9FEgChhXTiJdy60xA11+r1TomScXSPrf29fLGSKw3gP+ybRjw==\",\"exponent\":\"AQAB\"}";
        admission.timingCaptureGrant = "1800000600000.QwFa8bOf85r2wMLPlw7jFaUQNLd3zzGz0iEbw7dvlAAgXU6sf9ALKl0UU8nT+NAhrA8/DKKLj20UZ+p2s3d8MdTNacLDMX8r8juEOILQvFG5m/3oPvQ8IxkdMRNDe8YwgrhtzIDbCdCCPTiap9tBTWnsulSXra/WwRGdJ/SQCacNBsVz7PPlpT5EDF0W7EdaY5q+/MCfzOt/8Z6kakWPs+473VDpkuRJ4K1CO3UfNkV04OoURXeqtyYzkPX53IgYQ0fW4t7gQO8nvRtsCz3tORY8PEEC4hihAX+4u1SpIKLuNnPIESBkTwFDpDgAJE8/aLkkXk2P6wI/sdOKfSVtiw==";
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.EqualTo(deadline));
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, deadline), Is.Zero);
        admission.leaseId = new string('c', 32);
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.Zero);
        admission.leaseId = new string('b', 32);
        admission.protocol = "D4P1";
        Assert.That(Drive424TimingCapture.VerifyGrant(admission, key, now), Is.Zero);
    }
    [Test]
    public void GateDetailsPreserveShortDropoutsAndSplitReenableDelays()
    {
        var gates = new Drive424PairGateDiagnostics();
        var invalid = Drive424PairCollisions.Blocker.InvalidPrediction;
        var age = Drive424PairPredictionFailure.AgeTooOld;
        gates.CountDisable(invalid, age);
        gates.ObserveBlocker(invalid, age, true, .002);
        gates.ObserveBlocker(Drive424PairCollisions.Blocker.Confidence, Drive424PairPredictionFailure.None, false, .010);
        gates.ObserveBlocker(Drive424PairCollisions.Blocker.BoundsCheckPending, Drive424PairPredictionFailure.None, false, .020);
        gates.ObserveBlocker(Drive424PairCollisions.Blocker.Overlap, Drive424PairPredictionFailure.None, false, .004);
        var sample = new Drive424PairCapture.Sample();
        gates.AddDetails(ref sample);

        gates.CountDisable(invalid, age);
        Assert.That(sample.collisionDisableCounts[(int)invalid], Is.EqualTo(1));
        Assert.That(sample.collisionPredictionDisableCounts[(int)age], Is.EqualTo(1));
        Assert.That(sample.collisionPredictionFailureSeconds[(int)age], Is.EqualTo(.002));
        Assert.That(sample.collisionAgeLimitWithNewerSnapshotSeconds, Is.EqualTo(.002));
        Assert.That(sample.collisionBlockerSeconds[(int)Drive424PairCollisions.Blocker.Confidence], Is.EqualTo(.010));
        Assert.That(sample.collisionBlockerSeconds[(int)Drive424PairCollisions.Blocker.BoundsCheckPending], Is.EqualTo(.020));
        Assert.That(sample.collisionBlockerSeconds[(int)Drive424PairCollisions.Blocker.Overlap], Is.EqualTo(.004));
    }
    [Test]
    public void SnapshotTimingBatchKeepsSendAndPollTimesForPacketsDrainedTogether()
    {
        var batch = new Drive424PairCapture.SnapshotTimingBatch(10);
        var state = new Drive424PairProtocol.State { timed = true, sentAt = 20, poseAge = .002, sequence = 50 };
        for (int i = 0; i <= Drive424PairCapture.SnapshotTimingBatch.Capacity; i++) {
            batch.Observe(state, 10.1, .035, 1);
            state.sentAt += .05;
            state.sequence += 50;
        }
        var sample = new Drive424PairCapture.Sample();
        batch.AddTo(ref sample);
        Assert.That(sample.snapshotTimings, Has.Length.EqualTo(Drive424PairCapture.SnapshotTimingBatch.Capacity));
        Assert.That(sample.snapshotTimingsOmitted, Is.EqualTo(1));
        Assert.That(sample.snapshotTimings[0].processedAtMs, Is.EqualTo(100));
        Assert.That(sample.snapshotTimings[1].processedAtMs, Is.EqualTo(100));
        Assert.That(sample.snapshotTimings[0].pollGapMs, Is.EqualTo(35));
        Assert.That(sample.snapshotTimings[0].poseAgeMs, Is.EqualTo(2));
        Assert.That(sample.snapshotTimings[1].peerSentAt, Is.EqualTo(20.05));
        Assert.That(sample.snapshotTimings[1].sequence, Is.EqualTo(100));
        Assert.That(sample.snapshotTimings[1].epoch, Is.EqualTo(1));
        batch.Observe(state, 10.2, .005, 2);
        var next = JsonUtility.FromJson<Drive424PairCapture.Sample>(JsonUtility.ToJson(SnapshotSample(batch)));
        Assert.That(next.snapshotTimings, Has.Length.EqualTo(1));
        Assert.That(next.snapshotTimings[0].processedAtMs, Is.EqualTo(200));
        Assert.That(next.snapshotTimings[0].epoch, Is.EqualTo(2));
        Assert.That(sample.snapshotTimings[0].processedAtMs, Is.EqualTo(100));
        Assert.That(SnapshotSample(batch).snapshotTimings, Is.Empty);
    }
    static Drive424PairCapture.Sample SnapshotSample(Drive424PairCapture.SnapshotTimingBatch batch)
    {
        var sample = new Drive424PairCapture.Sample();
        batch.AddTo(ref sample);
        return sample;
    }
    [Test]
    public void JournalFlushesAnIncompleteCaptureWhileRunningThenCompletesAndNeverOverwrites()
    {
        string dir = Path.Combine(Path.GetTempPath(), "drive424-journal-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "capture.jsonl");
        var journal = new Drive424PairCaptureJournal(path, new Drive424PairCapture.Metadata { trackingMode = "CloneTracking" }, Drive424PairClient.Now);
        try {
            Assert.That(journal.Add(new Drive424PairCapture.Sample { trackingError = .12f }, Drive424PairClient.Now), Is.True);
            Assert.That(SpinWait.SpinUntil(() => File.Exists(path) && new FileInfo(path).Length > 0, 2500), Is.True);
            Assert.That(SpinWait.SpinUntil(() => File.ReadAllText(path).Contains("\"kind\":\"sample\""), 2500), Is.True, "A live sample must be flushed before capture stops.");
            Assert.That(File.ReadAllText(path), Does.Contain("metadata"));
            Assert.That(File.ReadAllText(path), Does.Not.Contain("\"kind\":\"end\""));
            journal.Mark("user-marker", Drive424PairClient.Now); journal.Finish("user-stopped", 1, 1);
            Assert.That(journal.Completion.Wait(3000), Is.True); Assert.That(journal.Error, Is.Null);
            var lines = File.ReadAllLines(path); Assert.That(lines.Length, Is.EqualTo(4));
            Assert.That(lines.Last(), Does.Contain("\"complete\":true"));
            Assert.That(journal.Add(default, Drive424PairClient.Now), Is.False);
            using (var duplicate = new Drive424PairCaptureJournal(path, new Drive424PairCapture.Metadata(), Drive424PairClient.Now)) {
                Assert.That(duplicate.Completion.Wait(3000), Is.True); Assert.That(duplicate.Error, Is.EqualTo("capture-write-failed"));
            }
            Assert.That(File.ReadAllLines(path).Length, Is.EqualTo(4));
        } finally {
            journal.Finish("test-ended", 1, 1); journal.Completion.Wait(3000); journal.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
    [Test]
    public void PairRecoveryWaitsForDistinctReferencesThenMovesOnlyCloneAndPreservesMomentum()
    {
        var owner = new GameObject("Recovery owner"); owner.SetActive(false);
        var remote = new GameObject("Recovery clone"); remote.SetActive(false);
        try {
            owner.transform.position = new Vector3(-20, 3, 0);
            var body = remote.AddComponent<Rigidbody>(); body.rotation = Quaternion.Euler(12, 20, -8);
            body.velocity = new Vector3(0, 0, 80); body.angularVelocity = new Vector3(.1f, .2f, .3f);
            var input = remote.AddComponent<Drive424PairInput>();
            var target = new Drive424TrackingTarget { position = new Vector3(90, 2, 0), rotation = Quaternion.Euler(0, 45, 0) };
            var expectedRotation = Drive424AxleTracking.HeadingRotation(body.rotation, 45);
            Assert.That(input.RecoverPosition(true, true, 1, target), Is.True);
            Assert.That(input.RecoveryPending, Is.True); Assert.That(input.CorrectionActive, Is.False);
            Assert.That(body.position, Is.EqualTo(Vector3.zero));
            for (int n = 0; n < 20; n++) input.RecoverPosition(true, false, 1, target);
            Assert.That(input.PositionResetCount, Is.Zero);
            input.RecoverPosition(true, true, 1.05, target);
            Assert.That(input.PositionResetCount, Is.Zero);
            input.RecoverPosition(true, true, 1.10, target);
            Assert.That(input.PositionResetCount, Is.EqualTo(1));
            Assert.That(body.position, Is.EqualTo(target.position));
            Assert.That(Quaternion.Angle(body.rotation, expectedRotation), Is.LessThan(.01));
            Assert.That(body.velocity, Is.EqualTo(new Vector3(0, 0, 80)));
            Assert.That(body.angularVelocity, Is.EqualTo(new Vector3(.1f, .2f, .3f)));
            Assert.That(owner.transform.position, Is.EqualTo(new Vector3(-20, 3, 0)));
            Assert.That(input.RecoveryPending, Is.False);
            Assert.That(input.RecoverPosition(true, false, 1.10, target), Is.False);
        } finally { UnityEngine.Object.DestroyImmediate(remote); UnityEngine.Object.DestroyImmediate(owner); }
    }
    [Test]
    public void RecoveryInvalidReferenceBreaksConfirmationAndQuarterMetreDoesNotTriggerReset()
    {
        var gate = new Drive424TrackingRecovery();
        gate.ShouldReset(true, true, 1, 90); gate.ShouldReset(true, true, 1.05, 90);
        Assert.That(gate.ShouldReset(false, true, 1.1, 90), Is.False);
        Assert.That(gate.ShouldReset(true, true, 1.15, 90), Is.False);
        Assert.That(gate.ShouldReset(true, true, 1.2, .25f), Is.False);
        Assert.That(gate.ShouldReset(true, true, 1.3, 2.5f), Is.False);
    }
    [Test]
    public void RecoveryDisablesPreviouslyEnabledCollisionsAndRequiresSettlingAndClearBoundsAgain()
    {
        var owner = new GameObject("Recovery collision owner"); owner.SetActive(false);
        var remote = new GameObject("Recovery collision clone"); remote.SetActive(false);
        try {
            owner.AddComponent<Rigidbody>(); remote.AddComponent<Rigidbody>();
            owner.AddComponent<BoxCollider>(); remote.AddComponent<BoxCollider>();
            var a = owner.AddComponent<Perrinn424CarController>(); var b = remote.AddComponent<Perrinn424CarController>();
            var input = remote.AddComponent<Drive424PairInput>();
            var collisions = remote.AddComponent<Drive424PairCollisions>(); collisions.Configure(a, b, input);
            // Active colliders are required for the bounds checks; controllers remain disabled.
            a.enabled = b.enabled = false; input.enabled = collisions.enabled = false;
            owner.transform.position = Vector3.left * 20;
            owner.SetActive(true); remote.SetActive(true); Physics.SyncTransforms();
            for (int n = 0; n <= 3; n++) collisions.Evaluate(true, 1 + n * .1, .1f);
            Assert.That(collisions.IsColliding, Is.True);
            collisions.SuspendForRecovery();
            Assert.That(collisions.IsColliding, Is.False);
            Assert.That(Physics.GetIgnoreCollision(owner.GetComponent<BoxCollider>(), remote.GetComponent<BoxCollider>()), Is.True);
            for (int n = 0; n <= 2; n++) collisions.Evaluate(true, 2 + n * .1, .1f);
            Assert.That(collisions.IsColliding, Is.False);
            remote.transform.position = owner.transform.position; Physics.SyncTransforms();
            collisions.Evaluate(true, 2.3, .1f);
            Assert.That(collisions.Reason, Is.EqualTo(Drive424PairCollisions.GateReason.Overlap));
            remote.transform.position = Vector3.zero; Physics.SyncTransforms(); collisions.Evaluate(true, 2.4, .1f);
            Assert.That(collisions.IsColliding, Is.True);
        } finally { UnityEngine.Object.DestroyImmediate(remote); UnityEngine.Object.DestroyImmediate(owner); }
    }

    [Test]
    public void PhysicsStepClockAdvancesWithinOneWallFrameAndRejectsExpiredOrMismatchedAnchors()
    {
        var state = State(5, 1, Vector3.zero, Vector3.right); state.simulationRate = 1;
        var anchor = new Drive424PairTimeAnchor { valid = true, sequence = 5, fixedTime = 10, wallAge = .03, localRate = 1 };
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.002, anchor, out float first), Is.True);
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.004, anchor, out float second), Is.True);
        Assert.That(second - first, Is.EqualTo(.002).Within(.000001));
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.121, anchor, out _), Is.False);
        anchor.sequence = 4;
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.002, anchor, out _), Is.False);
        anchor.sequence = 5; anchor.valid = false;
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.002, anchor, out _), Is.False);
    }
    [Test]
    public void PhysicsStepClockAccountsForLocalAndSourceSimulationRates()
    {
        var state = State(5, 1, Vector3.zero, Vector3.right); state.simulationRate = .5f;
        var anchor = new Drive424PairTimeAnchor { valid = true, sequence = 5, fixedTime = 10, wallAge = .03, localRate = .5f };
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.01, anchor, out float age), Is.True);
        Assert.That(age, Is.EqualTo(.025).Within(.000001));
        anchor.localRate = 0;
        Assert.That(Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime, null, state, 100, 10.01, anchor, out _), Is.False);
    }
    [Test]
    public void LiveSwitchesAreIndependentAndRecordedOnlyOnActualChange()
    {
        var go = new GameObject("Live tracking options"); go.SetActive(false);
        try {
            var input = go.AddComponent<Drive424PairInput>(); var runtime = go.AddComponent<Drive424PairRuntime>();
            int changes = 0; string latest = null; runtime.DiagnosticEvent += value => { changes++; latest = value; };
            runtime.SetTrackingOptions(Drive424PairTrackingMode.FullAttitudeOnly, Drive424PairClockMode.PhysicsStepTime);
            Assert.That(changes, Is.EqualTo(1)); Assert.That(latest, Does.Contain("FullAttitudeOnly:PhysicsStepTime"));
            runtime.SetTrackingOptions(Drive424PairTrackingMode.FullAttitudeOnly, Drive424PairClockMode.PhysicsStepTime);
            Assert.That(changes, Is.EqualTo(1));
            runtime.SetTrackingOptions(Drive424PairTrackingMode.OriginalPredictionOnly, runtime.ClockMode);
            Assert.That(runtime.ClockMode, Is.EqualTo(Drive424PairClockMode.PhysicsStepTime));
            Assert.That(runtime.TrackingMode, Is.EqualTo(Drive424PairTrackingMode.OriginalPredictionOnly));
            Assert.That(input.SetTrackingOptions(Drive424PairTrackingMode.FullAttitudeOnly, Drive424PairClockMode.PhysicsStepTime), Is.True);
            Assert.That(input.CorrectionActive, Is.False); Assert.That(input.RecoveryPending, Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => input.SetTrackingOptions((Drive424PairTrackingMode)99, input.ClockMode));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void GhostMaterialsPreservePaintAndRestoreOriginalMaterialsWithoutChangingAssets()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var original = new Material(Shader.Find("Standard")); original.color = Color.blue;
        var renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = original;
        var paint = new MaterialPropertyBlock(); paint.SetColor("_Color", Color.red); renderer.SetPropertyBlock(paint, 0);
        try {
            using (var visible = new Drive424PairVisibility(go)) {
                visible.SetSolid(false); var ghost = renderer.sharedMaterial;
                Assert.That(ghost, Is.Not.SameAs(original));
                Assert.That(ghost.shader.name, Is.EqualTo("PERRINN/Paired Car Ghost"));
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(ghost.shader), Is.False);
                Assert.That(ghost.GetFloat("_CollisionOpacity"), Is.EqualTo(.55f).Within(.001));
                Assert.That(ghost.renderQueue, Is.EqualTo(3000)); Assert.That(original.color, Is.EqualTo(Color.blue));
                renderer.GetPropertyBlock(paint, 0); Assert.That(paint.GetColor("_Color"), Is.EqualTo(Color.red));
                visible.SetSolid(false); Assert.That(renderer.sharedMaterial, Is.SameAs(ghost));
                visible.SetSolid(true); Assert.That(renderer.sharedMaterial, Is.SameAs(original));
                visible.SetSolid(false);
            }
            Assert.That(renderer.sharedMaterial, Is.SameAs(original));
        } finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(original); }
    }

    [Test]
    public void CollisionConfidenceKeepsContactAndConfidenceDuringBriefErrorNoise()
    {
        var confidence = new Drive424CollisionConfidence();
        for (int n = 0; n <= 25; n++) confidence.Observe(true, .1f, n * .01);
        Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
        Assert.That(confidence.Observe(true, .401f, .26), Is.True);
        Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
        Assert.That(confidence.Observe(true, .1f, .27), Is.True);
        Assert.That(confidence.Observe(true, .1f, .28), Is.True);
        Assert.That(confidence.Observe(false, .1f, .29), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
        Assert.That(confidence.Observe(true, .1f, .30), Is.False);
        Assert.That(confidence.Observe(true, float.PositiveInfinity, .31), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
    }
    [Test]
    public void LongErrorsAndEvaluationGapsDiscardCollisionConfidence()
    {
        var confidence = new Drive424CollisionConfidence();
        for (int n = 0; n <= 25; n++) confidence.Observe(true, .1f, n * .01);
        confidence.Observe(true, .5f, .35); confidence.Observe(true, .5f, .4); confidence.Observe(true, .5f, .5); confidence.Observe(true, .5f, .55);
        Assert.That(confidence.Fraction, Is.Zero);
        Assert.That(confidence.Observe(true, .1f, .56), Is.False);
        Assert.That(confidence.Observe(true, .1f, 2), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
        for (int n = 1; n <= 25; n++) confidence.Observe(true, .1f, 2 + n * .01);
        Assert.That(confidence.Fraction, Is.EqualTo(1).Within(.00001));
        confidence.Reset(); Assert.That(confidence.Observe(true, .1f, 3), Is.False);
    }

    [Test]
    public void ErrorGraphRetainsSinglePhysicsStepPeakAndInvalidPredictionBetweenPlottedPoints()
    {
        var window = new Drive424PairErrorWindow();
        for (int n = 0; n < 25; n++) window.Observe(n == 10 ? .9f : .1f, false);
        var sample = window.Take();
        Assert.That(sample.last, Is.EqualTo(.1f)); Assert.That(sample.minimum, Is.EqualTo(.1f));
        Assert.That(sample.maximum, Is.EqualTo(.9f)); Assert.That(sample.invalid, Is.False);
        Assert.That(window.Take().observed, Is.False);
        window.Observe(float.PositiveInfinity, true); window.Observe(.2f, false);
        sample = window.Take(); Assert.That(sample.invalid, Is.True);
        Assert.That(sample.last, Is.EqualTo(.2f)); Assert.That(sample.maximum, Is.EqualTo(.2f));
    }

    [TestCase(Drive424PairControlRate.PhysicsStep, 500)]
    [TestCase(Drive424PairControlRate.Hz100, 100)]
    [TestCase(Drive424PairControlRate.Hz50, 50)]
    [TestCase(Drive424PairControlRate.Hz25, 25)]
    public void ControlCadenceProducesRequestedCountWithoutChangingPhysicsStep(Drive424PairControlRate rate, int expected)
    {
        var cadence = new Drive424PairControlCadence(); int count = 0; float elapsed = 0;
        for (int n = 0; n < 500; n++) if (cadence.Tick(rate, n * .002, .002f, out float step)) { count++; elapsed = step; }
        Assert.That(count, Is.EqualTo(expected));
        Assert.That(elapsed, Is.EqualTo(1f / expected).Within(.000001));
        Assert.That(cadence.Tick(rate, 3, .002f, out elapsed), Is.True);
        if (rate != Drive424PairControlRate.PhysicsStep) Assert.That(cadence.Tick(rate, 3.002, .002f, out _), Is.False, "No catch-up burst");
        cadence.Reset(); Assert.That(cadence.Tick(rate, 3.004, .002f, out _), Is.True);
    }
    [Test]
    public void ExplicitControllerStepPreservesIntegralGainPerSecondAcrossRates()
    {
        var one = new GameObject("Fast controller body"); var two = new GameObject("Slow controller body");
        try {
            var a = one.AddComponent<Rigidbody>(); var b = two.AddComponent<Rigidbody>(); a.useGravity = b.useGravity = false;
            var fast = new Perrinn424.AutopilotSystem.PositionCorrector { enabled = true, kp = 0, ki = 100, kd = 0, PlanarForceLimitsEnabled = false };
            var slow = new Perrinn424.AutopilotSystem.PositionCorrector { enabled = true, kp = 0, ki = 100, kd = 0, PlanarForceLimitsEnabled = false };
            fast.Init(a); slow.Init(b);
            for (int n = 0; n < 500; n++) fast.CorrectPlanarAtPoint(Vector3.right, Vector3.zero, Vector3.zero, .002f);
            for (int n = 0; n < 25; n++) slow.CorrectPlanarAtPoint(Vector3.right, Vector3.zero, Vector3.zero, .04f);
            Assert.That(Vector3.Distance(fast.PlanarI, slow.PlanarI), Is.LessThan(.002));
            Assert.That(slow.PlanarI.x, Is.EqualTo(100).Within(.002));
        } finally { UnityEngine.Object.DestroyImmediate(one); UnityEngine.Object.DestroyImmediate(two); }
    }
    [Test]
    public void HeldForceContinuesEveryPhysicsStepRatherThanLosingAverageImpulse()
    {
        bool automatic = Physics.autoSimulation; Physics.autoSimulation = false;
        var go = new GameObject("Held correction force");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false; body.mass = 1000;
            var control = new Perrinn424.AutopilotSystem.PositionCorrector { enabled = true, kp = 1000, ki = 0, kd = 0, PlanarForceLimitsEnabled = false };
            control.Init(body); control.CorrectPlanarAtPoint(Vector3.right, Vector3.zero, Vector3.zero, .04f);
            Physics.Simulate(.002f);
            for (int n = 1; n < 500; n++) { control.HoldPlanarAtPoint(Vector3.zero); Physics.Simulate(.002f); }
            Assert.That(body.velocity.x, Is.EqualTo(1).Within(.005));
        } finally { Physics.autoSimulation = automatic; UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void LiveRateSwitchPreservesModeAndClockAndEmitsOneEventPerChange()
    {
        var go = new GameObject("Live rate switch"); go.SetActive(false);
        try {
            var runtime = go.AddComponent<Drive424PairRuntime>();
            runtime.SetTrackingOptions(Drive424PairTrackingMode.OriginalPredictionOnly, Drive424PairClockMode.PhysicsStepTime);
            int count = 0; string message = null; runtime.DiagnosticEvent += value => { count++; message = value; };
            runtime.SetControlRate(Drive424PairControlRate.Hz25); runtime.SetControlRate(Drive424PairControlRate.Hz25);
            Assert.That(count, Is.EqualTo(1)); Assert.That(message, Is.EqualTo("control-rate:Hz25"));
            Assert.That(runtime.TrackingMode, Is.EqualTo(Drive424PairTrackingMode.OriginalPredictionOnly));
            Assert.That(runtime.ClockMode, Is.EqualTo(Drive424PairClockMode.PhysicsStepTime));
            Assert.Throws<ArgumentOutOfRangeException>(() => runtime.SetControlRate((Drive424PairControlRate)90));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    static void SetPrivate(object target, string field, object value) => target.GetType().GetField(field,
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(target, value);
    [TestCase(false)] [TestCase(true)]
    public void ExpiredCachedTargetChecksCurrentReferenceBeforeResettingConfidence(bool currentReferenceTooOld)
    {
        var owner = new GameObject("Expiry owner"); owner.SetActive(false);
        var remote = new GameObject("Expiry clone"); remote.SetActive(false);
        Drive424PairClient client = null;
        try {
            owner.AddComponent<Rigidbody>(); var body = remote.AddComponent<Rigidbody>();
            owner.AddComponent<BoxCollider>(); remote.AddComponent<BoxCollider>();
            var a = owner.AddComponent<Perrinn424CarController>(); var b = remote.AddComponent<Perrinn424CarController>();
            a.enabled = b.enabled = false;
            var input = remote.AddComponent<Drive424PairInput>(); input.enabled = false;
            input.SetControlRate(Drive424PairControlRate.Hz50); input.ClockMode = Drive424PairClockMode.NetworkTime;
            input.Front = new Perrinn424.AutopilotSystem.PositionCorrector { enabled = true, PlanarForceLimitsEnabled = false };
            input.Rear = new Perrinn424.AutopilotSystem.PositionCorrector { enabled = true, PlanarForceLimitsEnabled = false };
            input.Front.Init(body); input.Rear.Init(body);
            var gate = remote.AddComponent<Drive424PairCollisions>(); gate.enabled = false; gate.Configure(a, b, input);
            owner.transform.position = Vector3.left * 20; owner.SetActive(true); remote.SetActive(true); Physics.SyncTransforms();
            long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            client = new Drive424PairClient(new Drive424PairAdmission { version = 1, protocol = "D4P1", slot = 0,
                host = "34.153.161.55", port = 42486, accountUid = "test", sessionId = new string('a', 32), trackId = "silverstone",
                expiresAt = utc + 500000, key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[40]) });
            double now = Drive424PairClient.Now;
            for (uint n = 1; n <= 3; n++) {
                double sent = now - .3 + n * .05;
                client.Clock.Record(n, sent);
                Assert.That(client.Clock.Observe(new Drive424PairProtocol.State { timed = true, ackSequence = n,
                    ackReceivedAt = sent + .02, sentAt = sent + .04, simulationRate = 1 }, sent + .06), Is.True);
            }
            var state = State(2, 1.05, Vector3.zero, Vector3.zero);
            state.sentAt = now - (currentReferenceTooOld ? .3 : .02); state.rotation = Quaternion.identity;
            client.Tracking.Push(Drive424TrackingReference.FromPair(State(1, 1, Vector3.zero, Vector3.zero)), 1);
            client.Tracking.Push(Drive424TrackingReference.FromPair(state), state.sourceTime);
            client.Prediction.Push(state);
            SetPrivate(client, "<HasSnapshot>k__BackingField", true); SetPrivate(client, "<Latest>k__BackingField", state);
            SetPrivate(client, "<TrackingState>k__BackingField", state); SetPrivate(client, "<ReceivedAt>k__BackingField", now);
            SetPrivate(client, "<TrackingReceivedAt>k__BackingField", now); input.Client = client;
            for (int n = 0; n <= 3; n++) gate.Evaluate(true, now - .3 + n * .1, .1f);
            Assert.That(gate.IsColliding, Is.True);
            SetPrivate(input, "hasTarget", true); SetPrivate(input, "predictionValidUntil", now - .001);
            typeof(Drive424PairInput).GetMethod("StepTracking", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(input, new object[] { now, (double)Time.fixedTimeAsDouble + .002, .002f });
            if (currentReferenceTooOld) {
                Assert.That(input.ExpiryFailures, Is.EqualTo(1)); Assert.That(input.ExpiryRefreshes, Is.Zero);
                Assert.That(gate.IsColliding, Is.False); Assert.That(gate.Confidence, Is.EqualTo(1));
                Assert.That(input.PredictionFailure, Is.EqualTo(Drive424PairPredictionFailure.AgeTooOld));
                var step = typeof(Drive424PairInput).GetMethod("StepTracking", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                double simulationTime = Time.fixedTimeAsDouble;
                step.Invoke(input, new object[] { now + .002, simulationTime + .004, .002f });
                int updates = input.ControlUpdates;
                step.Invoke(input, new object[] { now + .004, simulationTime + .006, .002f });
                Assert.That(input.ControlUpdates, Is.EqualTo(updates), "Unchanged failed reference must not trigger repeated early retries");
                state.sequence = 3; state.sourceTime += .05; state.sentAt = now - .01;
                client.Tracking.Push(Drive424TrackingReference.FromPair(state), state.sourceTime);
                client.Prediction.Push(state);
                SetPrivate(client, "<TrackingState>k__BackingField", state); SetPrivate(client, "<Latest>k__BackingField", state);
                step.Invoke(input, new object[] { now + .006, simulationTime + .008, .002f });
                Assert.That(input.ControlUpdates, Is.EqualTo(updates + 1));
                Assert.That(input.FreshReferenceRetries, Is.EqualTo(1));
                Assert.That(input.FreshReferenceRecoveries, Is.EqualTo(1));
                Assert.That(input.ControlStep, Is.EqualTo(.004).Within(.000001));
                Assert.That(input.PredictionFailure, Is.EqualTo(Drive424PairPredictionFailure.None));
                Assert.That(gate.Confidence, Is.EqualTo(1), "Fresh reference preserves confidence");
                gate.Evaluate(true, now + .06, 0);
                Assert.That(gate.IsColliding, Is.True, "Resume after the bounded overlap check, without another full settle");
            } else {
                Assert.That(input.ExpiryRefreshes, Is.EqualTo(1)); Assert.That(input.ExpiryFailures, Is.Zero);
                Assert.That(gate.IsColliding, Is.True); Assert.That(gate.Confidence, Is.EqualTo(1));
                Assert.That(input.PredictionFailure, Is.EqualTo(Drive424PairPredictionFailure.None));
                Assert.That(input.TargetSequence, Is.EqualTo(2));
            }
        } finally { client?.Dispose(); UnityEngine.Object.DestroyImmediate(remote); UnityEngine.Object.DestroyImmediate(owner); }
    }
    [Test]
    public void EarlyExpiryRefreshKeepsActualElapsedControllerTime()
    {
        var cadence = new Drive424PairControlCadence();
        Assert.That(cadence.Tick(Drive424PairControlRate.Hz50, 1, .002f, out _), Is.True);
        Assert.That(cadence.Tick(Drive424PairControlRate.Hz50, 1.006, .002f, out _), Is.False);
        Assert.That(cadence.Tick(Drive424PairControlRate.Hz50, 1.006, .002f, out float elapsed, true), Is.True);
        Assert.That(elapsed, Is.EqualTo(.006).Within(.000001));
        Assert.That(cadence.Tick(Drive424PairControlRate.Hz50, 1.008, .002f, out _), Is.False);
    }

    [Test]
    public void SustainedErrorDisablesAtSixtyMillisecondsAndGraceCannotEnableAnUnsettledCar()
    {
        var confidence = new Drive424CollisionConfidence();
        Assert.That(confidence.Observe(true, .5f, 0), Is.False);
        for (int n = 0; n <= 25; n++) confidence.Observe(true, .1f, 1 + n * .01);
        Assert.That(confidence.Observe(true, .5f, 1.26), Is.True);
        Assert.That(confidence.InErrorGrace, Is.True);
        Assert.That(confidence.Observe(true, .5f, 1.319), Is.True);
        Assert.That(confidence.Observe(true, .5f, 1.32), Is.False);
        Assert.That(confidence.InErrorGrace, Is.False);
    }
    [Test]
    public void BriefAgeFailureDisablesButPreservesConfidenceAndCannotEarnConfidenceWhileInvalid()
    {
        var confidence = new Drive424CollisionConfidence();
        for (int n = 0; n <= 25; n++) confidence.Observe(true, .1f, n * .01);
        Assert.That(confidence.Observe(true, float.PositiveInfinity, .26, true), Is.False);
        Assert.That(confidence.InAgeGrace, Is.True); Assert.That(confidence.Fraction, Is.EqualTo(1));
        Assert.That(confidence.Observe(true, .1f, .30), Is.True);
        Assert.That(confidence.Observe(true, float.PositiveInfinity, .31, true), Is.False);
        Assert.That(confidence.Observe(true, float.PositiveInfinity, .37, true), Is.False);
        Assert.That(confidence.Fraction, Is.EqualTo(1));
        Assert.That(confidence.Observe(true, float.PositiveInfinity, .42, true), Is.False);
        Assert.That(confidence.Fraction, Is.Zero);
        confidence.Reset(); confidence.Observe(true, .1f, 1); confidence.Observe(true, .1f, 1.1);
        float before = confidence.Fraction;
        confidence.Observe(true, float.PositiveInfinity, 1.11, true); confidence.Observe(true, .1f, 1.14);
        Assert.That(confidence.Fraction, Is.EqualTo(before).Within(.00001));
        confidence.Observe(false, .1f, 1.15); Assert.That(confidence.Fraction, Is.Zero);
    }

    [Test]
    public void PreferredTrackingDefaultsMatchForSessionAndClone()
    {
        var go = new GameObject("Preferred tracking defaults"); go.SetActive(false);
        try {
            var session = go.AddComponent<Drive424PairRuntime>(); var input = go.AddComponent<Drive424PairInput>();
            Assert.That(session.TrackingMode, Is.EqualTo(Drive424PairTrackingMode.CloneTracking));
            Assert.That(session.ClockMode, Is.EqualTo(Drive424PairClockMode.PhysicsStepTime));
            Assert.That(session.ControlRate, Is.EqualTo(Drive424PairControlRate.Hz50));
            Assert.That(input.TrackingMode, Is.EqualTo(session.TrackingMode));
            Assert.That(input.ClockMode, Is.EqualTo(session.ClockMode));
            Assert.That(input.ControlRate, Is.EqualTo(session.ControlRate));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void SolidAppearanceSurvivesRetainedConfidenceButDoesNotHideConfidenceLossOrInitialSettling()
    {
        Assert.That(Drive424PairCollisions.RetainSolidAppearance(true, false, 1), Is.True);
        Assert.That(Drive424PairCollisions.RetainSolidAppearance(true, false, .99f), Is.False);
        Assert.That(Drive424PairCollisions.RetainSolidAppearance(false, false, 1), Is.False);
        Assert.That(Drive424PairCollisions.RetainSolidAppearance(false, true, 1), Is.True);
        Assert.That(Drive424PairCollisions.RetainSolidAppearance(true, false, 0), Is.False);
    }

}
#endif
