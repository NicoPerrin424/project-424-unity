using System.Collections.Generic;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEngine;

public sealed class DroneCameraTests
{
    readonly DroneCameraSettings settings = new DroneCameraSettings();

    [Test]
    public void StartsCloseWithLevelHorizonAndIgnoresBodyRoll()
    {
        var state = new DroneCameraState(12345);
        var pose = state.Update(Vector3.zero, Quaternion.Euler(0f, 0f, 80f) * Vector3.forward, 0f, settings);
        Assert.That(Vector3.Distance(pose.position, settings.closeOffset), Is.LessThan(.001f));
        Assert.That(Vector3.Dot(pose.rotation * Vector3.right, Vector3.up), Is.EqualTo(0f).Within(.001f));
        AssertInFrame(pose, Vector3.zero, settings.fieldOfView);
        AssertSkyVisible(pose, settings.fieldOfView);
    }

    [Test]
    public void NextShotsVaryWithoutRepeatingTheOldTimeline()
    {
        var first = new DroneCameraState(11); var second = new DroneCameraState(29);
        first.Update(Vector3.zero, Vector3.forward, 0f, settings);
        second.Update(Vector3.zero, Vector3.forward, 0f, settings);
        float difference = 0f, repeated = 0f; var window = new Vector3[84];
        for (int i = 1; i <= 168 * 60; i++)
        {
            var a = first.Update(Vector3.zero, Vector3.forward, 1f / 60f, settings);
            var b = second.Update(Vector3.zero, Vector3.forward, 1f / 60f, settings);
            difference += Vector3.Distance(a.position, b.position);
            if (i % 60 == 0) {
                int secondIndex = i / 60 - 1;
                if (secondIndex < 84) window[secondIndex] = a.position;
                else repeated += Vector3.Distance(a.position, window[secondIndex - 84]);
            }
        }
        Assert.That(difference / (168 * 60), Is.GreaterThan(2f));
        Assert.That(repeated / 84f, Is.GreaterThan(2f), "The former 84-second route must not repeat");
    }

    [Test]
    public void FastStraightsHaveMoreRoomAndKeepTheCarInFrame()
    {
        var slow = new DroneCameraState(12345); var fast = new DroneCameraState(12345);
        slow.Update(Vector3.zero, Vector3.forward, 0f, settings);
        fast.Update(Vector3.zero, Vector3.forward, 0f, settings);
        Pose slowPose = default, fastPose = default;
        var target = Vector3.zero;
        float slowRange = 0f, fastRange = 0f;
        for (int i = 1; i <= 600; i++)
        {
            target = Vector3.forward * (85f * i / 60f);
            slowPose = slow.Update(Vector3.forward * (10f * i / 60f), Vector3.forward, 1f / 60f, settings);
            fastPose = fast.Update(target, Vector3.forward, 1f / 60f, settings);
            slowRange += Vector3.ProjectOnPlane(slowPose.position - Vector3.forward * (10f * i / 60f), Vector3.up).magnitude;
            fastRange += Vector3.ProjectOnPlane(fastPose.position - target, Vector3.up).magnitude;
            AssertInFrame(fastPose, target, settings.fieldOfView);
        }
        Assert.That(fastRange, Is.GreaterThan(slowRange));
        Assert.That(Vector3.Distance(fastPose.position, target), Is.LessThanOrEqualTo(16f));
    }

