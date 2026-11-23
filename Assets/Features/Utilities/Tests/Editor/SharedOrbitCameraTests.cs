using NUnit.Framework;
using Cinemachine;
using Perrinn424.CameraSystem;
using Perrinn424;
using UnityEngine;
using VehiclePhysics;
using Object = UnityEngine.Object;

public sealed class SharedOrbitCameraTests
{
    static SharedOrbitState Create()
    {
        var state = new SharedOrbitState();
        state.Initialize(8f, 1.6f, 0.5f, 50f);
        state.FollowCar(0f, Quaternion.identity, Vector3.up);
        return state;
    }

    [Test]
    public void InitialViewHasOneExplicitPivotAndExpectedFollowProportions()
    {
        var state = Create();
        var pose = state.DesiredPose(Vector3.zero);
        Assert.That(Vector3.Distance(pose.position, new Vector3(0f, 1.28f, -6.4f)), Is.LessThan(0.001f));
        var aim = pose.position + pose.rotation * Vector3.forward * state.Distance;
        Assert.That(Vector3.Distance(aim, Vector3.up * 0.512f), Is.LessThan(0.001f));
    }

    [Test]
    public void MissingTelemetryStillFollowsCarPitchRollAndYaw()
    {
        var state = Create();
        state.Rotate(new Vector2(20f, 5f), -85f, 85f);
        state.PanBy(new Vector3(0.2f, 0.3f, 0.4f), Vector3.one * 5f);
        var first = state.DesiredPose(Vector3.zero);
        var pivot = new Vector3(10f, 4f, 20f);
        var car = Quaternion.Euler(25f, 70f, -15f);
        state.FollowCar(0f, car, Vector3.zero);
        var moved = state.DesiredPose(pivot);
        Assert.That(Vector3.Distance(moved.position, pivot + car * first.position), Is.LessThan(0.001f));
        Assert.That(Quaternion.Angle(moved.rotation, car * first.rotation), Is.LessThan(0.01f));
    }

    [Test]
    public void MeasuredCorrectionShowsSuspensionPitchRollAndSlipInsteadOfWorldAngles()
    {
        var state = Create();
        state.Rotate(new Vector2(0f, -state.Pitch), -85f, 85f);
        var road = Quaternion.Euler(-8f, 30f, 12f);
        var relativeBody = Quaternion.Euler(2f, 10f, 3f);
        var car = road * relativeBody;
        var localUp = Quaternion.Inverse(car) * (road * Vector3.up);
        state.FollowCar(-10f, car, localUp);
        var first = state.DesiredPose(Vector3.zero);
        Assert.That(Quaternion.Angle(first.rotation, road), Is.LessThan(0.01f));
        Assert.That(Quaternion.Angle(Quaternion.Inverse(first.rotation) * car, relativeBody), Is.LessThan(0.01f));
        // A change of grade/bank must rotate the entire camera pose with the
        // car, even BEFORE the next physics sample or when ground is missing.
        var change = Quaternion.Euler(15f, 40f, -20f);
        var pivot = new Vector3(10f, 4f, 20f);
        state.FollowCar(-10f, change * car, Vector3.zero);
        var moved = state.DesiredPose(pivot);
        Assert.That(Vector3.Distance(moved.position, pivot + change * first.position), Is.LessThan(0.001f));
        Assert.That(Quaternion.Angle(moved.rotation, change * first.rotation), Is.LessThan(0.01f));
        Assert.That(Quaternion.Angle(Quaternion.Inverse(moved.rotation) * (change * car), relativeBody), Is.LessThan(0.01f));
    }

    [TestCase(5f, 0f)]
    [TestCase(0f, -7f)]
    public void SuspensionAngleChangesRemainVisibleOnTheSameRoad(float pitch, float roll)
    {
        var state = Create();
        state.Rotate(new Vector2(0f, -state.Pitch), -85f, 85f);
        var road = Quaternion.Euler(-10f, 30f, 15f);
        var body = road * Quaternion.Euler(pitch, 0f, roll);
        state.FollowCar(0f, body, Quaternion.Inverse(body) * (road * Vector3.up));
        var pose = state.DesiredPose(Vector3.zero);
        Assert.That(Quaternion.Angle(pose.rotation, road), Is.LessThan(0.01f));
        Assert.That(Quaternion.Angle(Quaternion.Inverse(pose.rotation) * body, Quaternion.Euler(pitch, 0f, roll)), Is.LessThan(0.01f));
    }

