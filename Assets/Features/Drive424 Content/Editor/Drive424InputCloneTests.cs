#if UNITY_EDITOR
using System;
using System.Linq;
using System.Collections;
using Perrinn424.AutopilotSystem;
using UnityEngine.TestTools;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Perrinn.Drive424;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VehiclePhysics;
using Perrinn.Drive424.Editor;

public sealed class Drive424InputCloneTests
{
    static readonly byte[] Ticket = Enumerable.Repeat((byte)9, 100).ToArray();
    static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    [TestCase("Assets/Scenes/424 Nordschleife Scene.unity", 0)]
    [TestCase("Assets/Scenes/424 Silverstone Scene.unity", 1)]
    [TestCase("Assets/Scenes/424 Le Mans Scene.unity", 2)]
    [TestCase("Assets/Scenes/424 Sandbox Scene.unity", -1)]
    [TestCase("Assets/Other/424 Le Mans Scene.unity", -1)]
    [TestCase("", -1)]
    [TestCase(null, -1)]
    public void TrackDetectionRecognizesOnlySupportedCircuitScenes(string path, int expected)
    {
        Assert.That(Drive424InputCloneWindow.DetectTrack(path), Is.EqualTo(expected));
    }
    [TestCase(Gearbox.AutomaticGear.R, Drive424InputProtocol.Gear.Reverse)]
    [TestCase(Gearbox.AutomaticGear.N, Drive424InputProtocol.Gear.Neutral)]
    [TestCase(Gearbox.AutomaticGear.D, Drive424InputProtocol.Gear.Drive)]
    public void GearMappingPreservesActualVehicleReverseNeutralAndDrive(Gearbox.AutomaticGear vehicleGear, Drive424InputProtocol.Gear wireGear)
    {
        Assert.That(Drive424CloneInput.EncodeGear((int)vehicleGear), Is.EqualTo(wireGear));
        Assert.That(Drive424CloneInput.DecodeGear(wireGear), Is.EqualTo((int)vehicleGear));
    }
    [TestCase(-360f, 360f, -10000)]
    [TestCase(-180f, 360f, -10000)]
    [TestCase(-18f, 360f, -1000)]
    [TestCase(0f, 360f, 0)]
    [TestCase(18f, 360f, 1000)]
    [TestCase(180f, 360f, 10000)]
    [TestCase(360f, 360f, 10000)]
    [TestCase(27f, 540f, 1000)]
    public void ResolvedSteeringPreservesPhysicalTravelAndColumnAngle(float angle, float range, int expected)
    {
        short encoded = Drive424CloneInput.EncodeSteer(angle, range);
        Assert.That(encoded, Is.EqualTo(expected));
        float columnAngle = Drive424CloneInput.DecodeSteer(encoded, range) / 10000f;
        Assert.That(columnAngle, Is.EqualTo(Mathf.Clamp(angle, -range * .5f, range * .5f)).Within(range / 20000f));
    }
    [Test]
    public void EchoedCommandsUseProcessedInputsAndStaleCommandsBrakeWithoutMovingThePose()
    {
        var root = new GameObject("Clone control boundary"); root.SetActive(false);
        try {
            var body = root.AddComponent<Rigidbody>();
            var car = root.AddComponent<Perrinn424CarController>(); car.steering.steeringWheelRange = 360;
            var state = new Drive424InputProtocol.State { steer = 1000, throttle = 6200,
                gear = Drive424InputProtocol.Gear.Drive, lift = true, position = new Vector3(250,50,100), heading = 90 };
            Vector3 position = body.position; Quaternion rotation = body.rotation;
            Drive424CloneInput.Apply(car, true, state);
            var custom = car.data.Get(Channel.Custom); var input = car.data.Get(Channel.Input);
            Assert.That(custom[Perrinn424Data.EnableProcessedInput], Is.EqualTo(1));
            Assert.That(custom[Perrinn424Data.InputSteerAngle], Is.EqualTo(180000));
            Assert.That(custom[Perrinn424Data.InputThrottlePosition], Is.EqualTo(6200));
            Assert.That(custom[Perrinn424Data.InputBrakePosition], Is.Zero);
            Assert.That(custom[Perrinn424Data.InputGear], Is.EqualTo(1));
            Assert.That(custom[Perrinn424Data.InputLiftAndCoast], Is.EqualTo(1));
            Assert.That(input[InputData.AutomaticGear], Is.EqualTo((int)Gearbox.AutomaticGear.D));
            Drive424CloneInput.Apply(car, false, state);
            Assert.That(custom[Perrinn424Data.EnableProcessedInput], Is.EqualTo(1));
            Assert.That(custom[Perrinn424Data.InputSteerAngle], Is.Zero);
            Assert.That(custom[Perrinn424Data.InputThrottlePosition], Is.Zero);
            Assert.That(custom[Perrinn424Data.InputBrakePosition], Is.EqualTo(10000));
            Assert.That(custom[Perrinn424Data.InputGear], Is.Zero);
            Assert.That(custom[Perrinn424Data.InputLiftAndCoast], Is.Zero);
            Assert.That(input[InputData.Retarder], Is.Zero);
            Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }
    [Test]
    public void ControlsAndPoseRoundTripExactlyAndRejectReflectionTamperingAndBounds()
    {
        var state = new Drive424InputProtocol.State { sequence = 37, sentAt = 100.25, steer = -1234,
            throttle = 8765, brake = 4321, gear = Drive424InputProtocol.Gear.Drive, lift = true,
            position = new Vector3(1234.25f, -3.5f, 9999), heading = -179.5f };
        var request = Drive424InputProtocol.Encode(state, Ticket, Key);
        Assert.That(request.Length, Is.EqualTo(44 + Ticket.Length + 32));
        Assert.That(Drive424InputProtocol.Decode(request, Ticket, Key, out _), Is.False);
        var reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
        Assert.That(Drive424InputProtocol.Decode(reply, Ticket, Key, out var decoded), Is.True);
        Assert.That(decoded.steer, Is.EqualTo(state.steer)); Assert.That(decoded.throttle, Is.EqualTo(state.throttle));
        Assert.That(decoded.brake, Is.EqualTo(state.brake)); Assert.That(decoded.gear, Is.EqualTo(state.gear));
        Assert.That(decoded.lift, Is.True); Assert.That(decoded.sentAt, Is.EqualTo(state.sentAt));
        Assert.That(decoded.position, Is.EqualTo(state.position)); Assert.That(decoded.heading, Is.EqualTo(state.heading));
        reply[19] ^= 1; Assert.That(Drive424InputProtocol.Decode(reply, Ticket, Key, out _), Is.False);
        state.throttle = 10001; Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.throttle = 0; state.heading = 180.01f;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.heading = 0; state.position.x = float.NaN;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.position = Vector3.zero; state.sentAt = double.NaN;
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
    }
    [Test]
    public void ClientNeedsAnExactAuthenticatedEchoAndPreservesSequenceAcrossReopen()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            var session = new Drive424EchoAdmission { host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
                ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key) };
            using (var client = new Drive424InputClient(session, false)) {
                Assert.That(client.Start(), Is.True);
                var state = new Drive424InputProtocol.State { throttle = 8765, steer = -1234, gear = Drive424InputProtocol.Gear.Drive,
                    position = new Vector3(12,3,-5), heading = 179 };
                client.Step(state, false);
                Assert.That(client.HasSnapshot, Is.False, "Sending controls alone must never drive the clone");
                IPEndPoint peer = null; var request = relay.Receive(ref peer);
                state.sequence = BitConverter.ToUInt32(request, 7); state.sentAt = BitConverter.ToDouble(request, 11);
                var altered = state; altered.throttle = 1000;
                var reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer); Thread.Sleep(10); client.Step(state, true);
                Assert.That(client.HasSnapshot, Is.False, "Even signed controls must match the sent sample");
                altered = state; altered.position.x += 1;
                reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer); Thread.Sleep(10); client.Step(state, true);
                Assert.That(client.HasSnapshot, Is.False, "Even signed reference poses must match the sent sample");
                reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.HasSnapshot, Is.True); Assert.That(client.Latest.throttle, Is.EqualTo(8765));
                Assert.That(client.Latest.steer, Is.EqualTo(-1234));
                Assert.That(client.Latest.position, Is.EqualTo(state.position)); Assert.That(client.Latest.heading, Is.EqualTo(179));
                client.Stop(); var stop = relay.Receive(ref peer); Assert.That(stop[4], Is.EqualTo(2));
                Assert.That(client.HasSnapshot, Is.False); Assert.That(client.Running, Is.False);
                Assert.That(client.Start(), Is.True); client.Step(state, false);
                var reopened = relay.Receive(ref peer);
                Assert.That(BitConverter.ToUInt32(reopened, 7), Is.GreaterThan(BitConverter.ToUInt32(stop, 7)));
            }
        }
    }
    [Test]
    public void FeedbackMeasuresThreeDimensionalErrorAndShortestSignedHeadingOnlyForNewFreshReferences()
    {
        var error = new Drive424CloneError();
        Assert.That(error.Fresh(10), Is.False);
        var reference = new Drive424InputProtocol.State { sequence = 1, sentAt = 10,
            position = new Vector3(1,2,3), heading = 179 };
        Assert.That(error.Sample(reference,new Vector3(4,6,3),Quaternion.Euler(0,-179,0),10.05),Is.True);
        Assert.That(error.PositionError,Is.EqualTo(5).Within(.0001));
        Assert.That(error.HeadingError,Is.EqualTo(2).Within(.0001));
        Assert.That(error.Fresh(10.25),Is.True); Assert.That(error.Fresh(10.251),Is.False);
        Assert.That(error.Sample(reference,Vector3.zero,Quaternion.identity,10.06),Is.False);
        Assert.That(error.PositionError,Is.EqualTo(5).Within(.0001));
        reference.sequence = 2;
        Assert.That(error.Sample(reference,Vector3.zero,Quaternion.identity,10.251),Is.False);
        Assert.That(error.Sample(reference,Vector3.zero,Quaternion.identity,9.99),Is.False);
        reference.sentAt = double.NaN;
        Assert.That(error.Sample(reference,Vector3.zero,Quaternion.identity,10.1),Is.False);
        reference.sentAt = 10.1; reference.heading = -179;
        Assert.That(error.Sample(reference,reference.position,Quaternion.Euler(0,179,0),10.15),Is.True);
        Assert.That(error.PositionError,Is.Zero); Assert.That(error.HeadingError,Is.EqualTo(-2).Within(.0001));
        reference.sequence = 1;
        Assert.That(error.Sample(reference,Vector3.zero,Quaternion.identity,10.16),Is.False);
        error.Reset(); Assert.That(error.Fresh(10.2),Is.False); Assert.That(error.Sequence,Is.Zero);
    }
    [Test]
    public void DrivingFeedbackUsesExistingReturnedErrorAndHidesUnavailableValues()
    {
        var feedback = new Drive424CloneError();
        StringAssert.Contains("Waiting", Drive424CloneFeedback.Readout(feedback, 10, false));
        var reference = new Drive424InputProtocol.State {
            sequence = 1, sentAt = 10, position = new Vector3(1, 2, 3), heading = 179
        };
        Assert.That(feedback.Sample(reference, new Vector3(4, 6, 3), Quaternion.Euler(0, -179, 0), 10.05), Is.True);
        string live = Drive424CloneFeedback.Readout(feedback, 10.05, false);
        StringAssert.Contains("5.00 m", live);
        StringAssert.Contains("+2°", live);
        StringAssert.Contains("50 ms", live);
        foreach (var readout in new[] {
            Drive424CloneFeedback.Readout(feedback, 10.05, true),
            Drive424CloneFeedback.Readout(feedback, 10.251, false),
            Drive424CloneFeedback.Readout(null, 10, false)
        }) {
            StringAssert.DoesNotContain("5.00 m", readout);
            StringAssert.Contains("—", readout);
        }
        StringAssert.Contains("Paused", Drive424CloneFeedback.Readout(feedback, 10.05, true));
        StringAssert.Contains("Stale", Drive424CloneFeedback.Readout(feedback, 10.251, false));
        feedback.Reset();
        StringAssert.Contains("Waiting", Drive424CloneFeedback.Readout(feedback, 10.3, false));
    }
    [TestCase(0f, "0.00")]
    [TestCase(.024f, "0.00")]
    [TestCase(.025f, "0.05")]
    [TestCase(.074f, "0.05")]
    [TestCase(.075f, "0.10")]
    [TestCase(.12f, "0.10")]
    [TestCase(.13f, "0.15")]
    [TestCase(1.024f, "1.00")]
    [TestCase(1.025f, "1.05")]
    [TestCase(1.27f, "1.25")]
    [TestCase(1.28f, "1.30")]
    public void DistanceReadoutsUseFiveCentimetreStepsWithTwoDecimals(float metres, string expected)
    {
        Assert.That(Drive424CloneFeedback.FormatMetres(metres), Is.EqualTo(expected));
    }
    [Test]
    public void FrontPredictionAccuracyUsesCarOnesCurrentPoseAndTwoDecimalMetres()
    {
        var source = new GameObject("Inactive actual car one"); source.SetActive(false);
        var clone = new GameObject("Inactive predicted reference"); clone.SetActive(false);
        try {
            var sourceBody = source.AddComponent<Rigidbody>();
            sourceBody.position = new Vector3(10, 2, 30); sourceBody.rotation = Quaternion.Euler(7, 32, -3);
            sourceBody.centerOfMass = new Vector3(.1f, .3f, -1.5f);
            var body = clone.AddComponent<Rigidbody>(); body.position = new Vector3(-20, 3, 4);
            body.rotation = sourceBody.rotation; body.centerOfMass = new Vector3(0, .3f, -1.5f);
            var input = clone.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            input.CorrectAxles(body.position, Vector3.zero, sourceBody.rotation.eulerAngles.y, 0);
            typeof(Drive424CloneInput).GetProperty("EstimatedReferencePosition").SetValue(input, sourceBody.position + new Vector3(.03f, .04f, 0));
            typeof(Drive424CloneInput).GetProperty("EstimatedReferenceHeading").SetValue(input, sourceBody.rotation.eulerAngles.y);
            typeof(Drive424CloneInput).GetProperty("HasEstimatedReference").SetValue(input, true);
            var feedback = new Drive424CloneError();
            feedback.Sample(new Drive424InputProtocol.State {sequence = 1, sentAt = 10, position = Vector3.zero}, body.position, body.rotation, 10.05);
            StringAssert.Contains("Prediction error  0.05 m", Drive424CloneFeedback.Readout(feedback, 10.05, false, input, sourceBody));
            Vector3 before = input.EstimatedReferenceFrontPoint;
            // The actual source changes, with the prediction held fixed. No rear
            // lever arm or clone-position error is included in this number.
            sourceBody.rotation = Quaternion.Euler(10, 90, 8);
            sourceBody.position += Vector3.right;
            Vector3 actualFront = sourceBody.position + sourceBody.rotation * new Vector3(0, .3f, 0);
            Assert.That(Drive424CloneFeedback.FrontPredictionError(before, sourceBody).Value,
                Is.EqualTo(Vector3.Distance(before, actualFront)).Within(.00001));
            Assert.That(input.EstimatedReferenceFrontPoint, Is.EqualTo(before));
            StringAssert.Contains("Prediction error  —", Drive424CloneFeedback.Readout(feedback, 10.05, true, input, sourceBody));
            StringAssert.Contains("Prediction error  —", Drive424CloneFeedback.Readout(feedback, 10.3, false, input, sourceBody));
            StringAssert.Contains("Prediction error  —", Drive424CloneFeedback.Readout(feedback, 10.05, false, input));
            typeof(Drive424CloneInput).GetProperty("PredictionCapped").SetValue(input, true);
            StringAssert.Contains("Prediction error  —", Drive424CloneFeedback.Readout(feedback, 10.05, false, input, sourceBody));
            typeof(Drive424CloneInput).GetProperty("PredictionCapped").SetValue(input, false);
            typeof(Drive424CloneInput).GetProperty("HasEstimatedReference").SetValue(input, false);
            StringAssert.Contains("Prediction error  —", Drive424CloneFeedback.Readout(feedback, 10.05, false, input, sourceBody));
        } finally { UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(clone); }
    }
    [Test]
    public void PredictedFrontPointUsesPredictedHeadingAndPhysicsPoseAtComHeight()
    {
        var root = new GameObject("Inactive front prediction body"); root.SetActive(false);
        try {
            var body = root.AddComponent<Rigidbody>(); body.position = new Vector3(2, 4, 6);
            body.rotation = Quaternion.Euler(20, 30, 10); body.centerOfMass = new Vector3(.2f, .4f, -1.5f);
            var input = root.AddComponent<Drive424CloneInput>(); input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            input.CorrectAxles(body.position, Vector3.zero, 80, 0);
            typeof(Drive424CloneInput).GetProperty("EstimatedReferencePosition").SetValue(input, new Vector3(8, 3, 2));
            typeof(Drive424CloneInput).GetProperty("EstimatedReferenceHeading").SetValue(input, 80f);
            Vector3 expected = new Vector3(8, 3, 2) + Quaternion.AngleAxis(50, Vector3.up) * body.rotation * new Vector3(0, .4f, 0);
            Assert.That(Vector3.Distance(input.EstimatedReferenceFrontPoint, expected), Is.LessThan(.00001));
            Assert.That(Drive424CloneFeedback.FrontPredictionError(new Vector3(float.NaN, 0, 0), body), Is.Null);
            Assert.That(Drive424CloneFeedback.FrontPredictionError(Vector3.zero, null), Is.Null);
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }
    [TestCase(1920, 1080)]
    [TestCase(640, 360)]
    [TestCase(320, 200)]
    public void DrivingFeedbackStaysInsideTheViewportAfterDraggingOrResizing(int width, int height)
    {
        foreach (var origin in new[] { new Vector2(-1000, -1000), new Vector2(5000, 5000) }) {
            var rect = Drive424CloneFeedback.Fit(new Rect(origin.x, origin.y, 300, 142), new Vector2(width, height));
            Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(8));
            Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(8));
            Assert.That(rect.xMax, Is.LessThanOrEqualTo(width - 8));
            Assert.That(rect.yMax, Is.LessThanOrEqualTo(height - 8));
        }
    }
    [TestCase(-.1, 0)]
    [TestCase(0, 0)]
    [TestCase(.008, .008f)]
    [TestCase(.08, .08f)]
    [TestCase(.4, .15f)]
    public void ReferencePredictionUsesBoundedSimulationAge(double age, float expectedSeconds)
    {
        var position = new Vector3(10, 20, 30);
        var velocity = new Vector3(5, 0, 10);
        var target = Drive424CloneInput.PredictReference(position, velocity, age, out float seconds);
        Assert.That(seconds, Is.EqualTo(expectedSeconds).Within(.000001));
        Assert.That(Vector3.Distance(target, position + velocity * expectedSeconds), Is.LessThan(.00001));
    }
    [Test]
    public void PredictedTargetAppliesBoundedForceWithoutAssigningPoseOrVelocity()
    {
        var go = new GameObject("Inactive prediction body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>();
            body.position = new Vector3(1, 2, 3); body.rotation = Quaternion.Euler(10, 20, 5);
            body.velocity = new Vector3(0, 0, 10); body.angularVelocity = new Vector3(0, .1f, 0);
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            Vector3 position = body.position, velocity = body.velocity, angularVelocity = body.angularVelocity;
            Quaternion rotation = body.rotation;
            var target = Drive424CloneInput.PredictReference(position, velocity, .08, out _);
            input.CorrectPosition(true, target, velocity);
            Assert.That(input.positionCorrector.Force.magnitude, Is.GreaterThan(0));
            Assert.That(input.positionCorrector.Force.magnitude, Is.LessThanOrEqualTo(input.positionCorrector.max));
            Assert.That(Vector3.Dot(input.positionCorrector.Force, body.rotation * Vector3.up), Is.Zero.Within(.01));
            Assert.That(body.position, Is.EqualTo(position)); Assert.That(body.rotation, Is.EqualTo(rotation));
            Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [TestCase(2.49f, true, false)]
    [TestCase(2.5f, true, false)]
    [TestCase(2.51f, true, true)]
    [TestCase(10f, false, false)]
    [TestCase(float.NaN, true, false)]
    public void RecoveryRequiresFreshFiniteErrorStrictlyAboveTwoPointFiveMetres(float distance, bool fresh, bool expected)
    {
        var go = new GameObject("Inactive recovery body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>();
            body.rotation = Quaternion.Euler(10, 20, 5);
            body.velocity = new Vector3(1, 2, 10); body.angularVelocity = new Vector3(0, .1f, 0);
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            input.CorrectPosition(true, new Vector3(.03f, 0, .04f));
            Vector3 velocity = body.velocity, angularVelocity = body.angularVelocity;
            Quaternion rotation = body.rotation;
            bool reset = input.TryResetPosition(fresh, new Vector3(distance, 0, 0), 90);
            Assert.That(reset, Is.EqualTo(expected));
            Assert.That(body.velocity, Is.EqualTo(velocity)); Assert.That(body.angularVelocity, Is.EqualTo(angularVelocity));
            if (expected) {
                Assert.That(body.position, Is.EqualTo(new Vector3(distance, 0, 0)));
                Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.y, 90), Is.Zero.Within(.001));
                Assert.That(body.rotation.eulerAngles.x, Is.EqualTo(rotation.eulerAngles.x).Within(.001));
                Assert.That(body.rotation.eulerAngles.z, Is.EqualTo(rotation.eulerAngles.z).Within(.001));
                Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
                Assert.That(input.positionCorrector.PlanarI, Is.EqualTo(Vector3.zero));
                Assert.That(input.TryResetPosition(true, body.position, 90), Is.False);
            } else {
                Assert.That(body.position, Is.EqualTo(Vector3.zero));
                Assert.That(body.rotation, Is.EqualTo(rotation));
            }
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [TestCase(179f, 20f, .1, -179f)]
    [TestCase(-179f, -20f, .1, 179f)]
    [TestCase(10f, 20f, 1, 13f)]
    [TestCase(10f, 20f, -.1, 10f)]
    public void RecoveryHeadingPredictionWrapsAndUsesTheSameAgeCap(float heading, float rate, double age, float expected)
    {
        Assert.That(Drive424CloneInput.PredictHeading(heading, rate, age), Is.EqualTo(expected).Within(.001));
    }
    [Test]
    public void RecoveryRepositionsAnActualVehicleWithoutChangingSourceOrMomentum()
    {
        var staging = new GameObject("Inactive recovery source"); staging.SetActive(false);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var sourceBody = source.GetComponent<Rigidbody>();
            Vector3 sourcePosition = sourceBody.position; Quaternion sourceRotation = sourceBody.rotation;
            using (var clone = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null)) {
                var body = clone.Root.GetComponent<Rigidbody>();
                body.velocity = new Vector3(0, 0, 20); body.angularVelocity = new Vector3(0, .1f, 0);
                Vector3 target = body.position + Vector3.forward * 3;
                Assert.That(clone.Input.TryResetPosition(true, target, 45), Is.True);
                Assert.That(body.position, Is.EqualTo(target));
                Assert.That(Mathf.DeltaAngle(body.rotation.eulerAngles.y, 45), Is.Zero.Within(.001));
                Assert.That(body.velocity, Is.EqualTo(new Vector3(0, 0, 20)));
                Assert.That(body.angularVelocity, Is.EqualTo(new Vector3(0, .1f, 0)));
                Assert.That(sourceBody.position, Is.EqualTo(sourcePosition));
                Assert.That(sourceBody.rotation, Is.EqualTo(sourceRotation));
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test]
    public void SavedCloneDefaultsRoundTripAllTunedValuesAndReplaceOnlyTheCloneTuning()
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "clone-pid-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        string path = System.IO.Path.Combine(directory, "settings.json");
        try {
            Assert.That(Drive424ClonePidSettings.Load(path), Is.Null);
            var source = CorrectionSettings(); source.kp = 123; source.ki = 4; source.kd = 56;
            source.maxForceP = 789; source.PlanarIntegralLimit = 321; source.maxForceD = 654; source.max = 987;
            Drive424ClonePidSettings.Capture(source).Save(path);
            var target = CorrectionSettings();
            target.localApplicationPosition = new Vector3(1, 2, 3); target.enabled = false;
            var mode = target.mode;
            Drive424ClonePidSettings.Load(path).Apply(target);
            Assert.That(target.kp, Is.EqualTo(123)); Assert.That(target.ki, Is.EqualTo(4)); Assert.That(target.kd, Is.EqualTo(56));
            Assert.That(target.maxForceP, Is.EqualTo(789)); Assert.That(target.PlanarIntegralLimit, Is.EqualTo(321));
            Assert.That(target.maxForceD, Is.EqualTo(654)); Assert.That(target.max, Is.EqualTo(987));
            Assert.That(target.localApplicationPosition, Is.EqualTo(new Vector3(1, 2, 3)));
            Assert.That(target.enabled, Is.False); Assert.That(target.mode, Is.EqualTo(mode));
            source.kp = 456; source.PlanarIntegralLimit = 999;
            Drive424ClonePidSettings.Capture(source).Save(path);
            var replaced = Drive424ClonePidSettings.Load(path);
            Assert.That(replaced.kp, Is.EqualTo(456)); Assert.That(replaced.maxForceI, Is.EqualTo(999));
            Assert.That(System.IO.Directory.GetFiles(directory).Length, Is.EqualTo(1), "Atomic writes leave no temporary files");
            string original = System.IO.File.ReadAllText(path);
            replaced.ki = float.NaN;
            Assert.Throws<System.IO.InvalidDataException>(() => replaced.Save(path));
            Assert.That(System.IO.File.ReadAllText(path), Is.EqualTo(original), "Invalid save preserves the previous defaults");
            Assert.Throws<System.IO.InvalidDataException>(() => replaced.Apply(target));
            Assert.That(target.kp, Is.EqualTo(123), "Validation precedes all mutations");
        } finally { System.IO.Directory.Delete(directory, true); }
    }
    [TestCase("{}")]
    [TestCase("{\"version\":2}")]
    [TestCase("{\"version\":1,\"kp\":-1}")]
    [TestCase("{\"version\":1,\"maxForceI\":10000000000}")]
    public void InvalidProjectPidSettingsAreRejected(string json)
    {
        string path = System.IO.Path.GetTempFileName();
        try {
            System.IO.File.WriteAllText(path, json);
            Assert.Throws<System.IO.InvalidDataException>(() => Drive424ClonePidSettings.Load(path));
            System.IO.File.WriteAllText(path, new string(' ', 8193));
            Assert.Throws<System.IO.InvalidDataException>(() => Drive424ClonePidSettings.Load(path));
        } finally { System.IO.File.Delete(path); }
    }
    [TestCase(0f, "0")]
    [TestCase(20000f, "20")]
    [TestCase(1600f, "2")]
    [TestCase(1f, "0")]
    [TestCase(.1f, "0")]
    public void ForceReadoutsRoundKilonewtonsToZeroDecimalPlaces(float force, string expected)
    {
        Assert.That(Drive424CloneFeedback.FormatKilonewtons(force), Is.EqualTo(expected));
    }
    [Test]
    public void ClientUsesFixedTwentyHertzWithoutCatchupOrSnapshotLoss()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            var session = new Drive424EchoAdmission {
                host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
                ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key)
            };
            using (var client = new Drive424InputClient(session, false)) {
                Assert.That(client.Start(), Is.True);
                var controls = new Drive424InputProtocol.State { throttle = 5000 };
                client.Step(controls, false);
                IPEndPoint peer = null;
                byte[] first = relay.Receive(ref peer);
                var sent = controls;
                sent.sequence = BitConverter.ToUInt32(first, 7); sent.sentAt = BitConverter.ToDouble(first, 11);
                byte[] reply = Drive424InputProtocol.Encode(sent, Ticket, Key, 1);
                relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { client.Step(controls, true); Thread.Sleep(1); }
                Assert.That(client.HasSnapshot, Is.True);
                uint previous = sent.sequence; double previousTime = sent.sentAt;
                for (int i = 0; i < 3; i++) {
                    Assert.That(client.Frequency, Is.EqualTo(20));
                    Assert.That(client.Running, Is.True); Assert.That(client.Latest.sequence, Is.EqualTo(sent.sequence));
                    until = Drive424InputClient.Now + 1;
                    while (relay.Available == 0 && Drive424InputClient.Now < until) { client.Step(controls, false); Thread.Sleep(1); }
                    Assert.That(relay.Available, Is.GreaterThan(0));
                    byte[] next = relay.Receive(ref peer);
                    var sample = new Drive424InputProtocol.State {
                        sequence = BitConverter.ToUInt32(next, 7), sentAt = BitConverter.ToDouble(next, 11)
                    };
                    Assert.That(sample.sequence, Is.EqualTo(previous + 1), "Same session and no catch-up burst");
                    Assert.That(sample.sentAt - previousTime, Is.GreaterThanOrEqualTo(1d / client.Frequency - .0001));
                    previous = sample.sequence; previousTime = sample.sentAt;
                    Assert.That(client.HasSnapshot, Is.True);
                }
                Assert.That(client.Frequency, Is.EqualTo(20));
            }
        }
    }
    [Test]
    public void AxlesUseIndependentErrorsAtComHeightAndCommonLiveSettings()
    {
        var go = new GameObject("Inactive two axle body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>();
            body.position = new Vector3(4, 2, 8); body.rotation = Quaternion.Euler(12, 34, 5);
            body.centerOfMass = new Vector3(.1f, -.2f, -1.5f);
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            input.positionCorrector.ki = 100;
            input.CorrectAxles(body.position, Vector3.zero, body.rotation.eulerAngles.y + 5, 0);
            Assert.That(Vector3.Distance(input.positionCorrector.ApplicationPosition,
                body.position + body.rotation * new Vector3(0, -.2f, 0)), Is.LessThan(.00001));
            Assert.That(Vector3.Distance(input.RearCorrector.ApplicationPosition,
                body.position + body.rotation * new Vector3(0, -.2f, -3)), Is.LessThan(.00001));
            Assert.That(input.RearCorrector.Error, Is.GreaterThan(input.positionCorrector.Error + .2f));
            Assert.That(input.RearCorrector.PlanarI.magnitude, Is.GreaterThan(input.positionCorrector.PlanarI.magnitude));
            input.positionCorrector.kp = 1234; input.positionCorrector.ki = 567;
            input.positionCorrector.kd = 890; input.positionCorrector.max = 4321;
            input.positionCorrector.PlanarIntegralLimit = 42;
            input.CorrectAxles(body.position, Vector3.zero, body.rotation.eulerAngles.y + 5, 0);
            Assert.That(input.RearCorrector.kp, Is.EqualTo(1234));
            Assert.That(input.RearCorrector.ki, Is.EqualTo(567));
            Assert.That(input.RearCorrector.kd, Is.EqualTo(890));
            Assert.That(input.RearCorrector.max, Is.EqualTo(4321));
            Assert.That(input.RearCorrector.PlanarIntegralLimit, Is.EqualTo(42));
            input.ClearAxleIntegrals();
            Assert.That(input.positionCorrector.PlanarI, Is.EqualTo(Vector3.zero));
            Assert.That(input.RearCorrector.PlanarI, Is.EqualTo(Vector3.zero));
            input.CorrectPosition(false, Vector3.zero);
            Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
            Assert.That(input.RearCorrector.Force, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void AxlesResumeAfterPoseRecoveryBeforeVehicleEnable()
    {
        var go = new GameObject("Inactive recovered axle body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>(); body.position = Vector3.forward * 10;
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            Assert.That(input.TryResetPosition(true, Vector3.zero, 0), Is.True);
            input.CorrectAxles(Vector3.right * .1f, Vector3.zero, 0, 0);
            Assert.That(input.positionCorrector.Force.magnitude, Is.GreaterThan(0));
            Assert.That(input.RearCorrector.Force.magnitude, Is.GreaterThan(0));
            Assert.That(input.RearCorrector.Force.magnitude, Is.LessThanOrEqualTo(input.positionCorrector.max));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void AxleDerivativeMatchesTurningPointVelocity()
    {
        var go = new GameObject("Inactive turning axle body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>(); body.centerOfMass = new Vector3(0, .3f, -1.5f);
            body.angularVelocity = Vector3.up; body.velocity = Vector3.forward * 10;
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            Vector3 originVelocity = body.GetPointVelocity(body.position);
            for (int i = 0; i < 2; i++)
                input.CorrectAxles(body.position, originVelocity, 0, Mathf.Rad2Deg);
            Assert.That(input.positionCorrector.Error, Is.LessThan(.00001));
            Assert.That(input.RearCorrector.Error, Is.LessThan(.00001));
            Assert.That(input.positionCorrector.PlanarD.magnitude, Is.LessThan(.1));
            Assert.That(input.RearCorrector.PlanarD.magnitude, Is.LessThan(.1));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void SignedForceTracesArePositiveTowardTargetAndNegativeAwayAndHoldDirectionNearZero()
    {
        var go = new GameObject("Inactive signed trace body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>();
            body.rotation = Quaternion.Euler(12, 34, 5);
            var corrector = CorrectionSettings(); corrector.kp = 100; corrector.ki = 10; corrector.kd = 50;
            corrector.max = 10000; corrector.maxForceP = corrector.maxForceD = 10000; corrector.Init(body);
            Vector3 direction = body.rotation * Vector3.forward;
            Vector3 target = body.position + direction;
            corrector.CorrectPlanar(target, Vector3.zero);
            corrector.CorrectPlanar(target, -direction * 4);
            Vector4 signed = corrector.PlanarSignedForces;
            Assert.That(signed.x, Is.GreaterThan(0)); Assert.That(signed.y, Is.GreaterThan(0));
            Assert.That(signed.z, Is.LessThan(0)); Assert.That(signed.w, Is.LessThan(0));
            Assert.That(signed.w, Is.EqualTo(signed.x + signed.y + signed.z).Within(.001));
            Assert.That(Vector3.Distance(corrector.PlanarErrorDirection, direction), Is.LessThan(.00001));
            corrector.CorrectPlanar(body.position, -direction * 4);
            Assert.That(Vector3.Distance(corrector.PlanarErrorDirection, direction), Is.LessThan(.00001));
            Assert.That(corrector.PlanarSignedForces.z, Is.LessThan(0), "At zero error, retain the last direction");
            corrector.CorrectPlanar(body.position - direction, Vector3.zero);
            Assert.That(corrector.PlanarSignedForces.x, Is.GreaterThan(0), "P is toward the target even after overshoot");
            Assert.That(Vector3.Dot(corrector.PlanarErrorDirection, direction), Is.LessThan(-.999f));
            corrector.Reset();
            Assert.That(corrector.PlanarErrorDirection, Is.EqualTo(Vector3.zero));
            Assert.That(corrector.PlanarSignedForces, Is.EqualTo(Vector4.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    static Drive424InputProtocol.State ReferenceSample(uint sequence, float x, float heading = 0)
        => new Drive424InputProtocol.State { sequence = sequence, position = new Vector3(x, 0, 0), heading = heading };
    [Test]
    public void ReferenceFilterRejectsAnIsolatedJumpWithoutPoisoningVelocity()
    {
        var filter = new Drive424ReferenceFilter();
        Assert.That(filter.Push(ReferenceSample(1, 0), 0), Is.True);
        Assert.That(filter.Push(ReferenceSample(2, 5), .05), Is.True);
        Assert.That(filter.Push(ReferenceSample(3, 100, 120), .1), Is.False);
        Assert.That(filter.Reference.sequence, Is.EqualTo(2));
        Assert.That(filter.Velocity.x, Is.EqualTo(100).Within(.001));
        Assert.That(filter.Push(ReferenceSample(4, 15), .15), Is.True);
        Assert.That(filter.Reference.position.x, Is.EqualTo(15));
        Assert.That(filter.Velocity.x, Is.EqualTo(100).Within(.001));
        Assert.That(filter.YawRate, Is.Zero);
        Assert.That(filter.Push(ReferenceSample(5, 300), .15), Is.False, "Duplicate source time cannot create velocity");
        Assert.That(filter.Reference.sequence, Is.EqualTo(4));
        Assert.That(filter.Push(ReferenceSample(6, float.NaN), .2), Is.False);
    }
    [Test]
    public void ReferenceFilterConfirmsARealRelocationAndDerivesVelocityOnlyOnTheNewTrajectory()
    {
        var filter = new Drive424ReferenceFilter();
        filter.Push(ReferenceSample(1, 0), 0); filter.Push(ReferenceSample(2, 5), .05);
        Assert.That(filter.Push(ReferenceSample(3, 100, 90), .1), Is.False);
        Assert.That(filter.Push(ReferenceSample(4, 101, 90), .15), Is.True);
        Assert.That(filter.Velocity.x, Is.EqualTo(20).Within(.001));
        Assert.That(filter.YawRate, Is.Zero);
        Assert.That(filter.Push(ReferenceSample(5, 102, 90), .2), Is.True);
        filter.Reset(); Assert.That(filter.HasReference, Is.False); Assert.That(filter.HasVelocity, Is.False);
        Assert.That(filter.Push(ReferenceSample(1, 0, 179), 0), Is.True);
        Assert.That(filter.Push(ReferenceSample(2, 0, -179), .05), Is.True);
        Assert.That(filter.YawRate, Is.EqualTo(40).Within(.001));
    }
    [TestCase(10)]
    [TestCase(20)]
    [TestCase(40)]
    public void RecoveryRequiresPersistentFreshDistinctReferencesAcrossArrivalIntervals(int frequency)
    {
        var gate = new Drive424RecoveryGate();
        Assert.That(gate.ShouldReset(true, true, 0, 10), Is.False);
        for (int i = 0; i < 20; i++) Assert.That(gate.ShouldReset(true, false, 0, 10), Is.False);
        Assert.That(gate.ShouldReset(true, true, 1d / frequency, 0), Is.False, "A transient error clears recovery");
        for (int i = 0; i < 2; i++) Assert.That(gate.ShouldReset(true, true, 1 + i / (double)frequency, 10), Is.False);
        bool reset = false;
        for (int i = 2; i <= 5 && !reset; i++) reset = gate.ShouldReset(true, true, 1 + i / (double)frequency, 10);
        Assert.That(reset, Is.True);
        Assert.That(gate.ShouldReset(true, true, 2, 10), Is.False);
        Assert.That(gate.ShouldReset(false, true, 2.2, 10), Is.False, "Stale or capped prediction must not recover");
        Assert.That(gate.ShouldReset(true, true, 2.3, 10), Is.False);
        Assert.That(gate.ShouldReset(true, true, 2.4, 2.5f), Is.False, "Threshold stays strictly greater than 2.5 m");
    }
    [Test]
    public void SuspendingAnUncertainTargetClearsForceHistoryAndResumesWithoutAnIntegralKick()
    {
        var go = new GameObject("Inactive uncertain target body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>();
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.ki = 1000; input.positionCorrector.Init(body);
            input.CorrectPosition(true, Vector3.right, Vector3.right);
            Assert.That(input.positionCorrector.Force.magnitude, Is.GreaterThan(0));
            input.SuspendPositionCorrection();
            Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
            Assert.That(input.positionCorrector.PlanarI, Is.EqualTo(Vector3.zero));
            input.SuspendPositionCorrection();
            var clean = CorrectionSettings(); clean.ki = 1000; clean.Init(body);
            Vector3 target = Vector3.right * .01f;
            input.CorrectPosition(true, target, Vector3.right); clean.CorrectPlanar(target, Vector3.right);
            Assert.That(input.positionCorrector.Force, Is.EqualTo(clean.Force));
            Assert.That(body.position, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    static void EnableSegmentTestBehaviour(VehicleBehaviour behaviour, VehicleBase car)
    {
        if (Application.isPlaying) return;
        // EditMode does not run VPP's Play Mode vehicle registration lifecycle.
        typeof(VehicleBehaviour).GetProperty("vehicle").SetValue(behaviour, car);
        behaviour.OnEnableVehicle();
    }
    [Test]
    public void CloneResetsItsOwnLapDistanceWithoutTouchingTheSharedTimer()
    {
        var staging = new GameObject("Inactive segment source"); staging.SetActive(false);
        var timerObject = new GameObject("Shared lap timer");
        var timer = timerObject.AddComponent<VehiclePhysics.Timing.LapTimer>();
        int sharedEvents = 0; timer.onBeginLap += () => sharedEvents++;
        var markObject = new GameObject("Start line"); markObject.SetActive(false); markObject.transform.SetParent(timerObject.transform);
        var box = markObject.AddComponent<BoxCollider>(); box.isTrigger = true;
        var mark = markObject.AddComponent<VehiclePhysics.Timing.LapSectorMark>(); markObject.SetActive(true);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            using (var clone = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null)) {
                Assert.That(timer.onBeginLap.GetInvocationList().Length, Is.EqualTo(1), "Clone must not subscribe to shared lap events");
                Assert.That(clone.Root.GetComponentsInChildren<VehiclePhysics.Timing.Transponder>(true), Is.Empty);
                var regen = clone.Root.GetComponentInChildren<Perrinn424.Perrinn424RegenPower>(true);
                EnableSegmentTestBehaviour(clone.LapProgress, clone.Car);
                EnableSegmentTestBehaviour(regen, clone.Car);
                Assert.That(timer.onBeginLap.GetInvocationList().Length, Is.EqualTo(1));
                Assert.That(regen.UsesIndependentLapEvents, Is.True);
                Assert.That(regen.LapStarted, Is.False);
                var body = clone.Car.GetComponent<Rigidbody>(); body.position = new Vector3(0, 0, 2); body.velocity = Vector3.forward * 10;
                clone.LapProgress.DetectionPoint = null;
                Assert.That(clone.LapProgress.TryPassStartLine(mark), Is.True);
                clone.Car.telemetry.Update(Time.fixedDeltaTime, body.position, false, Vector3.zero);
                Assert.That(clone.Car.telemetry.latest.distance, Is.EqualTo(2.5).Within(.001));
                Assert.That(regen.LapStarted, Is.True);
                Assert.That(sharedEvents, Is.Zero); Assert.That(clone.LapProgress.StartLinePasses, Is.EqualTo(1));
                Assert.That(clone.LapProgress.TryPassStartLine(mark), Is.False, "Additional colliders cannot reset the lap repeatedly");
                mark.sector = 1;
                Assert.That(clone.LapProgress.TryPassStartLine(mark), Is.False);
            }
            Assert.That(timer.onBeginLap.GetInvocationList().Length, Is.EqualTo(1));
        } finally { UnityEngine.Object.DestroyImmediate(staging); UnityEngine.Object.DestroyImmediate(timerObject); }
    }
    [UnityTest, Timeout(30000)]
    public IEnumerator NoDrsPowerAndRegenSegmentsEvaluateEachClonesOwnDistance()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
            UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();
        var staging = new GameObject("Inactive segment comparison source"); staging.SetActive(false);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            using (var one = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null))
            using (var two = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null)) {
                one.LapProgress.InitialDistance = 123; two.LapProgress.InitialDistance = 456;
                one.Root.transform.position = Vector3.right * 1000;
                // The prefab template is deliberately inactive; activate the independent cars.
                one.Root.transform.SetParent(null, true); two.Root.transform.SetParent(null, true);
                float initializedAt = Time.fixedTime + .02f;
                while (Time.fixedTime < initializedAt) yield return null;
                Assert.That(one.Car.telemetry.latest.distance, Is.EqualTo(123).Within(.1));
                Assert.That(two.Car.telemetry.latest.distance, Is.EqualTo(456).Within(.1));
                foreach (var clone in new[] { one, two }) {
                    var limiter = clone.Root.GetComponentInChildren<Perrinn424SpeedLimiter>(true);
                    typeof(Perrinn424SpeedLimiter).GetField("speedLimiterSegments", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        .SetValue(limiter, new[] { new Perrinn424SpeedLimiter.SpeedLimiterArray { segmentStart = 100, segmentEnd = 200, minimumLimiter = .35f } });
                    clone.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).noDRSSegment = new[] {
                        new Perrinn424Aerodynamics.NoDRSarray { segmentStart = 100, segmentEnd = 200 } };
                    var regen = clone.Root.GetComponentInChildren<Perrinn424.Perrinn424RegenPower>(true);
                    regen.regenPowerSegments = new[] { new Perrinn424.Perrinn424RegenPower.RegenPowerArray {
                        segmentStart = 100, segmentEnd = 200, regenPowerGain = .2f } };
                    EnableSegmentTestBehaviour(limiter, clone.Car);
                    EnableSegmentTestBehaviour(clone.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true), clone.Car);
                    EnableSegmentTestBehaviour(regen, clone.Car);
                    regen.BeginLap();
                }
                one.Car.telemetry.latest.distance = 250; two.Car.telemetry.latest.distance = 150;
                foreach (var clone in new[] { one, two }) {
                    clone.Root.GetComponentInChildren<Perrinn424SpeedLimiter>(true).FixedUpdateVehicle();
                    clone.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).FixedUpdateVehicle();
                    clone.Root.GetComponentInChildren<Perrinn424.Perrinn424RegenPower>(true).FixedUpdateVehicle();
                }
                Assert.That(one.Car.mguLimiter, Is.EqualTo(1)); Assert.That(two.Car.mguLimiter, Is.EqualTo(.35f));
                Assert.That(one.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).noDRSseg, Is.Zero);
                Assert.That(two.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).noDRSseg, Is.EqualTo(1));
                Assert.That(one.Car.regenPowerGain, Is.EqualTo(1)); Assert.That(two.Car.regenPowerGain, Is.EqualTo(.2f));
                two.Car.telemetry.latest.distance = 300;
                two.Root.GetComponentInChildren<Perrinn424SpeedLimiter>(true).FixedUpdateVehicle();
                two.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).FixedUpdateVehicle();
                two.Root.GetComponentInChildren<Perrinn424.Perrinn424RegenPower>(true).FixedUpdateVehicle();
                Assert.That(two.Car.mguLimiter, Is.EqualTo(1));
                Assert.That(two.Root.GetComponentInChildren<Perrinn424Aerodynamics>(true).noDRSseg, Is.Zero);
                Assert.That(two.Car.regenPowerGain, Is.EqualTo(1));
                // Exercise the actual Unity trigger and full VPP lifecycle as well.
                one.Root.SetActive(false); two.Input.enabled = false;
                var timerObject = new GameObject("Independent start-line integration timer");
                try {
                    var timer = timerObject.AddComponent<VehiclePhysics.Timing.LapTimer>();
                    int sharedEvents = 0; timer.onBeginLap += () => sharedEvents++;
                    var markObject = new GameObject("Physical start line"); markObject.SetActive(false);
                    markObject.transform.SetParent(timerObject.transform); markObject.transform.position = Vector3.forward * 10;
                    var box = markObject.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(20, 20, .5f);
                    markObject.AddComponent<VehiclePhysics.Timing.LapSectorMark>(); markObject.SetActive(true);
                    var body = two.Car.GetComponent<Rigidbody>();
                    body.position = Vector3.zero; body.rotation = Quaternion.identity; body.useGravity = false;
                    body.constraints = RigidbodyConstraints.FreezePositionY | RigidbodyConstraints.FreezeRotation;
                    body.velocity = Vector3.forward * 10; two.LapProgress.DetectionPoint = null;
                    Action coast = () => Drive424CloneInput.Apply(two.Car, true,
                        new Drive424InputProtocol.State { gear = Drive424InputProtocol.Gear.Neutral });
                    two.Car.onBeforeUpdateBlocks += coast;
                    try {
                        float until = Time.fixedTime + 2;
                        while (Time.fixedTime < until) yield return null;
                        Assert.That(body.position.z, Is.GreaterThan(12));
                        Assert.That(two.LapProgress.StartLinePasses, Is.EqualTo(1));
                        Assert.That(two.Car.telemetry.latest.distance, Is.LessThan(body.position.z - 5));
                        Assert.That(sharedEvents, Is.Zero, "Physical clone crossings must not publish car-one lap events");
                    } finally { two.Car.onBeforeUpdateBlocks -= coast; }
                } finally { UnityEngine.Object.DestroyImmediate(timerObject); }
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
        yield return new ExitPlayMode();
    }
    [TestCase(600000f, true, 900000f)]
    [TestCase(600000f, false, 300000f)]
    [TestCase(0f, true, 1f)]
    [TestCase(0f, false, 0f)]
    [TestCase(1f, true, 1.5f)]
    [TestCase(1f, false, .5f)]
    [TestCase(1000000000f, true, 1000000000f)]
    public void LiveGainButtonsUseFiftyPercentStepsAndCanStartFromZero(float gain, bool increase, float expected)
    {
        Assert.That(Drive424CloneFeedback.StepGain(gain, increase), Is.EqualTo(expected));
    }
    [Test]
    public void AllFourTraceChannelsUseOneScaleAndExpireOldPeaks()
    {
        using (var trace = new Drive424PidTrace()) {
            trace.Add(0, new Vector4(1000, 0, -2000, -15), new Vector4(0, 5000, -3, 9), true);
            Assert.That(trace.ScaleMaximum, Is.EqualTo(5000), "The scale includes both axles and contributions that cancel in the total force");
            Assert.That(trace.Latest.Forces.w, Is.EqualTo(-15));
            Assert.That(trace.Latest.RearForces.y, Is.EqualTo(5000));
            Assert.That(trace.Latest.Forces.z, Is.EqualTo(-2000));
            trace.Add(11, new Vector4(5, 2, 0, 3), true);
            Assert.That(trace.Count, Is.EqualTo(1));
            Assert.That(trace.ScaleMaximum, Is.EqualTo(5), "Every channel shares the new range after the old peak expires");
            trace.Add(11, new Vector4(2, 0, 0, 1), true);
            Assert.That(trace.Count, Is.EqualTo(1)); Assert.That(trace.ScaleMaximum, Is.EqualTo(2));
        }
    }
    [Test]
    public void ErrorGraphHasIndependentMetreScaleAndExpiresPeaksAndUnavailableTraces()
    {
        using (var forces = new Drive424PidTrace())
        using (var errors = new Drive424PidTrace(.05f)) {
            forces.Add(0, new Vector4(100000, 0, 0, 0), true);
            errors.Add(0, new Vector4(.12f, 0, 0, 0), new Vector4(.35f, 0, 0, 0), true, true);
            Assert.That(errors.ScaleMaximum, Is.EqualTo(.5f).Within(.00001));
            Assert.That(forces.ScaleMaximum, Is.EqualTo(100000));
            errors.Add(11, new Vector4(.02f, 0, 0, 0), new Vector4(100, 0, 0, 0), true, false);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors.Latest.Valid, Is.True);
            Assert.That(errors.Latest.RearValid, Is.False);
            Assert.That(errors.ScaleMaximum, Is.EqualTo(.05f).Within(.00001));
            errors.Add(11.05, Vector4.zero, new Vector4(.8f, 0, 0, 0), false, true);
            Assert.That(errors.Latest.Valid, Is.False);
            Assert.That(errors.Latest.RearValid, Is.True);
            Assert.That(errors.ScaleMaximum, Is.EqualTo(1));
            errors.Add(22, Vector4.zero, Vector4.zero, false, false);
            Assert.That(errors.ScaleMaximum, Is.EqualTo(.05f).Within(.00001));
            errors.Dispose();
            Assert.That(errors.Count, Is.Zero);
            Assert.That(errors.ScaleMaximum, Is.EqualTo(.05f));
        }
    }
    [Test]
    public void TraceHistoryIsBoundedAndMarksInvalidDataAsGaps()
    {
        using (var trace = new Drive424PidTrace()) {
            for (int i = 0; i < 500; i++) trace.Add(i * .01, Vector4.one, true);
            Assert.That(trace.Count, Is.EqualTo(Drive424PidTrace.Capacity));
            trace.Add(5.1, new Vector4(float.NaN, 0, 0, 0), true);
            Assert.That(trace.Latest.Valid, Is.False);
            trace.Add(5.15, Vector4.one, new Vector4(0, float.NaN, 0, 0), true);
            Assert.That(trace.Latest.Valid, Is.False);
            trace.Add(5.2, Vector4.one, false); Assert.That(trace.Latest.Valid, Is.False);
            trace.Add(1, Vector4.one, true); Assert.That(trace.Count, Is.EqualTo(1), "A reversed clock starts a new history");
        }
    }
    [TestCase(0)]
    [TestCase(1)]
    public void PlanarTermVectorsExplainTheForceAndResetInBothProportionalModes(int mode)
    {
        var go = new GameObject("PID term diagnostics body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false; body.velocity = Vector3.right * 2;
            var corrector = CorrectionSettings(); corrector.ki = 500;
            corrector.mode = (EdyCommonTools.PIDController.ProportionalMode)mode; corrector.Init(body);
            var target = body.position + new Vector3(.01f, 0, .005f);
            corrector.CorrectPlanar(target, Vector3.zero); corrector.CorrectPlanar(target, Vector3.zero);
            Vector3 sum = corrector.PlanarP + corrector.PlanarI + corrector.PlanarD;
            Assert.That(Vector3.Distance(Vector3.ClampMagnitude(sum, corrector.max), corrector.Force), Is.LessThan(.05));
            Assert.That(corrector.PlanarP.magnitude, Is.GreaterThan(0));
            Assert.That(corrector.PlanarI.magnitude, Is.GreaterThan(0));
            Assert.That(corrector.PlanarD.magnitude, Is.GreaterThan(0));
            corrector.max = 1000; corrector.CorrectPlanar(target, Vector3.zero);
            sum = corrector.PlanarP + corrector.PlanarI + corrector.PlanarD;
            Assert.That(Vector3.Distance(Vector3.ClampMagnitude(sum, corrector.max), corrector.Force), Is.LessThan(.05));
            corrector.Reset();
            Assert.That(corrector.PlanarP, Is.EqualTo(Vector3.zero));
            Assert.That(corrector.PlanarI, Is.EqualTo(Vector3.zero));
            Assert.That(corrector.PlanarD, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void LiveGainChangeAffectsTheNextForceCalculation()
    {
        var go = new GameObject("Live gain body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var corrector = CorrectionSettings(); corrector.kd = 0; corrector.Init(body);
            var target = body.position + Vector3.right * .001f;
            corrector.CorrectPlanar(target, Vector3.zero); float before = corrector.Force.x;
            corrector.kp = Drive424CloneFeedback.StepGain(corrector.kp, true);
            corrector.CorrectPlanar(target, Vector3.zero);
            Assert.That(corrector.Force.x, Is.EqualTo(before * 1.5f).Within(.01));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [TestCase(0)]
    [TestCase(1)]
    public void IndependentIntegralCapAndGainResetPreserveOtherTermsAndLimits(int mode)
    {
        var go = new GameObject("Integral cap body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var corrector = CorrectionSettings();
            corrector.mode = (EdyCommonTools.PIDController.ProportionalMode)mode;
            Assert.That(corrector.PlanarIntegralLimit, Is.EqualTo(corrector.max), "Original I cap starts at the existing output limit");
            corrector.ki = 100000; corrector.PlanarIntegralLimit = 2; corrector.Init(body);
            var target = body.position + Vector3.right;
            corrector.CorrectPlanar(target, Vector3.right); corrector.CorrectPlanar(target, Vector3.right);
            Assert.That(corrector.PlanarI.magnitude, Is.LessThanOrEqualTo(2.001));
            Assert.That(corrector.PlanarP.magnitude, Is.LessThanOrEqualTo(corrector.maxForceP + .1f));
            Assert.That(corrector.Force.magnitude, Is.LessThanOrEqualTo(corrector.max + .1f));
            float kp = corrector.kp, kd = corrector.kd, pLimit = corrector.maxForceP, dLimit = corrector.maxForceD;
            Drive424CloneFeedback.ResetTerm(corrector, 1, 0);
            Assert.That(corrector.ki, Is.Zero); Assert.That(corrector.PlanarIntegralLimit, Is.EqualTo(2));
            Assert.That(corrector.PlanarI, Is.EqualTo(Vector3.zero));
            Assert.That(corrector.kp, Is.EqualTo(kp)); Assert.That(corrector.kd, Is.EqualTo(kd));
            Assert.That(corrector.maxForceP, Is.EqualTo(pLimit)); Assert.That(corrector.maxForceD, Is.EqualTo(dLimit));
            corrector.CorrectPlanar(target, Vector3.right);
            Assert.That(corrector.PlanarI.magnitude, Is.LessThan(.1));
            Drive424CloneFeedback.ResetTerm(corrector, 0, 1234);
            Assert.That(corrector.kp, Is.EqualTo(1234)); Assert.That(corrector.maxForceP, Is.EqualTo(pLimit));
            Assert.That(corrector.kd, Is.EqualTo(kd));
            Drive424CloneFeedback.ResetTerm(corrector, 2, 789);
            Assert.That(corrector.kd, Is.EqualTo(789)); Assert.That(corrector.maxForceD, Is.EqualTo(dLimit));
            Assert.That(corrector.kp, Is.EqualTo(1234));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [TestCase(0)]
    [TestCase(1)]
    public void UncappedPlanarControllerAppliesEveryTermAndTotalAboveLegacyLimits(int mode)
    {
        var go = new GameObject("Uncapped planar body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var corrector = new PositionCorrector {
                kp = 1000, ki = 100000, kd = 100, max = 1, maxForceP = 1, maxForceD = 1,
                PlanarIntegralLimit = 1, PlanarForceLimitsEnabled = false,
                mode = (EdyCommonTools.PIDController.ProportionalMode)mode
            };
            corrector.Init(body);
            Vector3 target = body.position + new Vector3(1, 3, 0);
            Vector3 velocity = new Vector3(2, 5, 0);
            corrector.CorrectPlanar(target, velocity);
            Assert.That(corrector.PlanarD, Is.EqualTo(Vector3.zero), "First correction has no derivative kick");
            corrector.CorrectPlanar(target, velocity);
            Assert.That(corrector.PlanarP.magnitude, Is.GreaterThan(1));
            Assert.That(corrector.PlanarI.magnitude, Is.GreaterThan(1));
            Assert.That(corrector.PlanarD.magnitude, Is.GreaterThan(1));
            Assert.That(corrector.Force.magnitude, Is.GreaterThan(1));
            Assert.That(Vector3.Distance(corrector.Force,
                corrector.PlanarP + corrector.PlanarI + corrector.PlanarD), Is.LessThan(.001));
            Assert.That(corrector.Force.y, Is.EqualTo(0).Within(.001));
            corrector.Reset();
            Assert.That(corrector.Force, Is.EqualTo(Vector3.zero));
            corrector.enabled = false; corrector.CorrectPlanar(target, velocity);
            Assert.That(corrector.Force, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void BothCloneAxlesCanApplyForcesAboveZeroLegacyLimitsAndStillStopWhenStale()
    {
        var go = new GameObject("Inactive uncapped axle body"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = new PositionCorrector {
                kp = 1000, ki = 100000, kd = 100, PlanarForceLimitsEnabled = false,
                max = 0, maxForceP = 0, maxForceD = 0, PlanarIntegralLimit = 0
            };
            input.positionCorrector.Init(body);
            for (int step = 0; step < 2; step++) input.CorrectAxles(Vector3.right, Vector3.right * 2, 0, 0);
            foreach (var corrector in new[] { input.positionCorrector, input.RearCorrector }) {
                Assert.That(corrector.PlanarForceLimitsEnabled, Is.False);
                Assert.That(corrector.PlanarP.magnitude, Is.GreaterThan(0));
                Assert.That(corrector.PlanarI.magnitude, Is.GreaterThan(0));
                Assert.That(corrector.PlanarD.magnitude, Is.GreaterThan(0));
                Assert.That(corrector.Force.magnitude, Is.GreaterThan(0));
            }
            input.CorrectPosition(false, Vector3.zero);
            Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
            Assert.That(input.RearCorrector.Force, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    static PositionCorrector CorrectionSettings() => new PositionCorrector {
        kp = 600000, ki = 0, kd = 10000, max = 100000,
        maxForceP = 10000, maxForceD = 100000,
        localApplicationPosition = new Vector3(0, .32f, -.75f)
    };
    [UnityTest]
    public IEnumerator PlanarCorrectionActsInTheTiltedCarPlaneAtTheAutopilotPoint()
    {
        var go = new GameObject("Correction body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false; body.mass = 1000;
            body.position = new Vector3(4, 2, -8); body.rotation = Quaternion.Euler(23, 38, -17);
            var corrector = CorrectionSettings(); corrector.kd = 0; corrector.Init(body);
            yield return null;
            Vector3 origin = body.position; Quaternion rotation = body.rotation;
            Vector3 planarError = rotation * new Vector3(3, 0, 4);
            corrector.CorrectPlanar(origin + rotation * new Vector3(3, 9, 4));
            Assert.That(corrector.Error, Is.EqualTo(5).Within(.0001));
            Assert.That(corrector.Force.magnitude, Is.EqualTo(corrector.maxForceP).Within(.1));
            Assert.That(Vector3.Dot(corrector.Force.normalized, planarError.normalized), Is.GreaterThan(.9999));
            Assert.That(Vector3.Dot(corrector.Force, rotation * Vector3.up), Is.EqualTo(0).Within(.01));
            Assert.That(Mathf.Abs(corrector.Force.y), Is.GreaterThan(1), "Car-plane force is not world-horizontal on slopes");
            Assert.That(Vector3.Distance(corrector.ApplicationPosition, go.transform.TransformPoint(corrector.localApplicationPosition)), Is.LessThan(.0001));
            Assert.That(body.position, Is.EqualTo(origin), "No teleport before physics integrates the force");
            Assert.That(body.rotation, Is.EqualTo(rotation));
            corrector.Reset();
            corrector.CorrectPlanar(body.position);
            Assert.That(corrector.Error, Is.Zero, "The offset application point must not bias origin error");
            Assert.That(corrector.Force, Is.EqualTo(Vector3.zero));
            corrector.CorrectPlanar(body.position + (body.rotation * Vector3.up) * 7);
            Assert.That(corrector.Error, Is.LessThan(.00001), "Ignore displacement along the car up axis");
        } finally {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }
    [Test]
    public void PlanarCorrectionUsesTheSharedGainsAndScheduledForceLimits()
    {
        var go = new GameObject("PID comparison body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var planar = CorrectionSettings(); planar.kd = 0; planar.Init(body);
            foreach (float distance in new[] { .005f, .1f, 3f, .2f }) {
                planar.CorrectPlanar(body.position + Vector3.right * distance, Vector3.zero);
                Assert.That(planar.Error, Is.EqualTo(distance).Within(.00001));
                Assert.That(planar.Force.x, Is.EqualTo(Mathf.Min(planar.kp * distance, planar.maxForceP)).Within(.1));
                Assert.That(planar.Force.y, Is.Zero.Within(.0001));
                Assert.That(planar.Force.z, Is.Zero.Within(.0001));
                Assert.That(planar.Force.magnitude, Is.LessThanOrEqualTo(planar.max));
            }
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void SampledReferenceDampingUsesRelativeVelocityWithoutPacketHoldOrJumpKicks()
    {
        var go = new GameObject("Sampled position damping body");
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var corrector = CorrectionSettings(); corrector.kp = 0; corrector.Init(body);
            Vector3 referenceVelocity = Vector3.forward * 10;
            Vector3 target = body.position + Vector3.forward;
            body.velocity = referenceVelocity;
            corrector.CorrectPlanar(target, referenceVelocity);
            corrector.CorrectPlanar(target, referenceVelocity);
            Assert.That(corrector.Force.magnitude, Is.LessThan(.001), "Matching velocities must not brake against a held packet position");
            body.velocity += Vector3.right * 2;
            corrector.CorrectPlanar(target, referenceVelocity);
            Assert.That(corrector.Force.x, Is.EqualTo(-20000).Within(.1), "D opposes the actual lateral velocity difference");
            Assert.That(corrector.Force.z, Is.Zero.Within(.001));
            corrector.CorrectPlanar(target + Vector3.forward * 50, referenceVelocity);
            Assert.That(corrector.Force.z, Is.Zero.Within(.001), "A new position packet must not create a longitudinal D spike");
            corrector.max = 5000;
            corrector.CorrectPlanar(target, referenceVelocity);
            Assert.That(corrector.Force.magnitude, Is.EqualTo(5000).Within(.1));
            corrector.Reset();
            corrector.CorrectPlanar(target, referenceVelocity);
            Assert.That(corrector.Force, Is.EqualTo(Vector3.zero), "Reset starts without a derivative kick");
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [UnityTest]
    public IEnumerator CloneCorrectionDropsStaleTargetsAndResetsPidHistoryBeforeResuming()
    {
        var go = new GameObject("Inactive clone input"); go.SetActive(false);
        try {
            var body = go.AddComponent<Rigidbody>(); body.useGravity = false;
            var input = go.AddComponent<Drive424CloneInput>();
            input.positionCorrector = CorrectionSettings(); input.positionCorrector.Init(body);
            yield return null;
            input.CorrectPosition(true, new Vector3(3, 0, 4));
            Assert.That(input.positionCorrector.Error, Is.EqualTo(5));
            input.CorrectPosition(false, new Vector3(100, 0, 100));
            Assert.That(input.positionCorrector.Error, Is.Zero);
            Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
            Assert.That(input.positionCorrector.PID, Is.Zero);
            input.CorrectPosition(false, new Vector3(100, 0, 100));
            yield return null;
            var clean = CorrectionSettings(); clean.Init(body);
            Vector3 target = new Vector3(-.03f, 0, -.04f);
            input.CorrectPosition(true, target); clean.CorrectPlanar(target);
            Assert.That(Vector3.Distance(input.positionCorrector.Force, clean.Force), Is.LessThan(.1));
            Assert.That(Vector3.Dot(input.positionCorrector.Force, body.rotation * Vector3.up), Is.EqualTo(0).Within(.01));
            input.positionCorrector.enabled = false;
            input.CorrectPosition(true, target);
            Assert.That(input.positionCorrector.Force, Is.EqualTo(Vector3.zero));
        } finally { UnityEngine.Object.DestroyImmediate(go); }
    }
    [Test]
    public void CloneCopiesTheSelectedCarsActualAutopilotSettingsWithoutSharingItsPid()
    {
        var staging = new GameObject("Inactive source staging"); staging.SetActive(false);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var tuning = source.GetComponentInChildren<Autopilot>(true).lateralCorrector;
            tuning.kp = 12345; tuning.ki = 17; tuning.kd = 456;
            tuning.max = 8765; tuning.maxForceP = 2345; tuning.maxForceD = 3456;
            tuning.localApplicationPosition = new Vector3(.1f, .42f, -.95f);
            using (var clone = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null)) {
                var copy = clone.Input.positionCorrector;
                Assert.That(copy, Is.Not.SameAs(tuning));
                Assert.That(copy.PlanarForceLimitsEnabled, Is.False);
                Assert.That(clone.Input.RearCorrector.PlanarForceLimitsEnabled, Is.False);
                Assert.That(tuning.PlanarForceLimitsEnabled, Is.True, "Normal autopilot retains its limits");
                var expected = JsonUtility.FromJson<PositionCorrector>(JsonUtility.ToJson(tuning));
                Drive424ClonePidSettings.ApplyProjectDefaults(expected);
                Assert.That(JsonUtility.ToJson(copy), Is.EqualTo(JsonUtility.ToJson(expected)));
                Assert.That(copy.PlanarIntegralLimit, Is.EqualTo(expected.PlanarIntegralLimit));
                copy.kp = 1;
                Assert.That(tuning.kp, Is.EqualTo(12345), "Clone tuning does not mutate car one");
                Assert.That(clone.Root.GetComponentsInChildren<BaseAutopilot>(true), Is.Empty, "No autopilot startup or input writer on car two");
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test]
    public void CarPairIgnoresEachOtherButKeepsTrackCollisionsAndGlobalLayerSettings()
    {
        var main = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var clone = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var track = GameObject.CreatePrimitive(PrimitiveType.Cube);
        try {
            var a = main.GetComponent<Collider>(); var b = clone.GetComponent<Collider>(); var c = track.GetComponent<Collider>();
            bool layer = Physics.GetIgnoreLayerCollision(0, 0);
            Drive424PhysicsClone.IgnoreCarCollisions(main, clone);
            Assert.That(Physics.GetIgnoreCollision(a, b), Is.True);
            Assert.That(Physics.GetIgnoreCollision(a, c), Is.False);
            Assert.That(Physics.GetIgnoreCollision(b, c), Is.False);
            Assert.That(Physics.GetIgnoreLayerCollision(0, 0), Is.EqualTo(layer));
        } finally { UnityEngine.Object.DestroyImmediate(main); UnityEngine.Object.DestroyImmediate(clone); UnityEngine.Object.DestroyImmediate(track); }
    }
    [Test]
    public void CloneDiscardsGeneratedWheelBodiesAndPreservesAuthoredBodiesAndTheSource()
    {
        var staging = new GameObject("Inactive source staging"); staging.SetActive(false);
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var generated = new GameObject("Generated wheel actor"); generated.transform.SetParent(source.transform);
            generated.hideFlags = HideFlags.DontSave;
            generated.AddComponent<Rigidbody>(); generated.AddComponent<BoxCollider>();
            var authored = new GameObject("Authored physics attachment"); authored.transform.SetParent(source.transform);
            authored.AddComponent<Rigidbody>().isKinematic = true;
            int sourceBodies = source.GetComponentsInChildren<Rigidbody>(true).Length;
            using (var clone = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null)) {
                Assert.That(clone.Root.transform.Find("Generated wheel actor"), Is.Null);
                Assert.That(clone.Root.transform.Find("Authored physics attachment").GetComponent<Rigidbody>(), Is.Not.Null);
                Assert.That(clone.Root.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(sourceBodies - 1));
                Assert.That(source.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(sourceBodies));
                Assert.That(generated, Is.Not.Null); Assert.That(authored, Is.Not.Null);
            }
        } finally { UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test]
    public void CloneRetainsPhysicsAndRemovesLocalControlsHardwareRecordersCamerasAndAutopilot()
    {
        var staging = new GameObject("Inactive source staging"); staging.SetActive(false);
        GameObject source = null;
        try {
            source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var car = source.GetComponent<Perrinn424CarController>();
            using (var clone = new Drive424PhysicsClone(car, null)) {
                Assert.That(clone.Car, Is.Not.Null); Assert.That(clone.Root.GetComponent<Rigidbody>().isKinematic, Is.False);
                var warning = clone.Root.GetComponent<Perrinn424CollisionWarningLights>();
                Assert.That(warning, Is.Not.Null);
                Assert.That(warning.enabled, Is.True);
                Assert.That(warning.lamps.Length, Is.GreaterThan(0));
                Assert.That(warning.lamps.Length, Is.EqualTo(car.GetComponent<Perrinn424CollisionWarningLights>().lamps.Length));
                Assert.That(warning.lamps.All(lamp => lamp.transform.IsChildOf(clone.Root.transform)), Is.True);
                Assert.That(clone.Root.GetComponentsInChildren<WheelColliderBehaviour>(true).Length, Is.EqualTo(4));
                foreach (var script in clone.Root.GetComponentsInChildren<MonoBehaviour>(true))
                    Assert.That(script is Drive424CloneInput || script is Drive424CloneLapProgress || script is Drive424DamperStepCorrection || Drive424PhysicsClone.Keeps(script.GetType()), Is.True, script.GetType().FullName);
                var visuals = clone.Root.GetComponentInChildren<VPVisualEffects>(true);
                Assert.That(visuals, Is.Not.Null);
                Assert.That(visuals.steeringWheel, Is.Not.Null);
                Assert.That(visuals.steeringWheel.IsChildOf(clone.Root.transform), Is.True);
                Assert.That(visuals.headLightsToggleKey, Is.EqualTo(VersionCompatibility.UnityKey.None));
                Assert.That(clone.Root.GetComponent<Perrinn424.Perrinn424Input>(), Is.Null);
                Assert.That(clone.Root.GetComponentsInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>(true), Is.Empty);
                Assert.That(clone.Root.GetComponentsInChildren<Camera>(true).All(c => !c.enabled), Is.True);
                Assert.That(clone.Root.GetComponentsInChildren<AudioListener>(true).All(c => !c.enabled), Is.True);
                Assert.That(clone.Root.GetComponentsInChildren<Renderer>(true).Length,
                    Is.EqualTo(source.GetComponentsInChildren<Renderer>(true).Length));
                Assert.That(source.GetComponentInChildren<Perrinn424.Perrinn424Input>(true).enabled, Is.True);
            }
        } finally { if (source != null) UnityEngine.Object.DestroyImmediate(source); UnityEngine.Object.DestroyImmediate(staging); }
    }
    [Test]
    public void VelocityPacketsRoundTripBothHorizontalComponentsAndBindThemToTheMac()
    {
        var state = new Drive424InputProtocol.State { sequence = 1, sentAt = 10, hasHorizontalVelocity = true,
            position = new Vector3(5, 7, 9), heading = 32, horizontalVelocity = new Vector2(80, -12) };
        var bytes = Drive424InputProtocol.Encode(state, Ticket, Key, 1);
        Assert.That(bytes.Length, Is.EqualTo(52 + Ticket.Length + 32));
        Assert.That(Drive424InputProtocol.Decode(bytes, Ticket, Key, out var decoded), Is.True);
        Assert.That(decoded.hasHorizontalVelocity, Is.True);
        Assert.That(decoded.horizontalVelocity, Is.EqualTo(state.horizontalVelocity));
        Assert.That(decoded.position, Is.EqualTo(state.position));
        bytes[44] ^= 1; Assert.That(Drive424InputProtocol.Decode(bytes, Ticket, Key, out _), Is.False);
        state.horizontalVelocity = new Vector2(float.NaN, 0);
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
        state.horizontalVelocity = new Vector2(120, 120);
        Assert.Throws<ArgumentException>(() => Drive424InputProtocol.Encode(state, Ticket, Key));
    }
    static Drive424EchoAdmission VelocityAdmission(UdpClient relay) => new Drive424EchoAdmission {
        host = "127.0.0.1", port = ((IPEndPoint)relay.Client.LocalEndPoint).Port,
        expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
        ticket = Convert.ToBase64String(Ticket), key = Convert.ToBase64String(Key)
    };
    [Test]
    public void NegotiatedVelocityMustMatchTheOriginalAuthenticatedSampleExactly()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                Assert.That(client.Start(), Is.True);
                var state = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(30, -4) };
                client.Step(state, false); IPEndPoint peer = null; var request = relay.Receive(ref peer);
                Assert.That(request[3], Is.EqualTo(51)); state.hasHorizontalVelocity = true;
                state.sequence = BitConverter.ToUInt32(request, 7); state.sentAt = BitConverter.ToDouble(request, 11);
                var altered = state; altered.horizontalVelocity.x += 1;
                var reply = Drive424InputProtocol.Encode(altered, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                Thread.Sleep(10); client.Step(state, true); Assert.That(client.HasSnapshot, Is.False);
                reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.Latest.hasHorizontalVelocity, Is.True);
                Assert.That(client.Latest.horizontalVelocity, Is.EqualTo(state.horizontalVelocity));
            }
        }
    }
    [Test]
    public void OldServerFallbackStopsAfterFourVelocityProbesAndKeepsNormalCadence()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                Assert.That(client.Start(), Is.True); IPEndPoint peer = null;
                var state = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(20, 1) };
                for (int i = 0; i < 4; i++) {
                    if (i > 0) Thread.Sleep(55);
                    client.Step(state, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(51));
                }
                client.Step(state, false); Assert.That(relay.Available, Is.Zero);
                Thread.Sleep(120); client.Step(state, false); var legacy = relay.Receive(ref peer);
                Assert.That(legacy[3], Is.EqualTo(50));
                state.sequence = BitConverter.ToUInt32(legacy, 7); state.sentAt = BitConverter.ToDouble(legacy, 11);
                var reply = Drive424InputProtocol.Encode(state, Ticket, Key, 1); relay.Send(reply, reply.Length, peer);
                double until = Drive424InputClient.Now + 1;
                while (!client.HasSnapshot && Drive424InputClient.Now < until) { Thread.Sleep(1); client.Step(state, true); }
                Assert.That(client.HasSnapshot, Is.True); Assert.That(client.Latest.hasHorizontalVelocity, Is.False);
                Thread.Sleep(55); client.Step(state, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(50));
            }
        }
    }

    [Test]
    public void ProbeDeadlineExpiresAfterAStalledFrameAndInvalidVelocityStopsCleanly()
    {
        using (var relay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))) {
            relay.Client.ReceiveTimeout = 1000; IPEndPoint peer = null;
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                client.Start(); client.Step(default, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(51));
                Thread.Sleep(270); client.Step(default, false); Assert.That(relay.Receive(ref peer)[3], Is.EqualTo(50));
            }
            while (relay.Available > 0) relay.Receive(ref peer);
            using (var client = new Drive424InputClient(VelocityAdmission(relay))) {
                client.Start(); var bad = new Drive424InputProtocol.State { horizontalVelocity = new Vector2(float.NaN, 0) };
                Assert.DoesNotThrow(() => client.Step(bad, false));
                Assert.That(client.Running, Is.False); Assert.That(client.HasSnapshot, Is.False);
                Assert.That(relay.Available, Is.Zero);
            }
        }
    }

}
public sealed class Drive424CloneSteeringTests
{
    [UnitySetUp]
    public IEnumerator EnterPlayMode() { yield return new EnterPlayMode(); }
    [UnityTearDown]
    public IEnumerator ExitPlayMode() { if (Application.isPlaying) yield return new ExitPlayMode(); }

    [UnityTest]
    public IEnumerator SteeringWheelFollowsCloneSteeringInBothDirectionsWithoutChangingCarOne()
    {
        var staging = new GameObject("Inactive steering source"); staging.SetActive(false);
        Drive424PhysicsClone clone = null;
        try {
            var source = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform);
            var original = source.GetComponentInChildren<VPVisualEffects>(true);
            Quaternion sourceRotation = original.steeringWheel.localRotation;
            var originalKey = original.headLightsToggleKey;
            clone = new Drive424PhysicsClone(source.GetComponent<Perrinn424CarController>(), null);
            clone.Root.transform.SetParent(null, true);
            yield return null;
            var visuals = clone.Root.GetComponentInChildren<VPVisualEffects>(true);
            Quaternion neutral = visuals.steeringWheel.localRotation;
            foreach (int steer in new[] { 2500, -5000, 0 }) {
                clone.Car.data.Set(Channel.Vehicle, VehicleData.AidedSteer, steer);
                // Fill both interpolation endpoints, independent of render/physics timing.
                visuals.FixedUpdateVehicle(); visuals.FixedUpdateVehicle(); visuals.UpdateVehicle();
                var expected = neutral * Quaternion.AngleAxis(-clone.Car.steering.steeringWheelRange * .5f * steer / 10000f,
                    EdyCommonTools.MathUtility.Vector(visuals.localRotationAxis));
                Assert.That(Quaternion.Angle(visuals.steeringWheel.localRotation, expected), Is.LessThan(.01f));
                Assert.That(Quaternion.Angle(original.steeringWheel.localRotation, sourceRotation), Is.LessThan(.001f));
                Assert.That(original.headLightsToggleKey, Is.EqualTo(originalKey));
            }
        } finally { clone?.Dispose(); UnityEngine.Object.DestroyImmediate(staging); }
    }

}
#endif