    [Test]
    public void TightCornersBrakingAndSpinsRetainStableFlightWithUnrestrictedAim()
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var position = Vector3.zero;
        for (int i = 1; i <= 1800; i++)
        {
            float time = i / 60f;
            float speed = time < 8f ? 70f : time < 15f ? 15f : time < 20f ? 0f : 30f;
            var direction = Quaternion.Euler(0f, time * 20f, 0f) * Vector3.forward;
            position += direction * (speed / 60f);
            var pose = state.Update(position, -direction, 1f / 60f, settings);
            AssertSkyVisible(pose, settings.fieldOfView);
            Assert.That(Vector3.Distance(pose.position, position), Is.LessThanOrEqualTo(16f));
            Assert.That(pose.position.y, Is.GreaterThanOrEqualTo(position.y + .8f));
            Assert.That(Vector3.Dot(pose.rotation * Vector3.right, Vector3.up), Is.EqualTo(0f).Within(.001f));
        }
    }

    [Test]
    public void PauseFreezesTheShotAndSeeksOrResetStartAtTheNewCar()
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var pose = state.Update(Vector3.forward, Vector3.forward, .1f, settings);
        var paused = state.Update(Vector3.forward, Vector3.back, 0f, settings);
        Assert.That(paused.position, Is.EqualTo(pose.position));
        Assert.That(Quaternion.Angle(paused.rotation, pose.rotation), Is.LessThan(.001f));
        var target = new Vector3(1000f, 80f, 2000f);
        var seek = state.Update(target, Vector3.right, 0f, settings);
        var expected = target + Quaternion.LookRotation(Vector3.right) * settings.closeOffset;
        Assert.That(Vector3.Distance(seek.position, expected), Is.LessThan(.001f));
        state.Reset();
        var reset = state.Update(Vector3.zero, Vector3.forward, .1f, settings);
        Assert.That(Vector3.Distance(reset.position, settings.closeOffset), Is.LessThan(.001f));
        var teleport = state.Update(target, Vector3.right, .016f, settings);
        Assert.That(Vector3.Distance(teleport.position, expected), Is.LessThan(.001f));
    }

    [Test]
    public void MotionIsConsistentAcrossFrameRates()
    {
        var a = Simulate(30); var b = Simulate(120);
        Assert.That(Vector3.Distance(a.position, b.position), Is.LessThan(1f));
        Assert.That(Vector3.Distance(a.rotation * Vector3.forward, b.rotation * Vector3.forward) * Mathf.Rad2Deg, Is.LessThan(2f));
    }

    [Test]
    public void BriefFrameStallDoesNotRestartTheCurrentShot()
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        Pose before = default;
        for (int i = 0; i < 14 * 60; i++)
            before = state.Update(Vector3.zero, Vector3.forward, 1f / 60f, settings);
        var after = state.Update(Vector3.zero, Vector3.forward, .6f, settings);
        Assert.That(Mathf.Abs(after.position.magnitude - before.position.magnitude), Is.LessThan(3f),
            "A frame stall must preserve the shot rather than cut back to close");
    }

    Pose Simulate(int rate)
    {
        var state = new DroneCameraState(12345);
        var pose = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        for (int i = 1; i <= 10 * rate; i++)
            pose = state.Update(Vector3.forward * (40f * i / rate), Vector3.forward, 1f / rate, settings);
        return pose;
    }

    [TestCase(30)] [TestCase(60)] [TestCase(120)]
    public void ObstructionEntryAndReleaseNeverStepBetweenDistances(int rate)
    {
        var state = new DroneCameraState(12345);
        var desired = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        float fullDistance = Vector3.Distance(desired.position, origin);
        var previous = state.ApplyClearance(desired, origin, fullDistance, 0f);
        for (int i = 0; i < rate * 12; i++)
        {
            float available = i < rate * 4 ? 5f : fullDistance;
            var pose = state.ApplyClearance(desired, origin, available, 1f / rate);
            Assert.That(Vector3.Distance(pose.position, previous.position), Is.LessThanOrEqualTo(12.1f / rate),
                "Obstruction changes must pass through the final distance filter");
            Assert.That(Quaternion.Angle(pose.rotation, previous.rotation), Is.LessThan(5f));
            AssertInFrame(pose, Vector3.zero, settings.fieldOfView);
            if (i == rate * 4 - 1)
                Assert.That(Vector3.Distance(pose.position, origin), Is.EqualTo(5f).Within(.1f));
            previous = pose;
        }
        Assert.That(Vector3.Distance(previous.position, desired.position), Is.LessThan(.1f));
    }

    [Test]
    public void BriefGapsBetweenObstructionsDoNotPumpTheCameraOutward()
    {
        var state = new DroneCameraState(12345);
        var desired = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        float fullDistance = Vector3.Distance(desired.position, origin);
        var previous = state.ApplyClearance(desired, origin, 5f, 0f);
        for (int i = 0; i < 180; i++)
        {
            // Alternating fence posts/foliage with gaps shorter than the hold.
            var pose = state.ApplyClearance(desired, origin, i % 18 == 0 ? 5f : fullDistance, 1f / 60f);
            Assert.That(Vector3.Distance(pose.position, previous.position), Is.LessThan(.001f));
            previous = pose;
        }
        var paused = state.ApplyClearance(desired, origin, fullDistance, 0f);
        Assert.That(paused.position, Is.EqualTo(previous.position));
        state.Reset();
        desired = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var reset = state.ApplyClearance(desired, origin, fullDistance, 0f);
        Assert.That(Vector3.Distance(reset.position, desired.position), Is.LessThan(.001f));
    }

    [Test]
    public void SmallPausedTargetAdjustmentsPreserveTheFraming()
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        Pose wide = default;
        for (int i = 0; i < 14 * 60; i++)
            wide = state.Update(Vector3.zero, Vector3.forward, 1f / 60f, settings);
        var shift = new Vector3(.01f, .001f, .01f);
        var adjusted = state.Update(shift, Vector3.forward, 0f, settings);
        Assert.That(Vector3.Distance(adjusted.position - shift, wide.position), Is.LessThan(.001f));
        Assert.That(Quaternion.Angle(adjusted.rotation, wide.rotation), Is.LessThan(.001f));
    }

    static void AssertInFrame(Pose pose, Vector3 target, float fieldOfView, string context = "")
    {
        var local = Quaternion.Inverse(pose.rotation) * (target - pose.position);
        Assert.That(local.z, Is.GreaterThan(0f));
        float halfHeight = local.z * Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad);
        Assert.That(Mathf.Abs(local.y), Is.LessThan(halfHeight * .85f), $"{context} Vertical: offset {pose.position-target}, local {local}, rotation {pose.rotation.eulerAngles}");
        Assert.That(Mathf.Abs(local.x), Is.LessThan(halfHeight * (16f / 9f) * .85f), $"{context} Horizontal: offset {pose.position-target}, local {local}, rotation {pose.rotation.eulerAngles}");
    }

    [TestCase(0f, 11)] [TestCase(45f, 12345)] [TestCase(85f, 29)]
    public void DroneAlwaysStaysBehindAndUsuallyNearTheCentreLine(float speed, int seed)
    {
        var state = new DroneCameraState(seed);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        int centred = 0, left = 0, right = 0;
        const int frames = 1260 * 30;
        float lowest = float.PositiveInfinity, highest = 0f;
        for (int i = 1; i <= frames; i++) {
            var target = Vector3.forward * (speed * i / 30f);
            var pose = state.Update(target, Vector3.forward, 1f / 30f, settings);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, i % 900 < 90 ? 5f : Vector3.Distance(pose.position, origin), 1f / 30f);
            var offset = pose.position - target;
            Assert.That(offset.z, Is.LessThan(-4f), "Never visit the front or pass alongside");
            Assert.That(Mathf.Abs(offset.x), Is.LessThanOrEqualTo(2.51f));
            Assert.That(offset.y, Is.InRange(1.79f, 3.51f));
            lowest = Mathf.Min(lowest, offset.y); highest = Mathf.Max(highest, offset.y);
            if (Mathf.Abs(offset.x) < .4f) centred++;
            if (offset.x < -.03f) left++;
            if (offset.x > .03f) right++;
            AssertInFrame(pose, target, settings.fieldOfView);
            AssertSkyVisible(pose, settings.fieldOfView);
        }
        TestContext.WriteLine($"Speed {speed}: centred {(float)centred/frames:P1}, height {lowest:F2}–{highest:F2} m");
        Assert.That((float)centred / frames, Is.GreaterThan(.8f));
        Assert.That(left, Is.GreaterThan(frames * .1f));
        Assert.That(right, Is.GreaterThan(frames * .1f));
        Assert.That(highest, Is.GreaterThan(3.1f), "Keep the existing high views");
    }

    [TestCase(25f)] [TestCase(42f)] [TestCase(65f)]
    public void CloseAndObstructedShotsKeepSkyInTheFrameWithLegacyHighOffsets(float lens)
    {
        // Existing scenes/Inspector values must also lose their top-down shots.
        var authored = new DroneCameraSettings { closeOffset = new Vector3(9f, 7f, -13f),
            wideOffset = new Vector3(27f, 25f, -39f), fieldOfView = lens };
        var state = new DroneCameraState(12345);
        var previous = state.Update(Vector3.zero, Vector3.forward, 0f, authored);
        var origin = Vector3.up * 2f;
        state.ApplyClearance(previous, origin, Vector3.Distance(previous.position, origin), 0f);
        for (int i = 1; i <= 84 * 60; i++)
        {
            var pose = state.Update(Vector3.zero, Vector3.forward, 1f / 60f, authored);
            float available = i % 600 < 300 ? 5f : Vector3.Distance(pose.position, origin);
            pose = state.ApplyClearance(pose, origin, available, 1f / 60f);
            AssertSkyVisible(pose, lens);
            Assert.That(pose.position.y, Is.InRange(2.19f, 4.01f));
            if (i % 600 >= 180 && i % 600 < 300)
                Assert.That(pose.position.y, Is.LessThanOrEqualTo(2.21f),
                    "A settled obstruction-limited shot must return to the raised height floor");
            Assert.That(Vector3.Distance(pose.position, previous.position), Is.LessThan(.4f));
            previous = pose;
        }
    }

    [Test]
    public void RaisedCloseDefaultsKeepTrackContextThroughCornersAndBraking()
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var position = Vector3.zero;
        for (int i = 1; i <= 100 * 60; i++)
        {
            float time = i / 60f;
            float speed = Mathf.Lerp(10f, 85f, .5f + .5f * Mathf.Sin(time * .2f));
            var direction = Quaternion.Euler(0f, time * 12f, 0f) * Vector3.forward;
            position += direction * (speed / 60f);
            var pose = state.Update(position, direction, 1f / 60f, settings);
            var origin = position + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 60f);
            AssertInFrame(pose, position, settings.fieldOfView, $"At {time:F3}s");
            AssertSkyVisible(pose, settings.fieldOfView);
        }
    }

    static void AssertSkyVisible(Pose pose, float fieldOfView)
    {
        var horizontal = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up).normalized;
        var horizon = Quaternion.Inverse(pose.rotation) * horizontal;
        float viewportY = .5f + .5f * horizon.y / (horizon.z * Mathf.Tan(fieldOfView * .5f * Mathf.Deg2Rad));
        Assert.That(viewportY, Is.LessThanOrEqualTo(.826f), "Keep a visible strip above the geometric horizon");
    }

    [Test]
    public void FarFramingKeepsItsHeightAndCloseFramingUsesTheRaisedFloor()
    {
        var close = SettledPose(new Vector3(1.25f, 1.2f, -5f));
        var far = SettledPose(new Vector3(3.5f, 1.2f, -14f));
        Assert.That(close.position.y, Is.InRange(1.79f, 1.9f));
        Assert.That(far.position.y, Is.InRange(3.3f, 3.7f));
        Assert.That(far.position.y - close.position.y, Is.GreaterThan(1.3f));
    }

    Pose SettledPose(Vector3 offset)
    {
        var authored = new DroneCameraSettings { closeOffset = offset,
            wideOffset = new Vector3(offset.x, 4f, offset.z), driftStrength = 0f };
        var state = new DroneCameraState(11);
        var pose = state.Update(Vector3.zero, Vector3.forward, 0f, authored);
        var origin = Vector3.up * 2f;
        for (int i = 0; i < 12 * 60; i++) {
            pose = state.Update(Vector3.zero, Vector3.forward, 1f / 60f, authored);
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 60f);
        }
        return pose;
    }

    [Test]
    public void LowFrequencyWanderAddsSmoothMovementIndependentlyOfShotChoices()
    {
        var still = new DroneCameraState(11); var moving = new DroneCameraState(11);
        var quiet = new DroneCameraSettings { closeOffset = new Vector3(2f, 1.8f, -20f),
            wideOffset = new Vector3(2f, 4f, -20f), driftStrength = 0f };
        var active = new DroneCameraSettings { closeOffset = quiet.closeOffset,
            wideOffset = quiet.wideOffset, driftStrength = 1f };
        still.Update(Vector3.zero, Vector3.forward, 0f, quiet);
        moving.Update(Vector3.zero, Vector3.forward, 0f, active);
        var origin = Vector3.up * 2f; Vector3 previousDifference = default;
        float largest = 0f, largestStep = 0f;
        for (int i = 1; i <= 10 * 60; i++) {
            var a = still.Update(Vector3.zero, Vector3.forward, 1f / 60f, quiet);
            var b = moving.Update(Vector3.zero, Vector3.forward, 1f / 60f, active);
            a = still.ApplyClearance(a, origin, Vector3.Distance(a.position, origin), 1f / 60f);
            b = moving.ApplyClearance(b, origin, Vector3.Distance(b.position, origin), 1f / 60f);
            var difference = b.position - a.position;
            if (i > 4 * 60) {
                largest = Mathf.Max(largest, difference.magnitude);
                largestStep = Mathf.Max(largestStep, Vector3.Distance(difference, previousDifference));
            }
            previousDifference = difference;
        }
        Assert.That(largest, Is.InRange(.08f, 2.3f));
        Assert.That(largestStep, Is.LessThan(.02f), "Low-frequency drift must remain a glide, not frame noise");
    }

    [TestCase(11)] [TestCase(29)]
    public void NarrowerAndLowerFramingAppliesToOlderAuthoredOffsets(int seed)
    {
        var authored = new DroneCameraSettings { closeOffset = new Vector3(9f, 7f, -13f),
            wideOffset = new Vector3(27f, 25f, -39f) };
        var state = new DroneCameraState(seed);
        state.Update(Vector3.zero, Vector3.forward, 0f, authored);
        for (int i = 1; i <= 180 * 30; i++) {
            var target = Vector3.forward * (40f * i / 30f);
            var pose = state.Update(target, Vector3.forward, 1f / 30f, authored);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 30f);
            Assert.That(Mathf.Abs(pose.position.x - target.x), Is.LessThanOrEqualTo(6.01f));
            Assert.That(pose.position.y - target.y, Is.LessThanOrEqualTo(5.01f));
            AssertSkyVisible(pose, authored.fieldOfView);
        }
    }

    [Test]
    public void FinalRenderedPoseRejectsSmallTargetNoiseEvenWhenObstructionLimitsBind()
    {
        var clean = new DroneCameraState(11); var noisy = new DroneCameraState(11);
        clean.Update(Vector3.zero, Vector3.forward, 0f, settings);
        noisy.Update(Vector3.zero, Vector3.forward, 0f, settings);
        Vector3 previousError = default, previousAngularError = default;
        float worstPositionStep = 0f, worstAngularStep = 0f, worstAngle = 0f;
        for (int i = 1; i <= 10 * 60; i++)
        {
            var target = Vector3.forward * (60f * i / 60f);
            float sign = i % 2 == 0 ? 1f : -1f;
            var disturbed = target + new Vector3(.02f, .02f, 0f) * sign;
            var a = clean.Update(target, Vector3.forward, 1f / 60f, settings);
            var b = noisy.Update(disturbed, Vector3.forward, 1f / 60f, settings);
            a = clean.ApplyClearance(a, target + Vector3.up * 2f, 5f, 1f / 60f);
            b = noisy.ApplyClearance(b, disturbed + Vector3.up * 2f, 5f, 1f / 60f);
            var error = b.position - a.position;
            var angularError = b.rotation * Vector3.forward - a.rotation * Vector3.forward;
            if (i > 4 * 60) {
                worstPositionStep = Mathf.Max(worstPositionStep, (error - previousError).magnitude);
                worstAngle = Mathf.Max(worstAngle, angularError.magnitude * Mathf.Rad2Deg);
                worstAngularStep = Mathf.Max(worstAngularStep, (angularError - previousAngularError).magnitude * Mathf.Rad2Deg);
            }
            previousError = error;
            previousAngularError = angularError;
        }
        Assert.That(worstPositionStep, Is.LessThan(.004f), "Do not copy car-reference noise back in after flight smoothing");
        Assert.That(worstAngularStep, Is.LessThan(.01f), "Reject frame-to-frame aiming jitter, separately from a small slow offset");
        Assert.That(worstAngle, Is.LessThan(.15f));
        TestContext.WriteLine($"Final-pose target-noise response: position step {worstPositionStep * 1000f:0.000} mm, angular step {worstAngularStep:0.00000} degrees, slow angular offset {worstAngle:0.00000} degrees");
    }

    [Test]
    public void RearViewsLookAheadWhileTheCarStaysInFrame()
    {
        var state = new DroneCameraState(29);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        int rear = 0, offCentre = 0;
        for (int i = 1; i <= 180 * 30; i++)
        {
            var target = Vector3.forward * (50f * i / 30f);
            var pose = state.Update(target, Vector3.forward, 1f / 30f, settings);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 30f);
            var offset = Vector3.ProjectOnPlane(pose.position - target, Vector3.up).normalized;
            if (offset.z < -.8f) {
                rear++; Assert.That((pose.rotation * Vector3.forward).z, Is.GreaterThan(0f));
            }
            var car = Quaternion.Inverse(pose.rotation) * (target - pose.position).normalized;
            if (Mathf.Abs(car.x) + Mathf.Abs(car.y) > .01f) offCentre++;
            AssertInFrame(pose, target, settings.fieldOfView);
        }
        Assert.That(rear, Is.GreaterThan(1000));
        Assert.That(offCentre, Is.GreaterThan(4000));
    }

    [Test]
    public void HigherSpeedLooksFartherAlongTheTrajectory()
    {
        float slow = LookDistanceAt(5f), fast = LookDistanceAt(85f);
        Assert.That(slow, Is.GreaterThan(3f));
        Assert.That(fast, Is.GreaterThan(slow + 10f));
    }

    float LookDistanceAt(float speed)
    {
        var state = new DroneCameraState(11);
        var authored = new DroneCameraSettings { closeOffset = new Vector3(2f, 2.5f, -20f), wideOffset = new Vector3(3f, 6f, -28f) };
        state.Update(Vector3.zero, Vector3.forward, 0f, authored);
        Pose pose = default; Vector3 target = default;
        for (int i = 1; i <= 10 * 60; i++) {
            target = Vector3.forward * (speed * i / 60f);
            pose = state.Update(target, Vector3.forward, 1f / 60f, authored);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 60f);
        }
        var ray = pose.rotation * Vector3.forward;
        return (pose.position + ray * ((target.y - pose.position.y) / ray.y) - target).z;
    }

    [TestCase(30, false)] [TestCase(60, false)] [TestCase(120, false)]
    [TestCase(30, true)] [TestCase(60, true)] [TestCase(120, true)]
    public void RenderedShotsStayInRangeThroughMotionAndObstructions(int rate, bool legacyOffsets)
    {
        var authored = legacyOffsets ? new DroneCameraSettings {
            closeOffset = new Vector3(9f, 7f, -13f), wideOffset = new Vector3(27f, 25f, -39f)
        } : new DroneCameraSettings();
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, authored);
        var position = Vector3.zero;
        float widest = 0f, normalViewSeconds = 0f, previousRadius = 0f, previousBearing = 0f;
        int heldSamples = 0;
        for (int i = 1; i <= 100 * rate; i++)
        {
            float time = (float)i / rate;
            float speed = 15f + 70f * (.5f + .5f * Mathf.Sin(time * .2f));
            var direction = Quaternion.Euler(0f, time * 12f, 0f) * Vector3.forward;
            position += direction * (speed / rate);
            position.y = 2f * Mathf.Sin(time * .1f);
            var pose = state.Update(position, direction, 1f / rate, authored);
            var origin = position + Vector3.up * 2f;
            // Include near obstructions through repeated rear framing changes.
            float available = i % (rate * 12) < rate * 3 ? 2f : Vector3.Distance(pose.position, origin);
            pose = state.ApplyClearance(pose, origin, available, 1f / rate);
            float distance = Vector3.Distance(pose.position, position);
            Assert.That(distance, Is.InRange(4f, 16f));
            var planar = Vector3.ProjectOnPlane(pose.position - position, Vector3.up);
            Assert.That(Vector3.Dot(planar, direction), Is.LessThan(0f), "Stay behind through bends and obstruction corrections");
            float longitudinal = Mathf.Abs(Vector3.Dot(planar.normalized, direction));
            // Count settled distance and bearing as a held shot.
            float radialSpeed = (planar.magnitude - previousRadius) * rate;
            previousRadius = planar.magnitude;
            float bearing = Mathf.Atan2(Vector3.Dot(planar, Vector3.Cross(Vector3.up, direction)), Vector3.Dot(planar, direction)) * Mathf.Rad2Deg;
            float angularSpeed = Mathf.Abs(Mathf.DeltaAngle(previousBearing, bearing)) * rate;
            previousBearing = bearing;
            normalViewSeconds = longitudinal > .85f && Mathf.Abs(radialSpeed) < .75f && angularSpeed < 3f ? normalViewSeconds + 1f / rate : 0f;
            if (normalViewSeconds > 1.5f) {
                heldSamples++;
                Assert.That(planar.magnitude, Is.GreaterThanOrEqualTo(4f), "Held rear views retain their standoff");
            }
            AssertInFrame(pose, position, authored.fieldOfView, $"At {time:F3}s");
            AssertSkyVisible(pose, authored.fieldOfView);
            widest = Mathf.Max(widest, distance);
        }
        Assert.That(heldSamples, Is.GreaterThan(rate * 5), "Measure sustained rear holds as well as framing changes");
        // The longer distribution test also checks visits beyond 13 m.
        Assert.That(widest, Is.GreaterThan(9f), "Keep some framing variation alongside the new close views");
    }

    [TestCase(30)] [TestCase(120)]
    public void RandomShotChangesRemainContinuous(int rate)
    {
        var state = new DroneCameraState(12345);
        var previous = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        previous = state.ApplyClearance(previous, origin, Vector3.Distance(previous.position, origin), 0f);
        for (int i = 1; i <= 180 * rate; i++)
        {
            var pose = state.Update(Vector3.zero, Vector3.forward, 1f / rate, settings);
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / rate);
            Assert.That(Vector3.Distance(pose.position, previous.position), Is.LessThan(25f / rate));
            Assert.That(Quaternion.Angle(pose.rotation, previous.rotation), Is.LessThan(150f / rate));
            AssertSkyVisible(pose, settings.fieldOfView);
            previous = pose;
        }
    }
    [Test]
    public void HeldShotsAndReframingKeepAGentleFlightPace()
    {
        var state = new DroneCameraState(12345);
        var pose = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
        Vector3 previousVelocity = default;
        float maxSpeed = 0f, maxAcceleration = 0f, maxPan = 0f;
        for (int i = 1; i <= 360 * 60; i++) {
            var next = state.Update(Vector3.zero, Vector3.forward, 1f / 60f, settings);
            next = state.ApplyClearance(next, origin, Vector3.Distance(next.position, origin), 1f / 60f);
            var velocity = (next.position - pose.position) * 60f;
            if (i > 60) {
                maxSpeed = Mathf.Max(maxSpeed, velocity.magnitude);
                maxAcceleration = Mathf.Max(maxAcceleration, (velocity - previousVelocity).magnitude * 60f);
                var a = pose.rotation * Vector3.forward; var z = next.rotation * Vector3.forward;
                maxPan = Mathf.Max(maxPan, Mathf.Atan2(Vector3.Cross(a,z).magnitude, Vector3.Dot(a,z)) * Mathf.Rad2Deg * 60f);
            }
            previousVelocity = velocity; pose = next;
        }
        TestContext.WriteLine($"Flight pace: {maxSpeed:F3} m/s, acceleration {maxAcceleration:F3} m/s2, pan {maxPan:F3} deg/s");
        Assert.That(maxSpeed, Is.LessThan(7f), "Framing changes must glide");
        Assert.That(maxAcceleration, Is.LessThan(40f), "Do not abruptly stop or reverse at a framing boundary");
        Assert.That(maxPan, Is.LessThan(110f), "Keep reframing readable through the gimbal turn");
    }

    [Test]
    public void NormalViewsSpendSomeTimeCloserWithoutLosingWiderShots()
    {
        var state = new DroneCameraState(11);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        double sum = 0; int count = 0, closeCount = 0, wideCount = 0;
        for (int i = 1; i <= 660 * 30; i++) {
            var target = Vector3.forward * (45f * i / 30f);
            var pose = state.Update(target, Vector3.forward, 1f / 30f, settings);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 30f);
            var offset = Vector3.ProjectOnPlane(pose.position - target, Vector3.up);
            if (i <= 60 * 30 || Mathf.Abs(offset.normalized.z) < .96f || offset.magnitude < 4.5f) continue;
            sum += offset.magnitude; count++;
            if (offset.magnitude < 7f) closeCount++;
            if (offset.magnitude > 13f) wideCount++;
        }
        TestContext.WriteLine($"Normal views at 45 m/s: mean {sum/count:F2} m; below 7 m {(float)closeCount/count:P1}; above 13 m {(float)wideCount/count:P1}");
        Assert.That(count, Is.GreaterThan(5000));
        Assert.That(sum / count, Is.InRange(7f, 11.5f));
        Assert.That((float)closeCount / count, Is.InRange(.10f, .60f));
        Assert.That((float)wideCount / count, Is.GreaterThan(.01f), "Keep occasional wide views in the expanded distance range");
    }

    [TestCase(30, 1f, false)] [TestCase(30, -1f, false)]
    [TestCase(120, 1f, false)] [TestCase(120, -1f, false)]
    [TestCase(60, 1f, true)] [TestCase(60, -1f, true)]
    public void DroneConvergesOnTheAimCarLineThroughLeftAndRightBends(int rate, float side, bool wander)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 10f; lap.lapTime = 20f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 200; i++) lap.samples.Add(new Sample { position = CornerPosition(i / 10f, side), speed = 30f });
            var state = new DroneCameraState(11);
            var controls = new DroneCameraSettings { driftStrength = wander ? 1f : 0f };
            state.Update(Vector3.zero, Vector3.forward, 0f, controls);
            float errorSum = 0f, worst = 0f, lateralSum = 0f; int samples = 0;
            for (int i = 1; i <= 13 * rate; i++) {
                float time = (float)i / rate; var target = CornerPosition(time, side);
                var forward = Quaternion.Euler(0f, side * Mathf.Max(0f, time - 8f) / 3f * Mathf.Rad2Deg, 0f) * Vector3.forward;
                var reference = new DroneReferenceSample { Lap = lap, Time = time, Position = target, Speed = 30f };
                var pose = state.Update(target, forward, 1f / rate, controls, reference);
                var origin = target + Vector3.up * 2f;
                pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / rate);
                Assert.That(Vector3.Dot(pose.position - target, forward), Is.LessThan(0f));
                AssertInFrame(pose, target, controls.fieldOfView); AssertSkyVisible(pose, controls.fieldOfView);
                if (time < 9.5f || time > 12f) continue;
                Assert.That(DroneTrajectoryAim.TryReference(target, Mathf.Lerp(10f, 50f, 30f / 85f), reference, out var aim), Is.True);
                var line = Vector3.ProjectOnPlane(aim - target, Vector3.up).normalized;
                var offset = Vector3.ProjectOnPlane(pose.position - target, Vector3.up);
                float error = Vector3.Cross(offset, line).magnitude;
                errorSum += error; worst = Mathf.Max(worst, error); samples++;
                lateralSum += side * Vector3.Dot(offset, Vector3.Cross(Vector3.up, forward));
            }
            TestContext.WriteLine($"Aim-line tracking at {rate} fps, side {side}, wander {wander}: mean error {errorSum/samples:F3} m, worst {worst:F3} m; mean lateral {lateralSum/samples:F3} m");
            Assert.That(errorSum / samples, Is.LessThan(.65f), "Converge close to the aim-car line in plan view");
            Assert.That(worst, Is.LessThan(1f));
            Assert.That(lateralSum / samples, Is.LessThan(-.1f), "Aiming into the turn naturally places the drone on its outside");
        } finally { Object.DestroyImmediate(lap); }
    }

    [TestCase(1f)] [TestCase(-1f)]
    public void HorizontalAimCanTurnBeyondTheFormerFramingLimit(float side)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 20f; lap.lapTime = 6f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 120; i++) {
                float angle = i / 20f * 60f / 15f;
                lap.samples.Add(new Sample { position = new Vector3(side * 15f * (1f - Mathf.Cos(angle)), 0f, 15f * Mathf.Sin(angle)), speed = 60f });
            }
            var controls = new DroneCameraSettings { closeOffset = new Vector3(0f, 1.8f, -14.4f),
                wideOffset = new Vector3(0f, 3.5f, -14.4f), driftStrength = 0f };
            var reference = new DroneReferenceSample { Lap = lap, Speed = 60f };
            var state = new DroneCameraState(11);
            var pose = state.Update(Vector3.zero, Vector3.forward, 0f, controls, reference);
            var origin = Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
            Assert.That(DroneTrajectoryAim.TryReference(Vector3.zero, Mathf.Lerp(10f, 50f, 60f / 85f), reference, out var aim), Is.True);
            var desired = Vector3.ProjectOnPlane(aim - pose.position, Vector3.up);
            var actual = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up);
            float deflection = Vector3.Angle(actual, Vector3.ProjectOnPlane(-pose.position, Vector3.up));
            TestContext.WriteLine($"Unrestricted horizontal aim {side}: deflection from car {deflection:F2} degrees, error {Vector3.Angle(desired, actual):F3} degrees");
            Assert.That(deflection, Is.GreaterThan(28f), "The camera must be able to turn beyond the old horizontal clamp");
            Assert.That(Vector3.Angle(desired, actual), Is.LessThan(.1f));
            Assert.That(pose.position.z, Is.LessThan(0f));
            AssertSkyVisible(pose, controls.fieldOfView);
        } finally { Object.DestroyImmediate(lap); }
    }

    [TestCase(1f, 8f)] [TestCase(-1f, 8f)]
    [TestCase(1f, 14.4f)] [TestCase(-1f, 14.4f)]
    public void TightCornerAimCanBeCentredWithMoreLateralRoomWhileTheCarStaysVisible(float side, float distance)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 20f; lap.lapTime = 10f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 200; i++) {
                float angle = i / 20f * 45f / 20f;
                lap.samples.Add(new Sample { position = new Vector3(side * 20f * (1f - Mathf.Cos(angle)), 0f, 20f * Mathf.Sin(angle)), speed = 45f });
            }
            var controls = new DroneCameraSettings { closeOffset = new Vector3(0f, 1.8f, -distance),
                wideOffset = new Vector3(0f, 3.5f, -distance), driftStrength = 0f };
            var reference = new DroneReferenceSample { Lap = lap, Time = 0f, Position = Vector3.zero, Speed = 45f };
            var state = new DroneCameraState(11);
            var pose = state.Update(Vector3.zero, Vector3.forward, 0f, controls, reference);
            var origin = Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
            Assert.That(DroneTrajectoryAim.TryReference(Vector3.zero, Mathf.Lerp(10f, 50f, 45f / 85f), reference, out var aim), Is.True);
            float error = Vector3.Angle(aim - pose.position, pose.rotation * Vector3.forward);
            TestContext.WriteLine($"Tight turn {side}, range {distance}: aim error {error:F3} degrees, lateral {pose.position.x:F3} m");
            Assert.That(error, Is.LessThan(1f), "The real trajectory point must be centred, even on a paused view");
            Assert.That(-side * pose.position.x, Is.InRange(3f, 6.01f), "Use the additional room on the outside of the bend");
            Assert.That(pose.position.z, Is.LessThan(-2.5f), "Retain a rear view");
            Assert.That(pose.position.magnitude, Is.InRange(5f, 15.01f));
            AssertInFrame(pose, Vector3.zero, controls.fieldOfView);
            AssertSkyVisible(pose, controls.fieldOfView);
        } finally { Object.DestroyImmediate(lap); }
    }

    [TestCase(30, 1f)] [TestCase(30, -1f)]
    [TestCase(60, 1f)] [TestCase(60, -1f)]
    [TestCase(120, 1f)] [TestCase(120, -1f)]
    public void RenderedAimCatchesAChangedTrackTargetWithinTwoTenthsOfASecond(int rate, float side)
    {
        var straight = ScriptableObject.CreateInstance<RecordedLap>();
        var bend = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            foreach (var lap in new[] { straight, bend }) {
                lap.frequency = 10f; lap.lapTime = 20f; lap.samples = new List<Sample>();
                for (int i = 0; i <= 200; i++) lap.samples.Add(new Sample {
                    position = new Vector3(lap == bend ? side * i * .3f : 0f, 0f, i), speed = 10f });
            }
            var controls = new DroneCameraSettings { closeOffset = new Vector3(0f, 1.8f, -8f),
                wideOffset = new Vector3(0f, 3.5f, -8f), driftStrength = 0f };
            var state = new DroneCameraState(11);
            var reference = new DroneReferenceSample { Lap = straight, Time = 0f, Position = Vector3.zero, Speed = 10f };
            var origin = Vector3.up * 2f; Pose pose = default;
            for (int i = 0; i < rate; i++) {
                pose = state.Update(Vector3.zero, Vector3.forward, 1f / rate, controls, reference);
                pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / rate);
            }
            reference.Lap = bend;
            for (int i = 0; i < rate / 5; i++) {
                pose = state.Update(Vector3.zero, Vector3.forward, 1f / rate, controls, reference);
                pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / rate);
                AssertInFrame(pose, Vector3.zero, controls.fieldOfView);
            }
            Assert.That(DroneTrajectoryAim.TryReference(Vector3.zero, 10f, reference, out var aim), Is.True);
            float error = Vector3.Angle(Vector3.ProjectOnPlane(aim - pose.position, Vector3.up),
                Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up));
            TestContext.WriteLine($"Aim target response at {rate} fps, side {side}: {error:F3} degrees after 0.2 s");
            Assert.That(error, Is.LessThan(1.5f), "An obsolete intermediate pan must not delay the final gimbal");
        } finally { Object.DestroyImmediate(straight); Object.DestroyImmediate(bend); }
    }

    [TestCase(1f)] [TestCase(-1f)]
    public void AimFollowsTheUpcomingCornerWithoutASecondSlowPan(float side)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 10f; lap.lapTime = 20f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 200; i++) lap.samples.Add(new Sample { position = CornerPosition(i / 10f, side), speed = 30f });
            var state = new DroneCameraState(11);
            var calm = new DroneCameraSettings { driftStrength = 0f };
            state.Update(Vector3.zero, Vector3.forward, 0f, calm);
            float worst = 0f;
            for (int i = 1; i <= 12 * 60; i++) {
                float time = i / 60f; var target = CornerPosition(time, side);
                var forward = Quaternion.Euler(0f, side * Mathf.Max(0f, time - 8f) / 3f * Mathf.Rad2Deg, 0f) * Vector3.forward;
                var reference = new DroneReferenceSample { Lap = lap, Time = time, Position = target, Speed = 30f };
                var pose = state.Update(target, forward, 1f / 60f, calm, reference);
                var origin = target + Vector3.up * 2f;
                pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 60f);
                AssertInFrame(pose, target, calm.fieldOfView);
                Assert.That(DroneTrajectoryAim.TryReference(target, Mathf.Lerp(10f, 50f, 30f / 85f), reference, out var aim), Is.True);
                if (time > 8f && time < 11f) {
                    var desired = Vector3.ProjectOnPlane(aim - pose.position, Vector3.up);
                    var actual = Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up);
                    worst = Mathf.Max(worst, Vector3.Angle(desired, actual));
                }
            }
            TestContext.WriteLine($"Corner aim {side}: worst horizontal error {worst:F3} degrees");
            Assert.That(worst, Is.LessThan(3f), "Track the upcoming bend while retaining the car framing limit");
        } finally { Object.DestroyImmediate(lap); }
    }

    [TestCase(1f)] [TestCase(-1f)]
    public void PausedEntryAndSeekImmediatelyAimAlongTheLoadedTrack(float side)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 10f; lap.lapTime = 20f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 200; i++) lap.samples.Add(new Sample { position = CornerPosition(i / 10f, side), speed = 30f });
            var state = new DroneCameraState(11);
            foreach (float time in new[] { 9f, 11f }) {
                state.Reset();
                var target = CornerPosition(time, side);
                var forward = Quaternion.Euler(0f, side * (time - 8f) / 3f * Mathf.Rad2Deg, 0f) * Vector3.forward;
                var reference = new DroneReferenceSample { Lap = lap, Time = time, Position = target, Speed = 30f };
                var pose = state.Update(target, forward, 0f, settings, reference);
                var origin = target + Vector3.up * 2f;
                pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
                Assert.That(DroneTrajectoryAim.TryReference(target, Mathf.Lerp(10f, 50f, 30f / 85f), reference, out var aim), Is.True);
                Assert.That(Vector3.Angle(Vector3.ProjectOnPlane(aim - pose.position, Vector3.up),
                    Vector3.ProjectOnPlane(pose.rotation * Vector3.forward, Vector3.up)), Is.LessThan(1f));
                AssertInFrame(pose, target, settings.fieldOfView);
                var paused = state.Update(target, forward, 0f, settings, reference);
                paused = state.ApplyClearance(paused, origin, Vector3.Distance(paused.position, origin), 0f);
                Assert.That(Quaternion.Angle(pose.rotation, paused.rotation), Is.LessThan(.001f));
            }
        } finally { Object.DestroyImmediate(lap); }
    }

    [TestCase(float.NaN)] [TestCase(float.PositiveInfinity)]
    public void InvalidReferenceSpeedFallsBackSafelyOnEntry(float speed)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 1f; lap.lapTime = 1f;
            lap.samples = new List<Sample> { new Sample(), new Sample { position = Vector3.forward * 10f } };
            var state = new DroneCameraState(11);
            var pose = state.Update(Vector3.zero, Vector3.forward, 0f, settings,
                new DroneReferenceSample { Lap = lap, Speed = speed });
            pose = state.ApplyClearance(pose, Vector3.up * 2f, 10f, 0f);
            AssertInFrame(pose, Vector3.zero, settings.fieldOfView);
        } finally { Object.DestroyImmediate(lap); }
    }

    static Vector3 CornerPosition(float time, float side)
    {
        if (time <= 8f) return Vector3.forward * (time * 30f);
        float angle = (time - 8f) / 3f;
        return new Vector3(side * 90f * (1f - Mathf.Cos(angle)), 0f, 240f + 90f * Mathf.Sin(angle));
    }

    [TestCase(30, 1f)] [TestCase(30, -1f)] [TestCase(120, 1f)] [TestCase(120, -1f)]
    public void DroneBanksGentlyIntoItsOwnTurnsAndRecentres(int rate, float side)
    {
        var state = new DroneCameraState(11);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        float previousRoll = 0f, bankSum = 0f; int samples = 0;
        Pose pose = default; var target = Vector3.zero;
        for (int i = 1; i <= 18 * rate; i++) {
            float time = (float)i / rate;
            var forward = Quaternion.Euler(0f, side * 12f * Mathf.Min(time, 8f), 0f) * Vector3.forward;
            target += forward * (30f / rate);
            pose = state.Update(target, forward, 1f / rate, settings);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / rate);
            float roll = ViewRoll(pose);
            Assert.That(Mathf.Abs(roll), Is.LessThanOrEqualTo(5.01f));
            Assert.That(Mathf.Abs(roll - previousRoll), Is.LessThan(6.1f / rate));
            if (time >= 4f && time <= 7f) { bankSum += -side * roll; samples++; }
            AssertInFrame(pose, target, settings.fieldOfView); AssertSkyVisible(pose, settings.fieldOfView);
            previousRoll = roll;
        }
        TestContext.WriteLine($"Bank at {rate} fps, turn {side}: mean {bankSum/samples:F3} degrees, settled {ViewRoll(pose):F3}");
        Assert.That(bankSum / samples, Is.GreaterThan(.9f));
        Assert.That(Mathf.Abs(ViewRoll(pose)), Is.LessThan(.15f));
        var finalOrigin = target + Vector3.up * 2f;
        var paused = state.ApplyClearance(pose, finalOrigin, Vector3.Distance(pose.position, finalOrigin), 0f);
        Assert.That(Quaternion.Angle(paused.rotation, pose.rotation), Is.LessThan(.001f));
        state.Reset(); var reset = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        reset = state.ApplyClearance(reset, Vector3.up * 2f, Vector3.Distance(reset.position, Vector3.up * 2f), 0f);
        Assert.That(Mathf.Abs(ViewRoll(reset)), Is.LessThan(.001f));
    }

    static float ViewRoll(Pose pose) => Mathf.Atan2(Vector3.Dot(pose.rotation * Vector3.right, Vector3.up),
        Vector3.Dot(pose.rotation * Vector3.up, Vector3.up)) * Mathf.Rad2Deg;

    [TestCase(30)] [TestCase(120)]
    public void ParkedCarKeepsHoveringBehindTheCar(int rate)
    {
        var state = new DroneCameraState(12345);
        var pose = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
        int windows = 0, activeWindows = 0;
        float travel = 0f;
        for (int i = 1; i <= 480 * rate; i++) {
            var next = state.Update(Vector3.zero, Vector3.forward, 1f / rate, settings);
            next = state.ApplyClearance(next, origin, Vector3.Distance(next.position, origin), 1f / rate);
            float along = Vector3.ProjectOnPlane(next.position, Vector3.up).normalized.z;
            Assert.That(along, Is.LessThan(-.9f));
            if (i > 12 * rate) {
                travel += Vector3.Distance(next.position, pose.position);
                if (i % (3 * rate) == 0) {
                    windows++; if (travel > .2f) activeWindows++;
                    travel = 0f;
                }
            }
            AssertInFrame(next, Vector3.zero, settings.fieldOfView);
            AssertSkyVisible(next, settings.fieldOfView);
            pose = next;
        }
        TestContext.WriteLine($"Parked at {rate} fps: active hover {(float)activeWindows/windows:P1}");
        Assert.That((float)activeWindows / windows, Is.GreaterThan(.75f), "Keep visible low-frequency flight through held views of a parked car");
        var paused = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        paused = state.ApplyClearance(paused, origin, Vector3.Distance(paused.position, origin), 0f);
        Assert.That(Vector3.Distance(paused.position, pose.position), Is.LessThan(.001f));
        Assert.That(Quaternion.Angle(paused.rotation, pose.rotation), Is.LessThan(.001f));
    }

}