    [TestCase(0f, 0f, 0f, 0f)]
    [TestCase(-8f, 12f, 2f, 3f)]
    [TestCase(10f, -9f, -2f, -3f)]
    public void ExistingRideHeightAndRollChannelsRecoverRoadPlane(float roadPitch, float roadRoll, float bodyPitch, float bodyRoll)
    {
        var road = Quaternion.Euler(roadPitch, 50f, roadRoll);
        var normal = road * Vector3.up;
        var body = road * Quaternion.Euler(bodyPitch, 10f, bodyRoll);
        var origin = road * Vector3.up * 0.1f;
        var fl = origin + body * new Vector3(-0.4f, 0f, 1.5f);
        var fr = origin + body * new Vector3(0.4f, 0f, 1.5f);
        var rl = origin + body * new Vector3(-0.4f, 0f, -1.5f);
        var rr = origin + body * new Vector3(0.4f, 0f, -1.5f);
        float Height(Vector3 sensor) => Vector3.Dot(sensor, normal) / Vector3.Dot(body * Vector3.up, normal);
        Vector3 Hit(Vector3 sensor) => sensor - body * Vector3.up * Height(sensor);
        int Roll(Vector3 left, Vector3 right)
        {
            var across = Hit(right) - Hit(left);
            float angle = Vector3.Angle(body * Vector3.right, across) * -Mathf.Sign(Vector3.Dot(body * Vector3.up, across));
            return Mathf.RoundToInt(angle * 1000f);
        }
        int front = Mathf.RoundToInt((Height(fl) + Height(fr)) * 500f);
        int rear = Mathf.RoundToInt((Height(rl) + Height(rr)) * 500f);
        Assert.That(RideHeightTrackFrame.TryRelativeUp(Quaternion.Inverse(body) * ((fl + fr) * 0.5f - origin),
            Quaternion.Inverse(body) * ((rl + rr) * 0.5f - origin),
            front, rear, Roll(fl, fr), Roll(rl, rr), 0.2f, out var recovered), Is.True);
        Assert.That(Vector3.Angle(body * recovered, normal), Is.LessThan(0.1f));
    }

    [Test]
    public void UnavailableOrDegenerateGroundChannelsDoNotCreateAFakeTrackPlane()
    {
        Assert.That(RideHeightTrackFrame.TryRelativeUp(Vector3.forward, Vector3.back,
            200, 200, 0, 0, 0.2f, out _), Is.False);
        Assert.That(RideHeightTrackFrame.TryRelativeUp(Vector3.zero, Vector3.zero,
            100, 100, 0, 0, 0.2f, out _), Is.False);
    }

    [TestCase(-10f)]
    [TestCase(15f)]
    [TestCase(0f)]
    public void AeroYawIsAppliedWithItsOriginalSignAndZero(float yaw)
    {
        var state = Create();
        var car = Quaternion.Euler(10f, 80f, 15f);
        state.FollowCar(yaw, car, Vector3.zero);
        Assert.That(Quaternion.Angle(state.Heading, car * Quaternion.Euler(0f, yaw, 0f)), Is.LessThan(0.01f));
    }

    [Test]
    public void AdapterResolvesParentCarBeforeTargetAwake()
    {
        var host = new GameObject("Inactive car"); host.SetActive(false);
        try
        {
            var car = host.AddComponent<Perrinn424CarController>();
            var child = new GameObject("Target config"); child.transform.SetParent(host.transform);
            var target = child.AddComponent<VPCameraTarget>();
            var aero = child.AddComponent<Perrinn424Aerodynamics>();
            Assert.That(target.vehicle, Is.Null, "Awake has not run on the inactive target");
            var mode = new SharedOrbitCameraMode(new CameraAttachTo(), new CameraOrbit(), null);
            mode.SetTargetConfig(target);
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            Assert.That(typeof(SharedOrbitCameraMode).GetField("trackSource", flags).GetValue(mode), Is.SameAs(car));
            Assert.That(typeof(SharedOrbitCameraMode).GetField("aero", flags).GetValue(mode), Is.SameAs(aero));
        }
        finally { Object.DestroyImmediate(host); }
    }

    [Test]
    public void InputsAreImmediateProportionalAndBounded()
    {
        var state = Create(); float original = state.Distance;
        state.Zoom(1f, 0.06f, 0.5f, 50f);
        Assert.That(state.Distance, Is.LessThan(original));
        var pose = state.DesiredPose(Vector3.zero);
        var focus = Vector3.up * 0.512f;
        Assert.That(Vector3.Distance(pose.position, focus), Is.EqualTo(state.Distance).Within(0.001f));
        state.Zoom(-1f, 0.06f, 0.5f, 50f);
        Assert.That(state.Distance, Is.EqualTo(original).Within(0.0001f));
        state.Rotate(new Vector2(1000f, 1000f), -85f, 85f);
        Assert.That(state.Pitch, Is.EqualTo(85f));
        Assert.That(state.Yaw, Is.InRange(-180f, 180f));
        state.PanBy(Vector3.one * 100f, new Vector3(5f, 2f, 7f));
        Assert.That(state.Pan, Is.EqualTo(new Vector3(5f, 2f, 7f)));
        state.Zoom(20f, 0.5f, 0.5f, 50f);
        Assert.That(state.Distance, Is.EqualTo(0.5f));
        state.Zoom(-20f, 0.5f, 0.5f, 50f);
        Assert.That(state.Distance, Is.EqualTo(50f));
    }

    [Test]
    public void PanUsesScreenPlaneAndScalesWithViewingDistanceAndViewport()
    {
        var pixels = new Vector2(100f, -40f);
        var rotation = Quaternion.Euler(20f, 35f, 0f);
        var near = SharedOrbitState.PanDisplacement(pixels, rotation, 5f, 45f, 1000);
        var far = SharedOrbitState.PanDisplacement(pixels, rotation, 10f, 45f, 1000);
        var large = SharedOrbitState.PanDisplacement(pixels * 2f, rotation, 5f, 45f, 2000);
        Assert.That(Vector3.Distance(far, near * 2f), Is.LessThan(0.0001f));
        Assert.That(Vector3.Distance(large, near), Is.LessThan(0.0001f));
        Assert.That((Quaternion.Inverse(rotation) * near).z, Is.EqualTo(0f).Within(0.0001f));
    }

    [Test]
    public void UserZoomRotateAndPanAreImmediateEvenWithLaggingReferenceAndPausedTime()
    {
        var state = Create();
        var filter = new SharedOrbitPoseFilter();
        filter.Apply(new Pose(Vector3.zero, Quaternion.identity), 0f, Vector3.up);
        var desiredReference = new Pose(Vector3.up * 6f, Quaternion.AngleAxis(30f, Vector3.right));
        var reference = filter.Apply(desiredReference, 0.05f, Vector3.up);
        Assert.That(reference.position.y, Is.LessThan(desiredReference.position.y));
        Assert.That(Quaternion.Angle(reference.rotation, desiredReference.rotation), Is.GreaterThan(1f));
        var before = state.DesiredPose(reference);
        float oldDistance = state.Distance;
        state.Zoom(1f, 0.06f, 0.5f, 50f);
        var zoomed = state.DesiredPose(reference);
        Assert.That(Vector3.Distance(zoomed.position - before.position,
            before.rotation * Vector3.forward * (oldDistance - state.Distance)), Is.LessThan(0.0001f));
        state.Rotate(new Vector2(25f, 10f), -85f, 85f);
        var rotated = state.DesiredPose(reference);
        Assert.That(Quaternion.Angle(rotated.rotation,
            reference.rotation * Quaternion.Euler(state.Pitch, state.Yaw, 0f)), Is.LessThan(0.01f));
        var pan = new Vector3(0.2f, 0.4f, 0.1f);
        state.PanBy(pan, Vector3.one * 5f);
        // No simulation time passes: user pan still reaches its full offset.
        var pausedReference = filter.Apply(desiredReference, 0f, Vector3.up);
        var panned = state.DesiredPose(pausedReference);
        Assert.That(Vector3.Distance(panned.position - rotated.position, reference.rotation * pan), Is.LessThan(0.0001f));
        Assert.That(Quaternion.Angle(panned.rotation, rotated.rotation), Is.LessThan(0.01f));
    }

    [Test]
    public void PoseFilterUses150MillisecondsForVerticalPositionPitchAndRoll()
    {
        var filter = new SharedOrbitPoseFilter();
        var first = new Pose(Vector3.zero, Quaternion.identity);
        var target = new Pose(new Vector3(3f, 6f, 9f), Quaternion.AngleAxis(30f, Vector3.right));
        filter.Apply(first, 0f, Vector3.up);
        var actual = filter.Apply(target, 0.1f, Vector3.up);
        float blend = 1f - Mathf.Exp(-0.1f / 0.15f);
        Assert.That(Vector3.Distance(actual.position, new Vector3(3f, 6f * blend, 9f)), Is.LessThan(0.0001f));
        Assert.That(Quaternion.Angle(actual.rotation, Quaternion.Slerp(first.rotation, target.rotation, blend)), Is.LessThan(0.01f));
        var paused = filter.Apply(target, 0f, Vector3.up);
        Assert.That(Vector3.Distance(paused.position, actual.position), Is.LessThan(0.0001f));
        filter.Reset();
        var reset = filter.Apply(target, 0f, Vector3.up);
        Assert.That(Vector3.Distance(reset.position, target.position), Is.LessThan(0.0001f));
        Assert.That(Quaternion.Angle(reset.rotation, target.rotation), Is.LessThan(0.01f));
    }

    [Test]
    public void PoseFilterResponseDoesNotDependOnFrameRate()
    {
        var single = new SharedOrbitPoseFilter();
        var split = new SharedOrbitPoseFilter();
        var first = new Pose(Vector3.zero, Quaternion.identity);
        var target = new Pose(Vector3.one * 10f, Quaternion.Euler(20f, 90f, -15f));
        single.Apply(first, 0f, Vector3.up); split.Apply(first, 0f, Vector3.up);
        var expected = single.Apply(target, 0.1f, Vector3.up);
        Pose actual = first;
        for (int i = 0; i < 10; i++) actual = split.Apply(target, 0.01f, Vector3.up);
        Assert.That(Vector3.Distance(actual.position, expected.position), Is.LessThan(0.0001f));
        Assert.That(Quaternion.Angle(actual.rotation, expected.rotation), Is.LessThan(0.01f));
    }

    [TestCase(0.25f)]
    [TestCase(0.5f)]
    [TestCase(2f)]
    public void EqualSimulationTimePreservesFilterResponseAtDifferentPlaybackSpeeds(float timeScale)
    {
        var normal = new SharedOrbitPoseFilter();
        var adjusted = new SharedOrbitPoseFilter();
        var start = new Pose(Vector3.zero, Quaternion.identity);
        var target = new Pose(new Vector3(3f, 6f, 9f), Quaternion.AngleAxis(30f, Vector3.right));
        normal.Apply(start, 0f, Vector3.up);
        adjusted.Apply(start, 0f, Vector3.up);
        var expected = normal.Apply(target, 0.15f, Vector3.up);
        Pose actual = start;
        int frames = Mathf.RoundToInt(60f / timeScale);
        for (int i = 0; i < frames; i++)
            actual = adjusted.Apply(target, (0.15f / 60f) * timeScale, Vector3.up);
        Assert.That(Vector3.Distance(actual.position, expected.position), Is.LessThan(0.0001f));
        Assert.That(Quaternion.Angle(actual.rotation, expected.rotation), Is.LessThan(0.01f));
    }

    [Test]
    public void PositionFilterOnlyRetainsTrackVerticalLagOnGradesAndTurns()
    {
        var filter = new SharedOrbitPoseFilter();
        var car = Quaternion.Euler(-12f, 65f, 8f);
        var right = car * Vector3.right;
        var up = car * Vector3.up;
        var forward = car * Vector3.forward;
        filter.Apply(new Pose(Vector3.zero, Quaternion.identity), 0f, up);
        var target = new Pose(right * 3f + up * 6f + forward * 9f, Quaternion.AngleAxis(25f, right));
        var actual = filter.Apply(target, 0.1f, up);
        float blend = 1f - Mathf.Exp(-0.1f / 0.15f);
        Assert.That(Vector3.Dot(actual.position, forward), Is.EqualTo(9f).Within(0.0001f));
        Assert.That(Vector3.Dot(actual.position, right), Is.EqualTo(3f).Within(0.0001f));
        Assert.That(Vector3.Dot(actual.position, up), Is.EqualTo(6f * blend).Within(0.0001f));
        Assert.That(Quaternion.Angle(actual.rotation, Quaternion.Slerp(Quaternion.identity, target.rotation, blend)), Is.LessThan(0.01f));
        // A change of track plane must discard lag outside its new vertical.
        var turned = filter.Apply(target, 0.01f, forward);
        Assert.That(Vector3.ProjectOnPlane(target.position - turned.position, forward).magnitude, Is.LessThan(0.0001f));
    }

    [TestCase(0f, 0f)]
    [TestCase(-12f, 15f)]
    public void YawFollowsImmediatelyAroundTrackUpWhileTiltRemainsFiltered(float grade, float bank)
    {
        var filter = new SharedOrbitPoseFilter();
        var road = Quaternion.Euler(grade, 40f, bank);
        var up = road * Vector3.up;
        filter.Apply(new Pose(Vector3.zero, road), 0f, up);
        var yawOnly = new Pose(Vector3.zero, Quaternion.AngleAxis(70f, up) * road);
        var actual = filter.Apply(yawOnly, 0.01f, up);
        Assert.That(Quaternion.Angle(actual.rotation, yawOnly.rotation), Is.LessThan(0.01f));
        var tilted = new Pose(Vector3.zero, Quaternion.AngleAxis(20f, yawOnly.rotation * Vector3.right) * yawOnly.rotation);
        actual = filter.Apply(tilted, 0.1f, up);
        Assert.That(Quaternion.Angle(actual.rotation, tilted.rotation), Is.EqualTo(20f * Mathf.Exp(-0.1f / 0.15f)).Within(0.01f));
        var error = actual.rotation * Quaternion.Inverse(tilted.rotation);
        Assert.That(Vector3.Dot(new Vector3(error.x, error.y, error.z), up), Is.EqualTo(0f).Within(0.0001f));
    }

    [Test]
    public void ControllerInstallsOneAdapterAndRestoresOriginalModes()
    {
        var system = new GameObject("Inactive shared rig"); system.SetActive(false);
        var host = new GameObject("Inactive shared controls"); host.SetActive(false);
        CameraController controller = null;
        try
        {
            var rig = system.AddComponent<VPCameraController>(); system.AddComponent<CinemachineBrain>();
            controller = host.AddComponent<CameraController>();
            controller.tvCameraSystem = system.transform; controller.mainCamera = system.AddComponent<Camera>();
            var original = rig.driver; var orbit = rig.orbit; var follow = rig.smoothFollow;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(CameraController).GetMethod("OnEnable", flags).Invoke(controller, null);
            Assert.That(rig.driver, Is.TypeOf<SharedOrbitCameraMode>());
            var installed = rig.driver;
            typeof(CameraController).GetMethod("InstallOrbitControls", flags).Invoke(controller, null);
            Assert.That(rig.driver, Is.SameAs(installed));
            Assert.That(rig.orbit, Is.SameAs(orbit)); Assert.That(rig.smoothFollow, Is.SameAs(follow));
            typeof(CameraController).GetMethod("OnDisable", flags).Invoke(controller, null);
            Assert.That(rig.driver, Is.SameAs(original));
        }
        finally
        {
            if (controller) typeof(CameraController).GetMethod("OnDisable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(controller, null);
            Object.DestroyImmediate(host); Object.DestroyImmediate(system);
        }
    }
}
