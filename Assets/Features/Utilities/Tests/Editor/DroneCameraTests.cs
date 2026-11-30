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
        Assert.That(Vector3.Distance(pose.rotation * Vector3.forward, -pose.position.normalized), Is.LessThan(.00001f));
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
        Assert.That(difference / (168 * 60), Is.GreaterThan(3f));
        Assert.That(repeated / 84f, Is.GreaterThan(3f), "The former 84-second route must not repeat");
    }

    [Test]
    public void FastStraightsHaveMoreRoomAndKeepTheCarInFrame()
    {
        var slow = new DroneCameraState(12345); var fast = new DroneCameraState(12345);
        slow.Update(Vector3.zero, Vector3.forward, 0f, settings);
        fast.Update(Vector3.zero, Vector3.forward, 0f, settings);
        Pose slowPose = default, fastPose = default;
        var target = Vector3.zero;
        for (int i = 1; i <= 600; i++)
        {
            target = Vector3.forward * (85f * i / 60f);
            slowPose = slow.Update(Vector3.forward * (10f * i / 60f), Vector3.forward, 1f / 60f, settings);
            fastPose = fast.Update(target, Vector3.forward, 1f / 60f, settings);
            AssertInFrame(fastPose, target, settings.fieldOfView);
        }
        Assert.That((fastPose.position - target).magnitude,
            Is.GreaterThan((slowPose.position - Vector3.forward * 100f).magnitude));
        Assert.That(Vector3.Distance(fastPose.position, target), Is.LessThanOrEqualTo(16f));
    }

    [Test]
    public void TightCornersBrakingAndSpinsRetainStableFraming()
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
            AssertInFrame(pose, position, settings.fieldOfView, $"At {time:F3}s");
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

    [TestCase(0f, 11)] [TestCase(85f, 29)]
    public void RandomShotsBalanceRearFrontAndSidesWithoutDwellingBroadside(float speed, int seed)
    {
        var state = new DroneCameraState(seed);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        int right = 0, front = 0, rearShot = 0, frontShot = 0, sideShot = 0, measured = 0;
        int sideRun = 0, longestSideRun = 0, frontRun = 0, longestFrontRun = 0;
        int warmup = 60 * 30;
        for (int i = 1; i <= 1260 * 30; i++)
        {
            var target = Vector3.forward * (speed * i / 30f);
            var pose = state.Update(target, Vector3.forward, 1f / 30f, settings);
            var origin = target + Vector3.up * 2f;
            pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 1f / 30f);
            AssertInFrame(pose, target, settings.fieldOfView);
            if (i <= warmup) continue; // Observe twenty minutes after a one-minute warmup.
            measured++;
            if (pose.position.x > target.x) right++;
            if (pose.position.z > target.z) front++;
            var offset = pose.position - target;
            float horizontal = Vector3.ProjectOnPlane(offset, Vector3.up).magnitude;
            float longitudinal = offset.z / horizontal;
            // Rear/front three-quarter shots stay within 40 degrees of the
            // car's longitudinal axis. Only brief transitions may be broadside.
            if (longitudinal < -Mathf.Cos(40f * Mathf.Deg2Rad)) rearShot++;
            bool ahead = longitudinal > Mathf.Cos(40f * Mathf.Deg2Rad);
            if (ahead) frontShot++;
            frontRun = ahead ? frontRun + 1 : 0;
            longestFrontRun = Mathf.Max(longestFrontRun, frontRun);
            bool broadside = Mathf.Abs(longitudinal) < .5f;
            if (broadside) sideShot++;
            sideRun = broadside ? sideRun + 1 : 0;
            longestSideRun = Mathf.Max(longestSideRun, sideRun);
        }
        TestContext.WriteLine($"Drone shots at {speed:0} m/s: right {(float)right / measured:P1}, front {(float)front / measured:P1}, rear framing {(float)rearShot / measured:P1}, broadside {(float)sideShot / measured:P1}; longest side {longestSideRun / 30f:0.0}s, front hold {longestFrontRun / 30f:0.0}s");
        Assert.That((float)right / measured, Is.InRange(.45f, .55f));
        Assert.That((float)front / measured, Is.InRange(.07f, .13f));
        Assert.That((float)rearShot / measured, Is.GreaterThan(.80f), "Most footage should read as a rear tracking shot");
        Assert.That((float)frontShot / measured, Is.GreaterThan(.05f), "Front visits need a sustained usable shot");
        Assert.That((float)sideShot / measured, Is.LessThan(.09f), "Broadside is a short transition, never a held shot");
        Assert.That(longestSideRun / 30f, Is.LessThan(4f));
        Assert.That(longestFrontRun / 30f, Is.GreaterThan(8f));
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
            float horizontal = Vector3.ProjectOnPlane(pose.position, Vector3.up).magnitude;
            Assert.That(pose.position.y, Is.LessThanOrEqualTo(horizontal * .25f + .2f),
                "Getting close must bring the camera down, allowing a small smooth response lag");
            Assert.That(Vector3.Distance(pose.position, previous.position), Is.LessThan(.4f));
            previous = pose;
        }
    }

    [Test]
    public void LowCloseDefaultsKeepTrackContextThroughCornersBrakingAndFrontPasses()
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
    public void FarFramingUsesTheTopOfTheHeightWindowAndCloseFramingStaysLow()
    {
        var close = SettledPose(new Vector3(1.25f, 1.2f, -5f));
        var far = SettledPose(new Vector3(3.5f, 1.2f, -14f));
        Assert.That(close.position.y, Is.InRange(1.1f, 1.5f));
        Assert.That(far.position.y, Is.InRange(3.3f, 3.7f));
        Assert.That(far.position.y - close.position.y, Is.GreaterThan(1.5f));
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
    public void RearViewsLookAheadAndFrontViewsLookBackWhileTheCarStaysOffCentre()
    {
        var state = new DroneCameraState(29);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        int rear = 0, front = 0, offCentre = 0;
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
            if (offset.z > .8f) {
                front++; Assert.That((pose.rotation * Vector3.forward).z, Is.LessThan(0f));
            }
            var car = Quaternion.Inverse(pose.rotation) * (target - pose.position).normalized;
            if (Mathf.Abs(car.x) + Mathf.Abs(car.y) > .01f) offCentre++;
            AssertInFrame(pose, target, settings.fieldOfView);
        }
        Assert.That(rear, Is.GreaterThan(1000));
        Assert.That(front, Is.GreaterThan(150));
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
            // Include near obstructions through complete rear/front cycles.
            float available = i % (rate * 12) < rate * 3 ? 2f : Vector3.Distance(pose.position, origin);
            pose = state.ApplyClearance(pose, origin, available, 1f / rate);
            float distance = Vector3.Distance(pose.position, position);
            Assert.That(distance, Is.InRange(4f, 16f));
            var planar = Vector3.ProjectOnPlane(pose.position - position, Vector3.up);
            float longitudinal = Mathf.Abs(Vector3.Dot(planar.normalized, direction));
            // A longitudinal view can already be tucking inward for a side
            // pass. Only count settled distance and bearing as a held shot.
            float radialSpeed = (planar.magnitude - previousRadius) * rate;
            previousRadius = planar.magnitude;
            float bearing = Mathf.Atan2(Vector3.Dot(planar, Vector3.Cross(Vector3.up, direction)), Vector3.Dot(planar, direction)) * Mathf.Rad2Deg;
            float angularSpeed = Mathf.Abs(Mathf.DeltaAngle(previousBearing, bearing)) * rate;
            previousBearing = bearing;
            normalViewSeconds = longitudinal > .85f && Mathf.Abs(radialSpeed) < .75f && angularSpeed < 3f ? normalViewSeconds + 1f / rate : 0f;
            if (normalViewSeconds > 1.5f) {
                heldSamples++;
                Assert.That(planar.magnitude, Is.GreaterThanOrEqualTo(4f), "Held rear/front views regain their larger standoff after a smooth side transition");
            }
            if (longitudinal < .2f)
                Assert.That(planar.magnitude, Is.LessThanOrEqualTo(6.5f), $"Side passes use the narrow corridor: time {time:F3}s, radial speed {radialSpeed:F3} m/s, longitudinal {longitudinal:F3}");
            AssertInFrame(pose, position, authored.fieldOfView, $"At {time:F3}s");
            AssertSkyVisible(pose, authored.fieldOfView);
            widest = Mathf.Max(widest, distance);
        }
        Assert.That(heldSamples, Is.GreaterThan(rate * 5), "Measure sustained rear/front holds as well as moving passes");
        // The longer distribution test also checks visits beyond 13 m.
        Assert.That(widest, Is.GreaterThan(12f), "Keep some framing variation alongside the new close views");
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
    public void HeldShotsAndPassesKeepAGentleFlightPace()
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
        Assert.That(maxSpeed, Is.LessThan(7f), "Passes must glide rather than sprint across the car");
        Assert.That(maxAcceleration, Is.LessThan(40f), "Do not abruptly stop or reverse at a framing boundary");
        Assert.That(maxPan, Is.LessThan(110f), "Keep the pass readable through the gimbal turn");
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

    [TestCase(30)] [TestCase(120)]
    public void AimHandoversEaseAcrossBothDirectionsOfAPass(int rate)
    {
        var state = new DroneCameraState(12345);
        state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        float previousYaw = 0f, previousRate = 0f, maxRate = 0f, maxAcceleration = 0f;
        for (int i = 1; i <= 45 * rate; i++) {
            float time = (float)i / rate;
            var target = Vector3.forward * (85f * time);
            state.Update(target, Vector3.forward, 1f / rate, settings);
            float phase = Mathf.Clamp01((time - 10f) / 5f);
            if (time > 25f) phase = 1f - Mathf.Clamp01((time - 25f) / 5f);
            float ease = phase * phase * phase * (phase * (6f * phase - 15f) + 10f);
            float angle = Mathf.Lerp(180f, 0f, ease) * Mathf.Deg2Rad;
            var offset = new Vector3(Mathf.Sin(angle) * 5.5f, 1.2f, Mathf.Cos(angle) * 5.5f);
            var origin = target + Vector3.up * 2f;
            var pose = state.ApplyClearance(new Pose(target + offset, Quaternion.identity), origin, offset.magnitude + 2f, 1f / rate);
            var carFrame = Quaternion.LookRotation(target - pose.position, Vector3.up);
            var local = Quaternion.Inverse(carFrame) * (pose.rotation * Vector3.forward);
            float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            // Measure a 100 ms window to avoid amplifying world-position
            // float quantisation into a spurious acceleration at 120 fps.
            if (i % (rate / 10) == 0) {
                float yawRate = Mathf.DeltaAngle(previousYaw, yaw) * 10f;
                if (time > 8f) {
                    maxRate = Mathf.Max(maxRate, Mathf.Abs(yawRate));
                    maxAcceleration = Mathf.Max(maxAcceleration, Mathf.Abs(yawRate - previousRate) * 10f);
                }
                previousYaw = yaw; previousRate = yawRate;
            }
            AssertInFrame(pose, target, settings.fieldOfView);
            AssertSkyVisible(pose, settings.fieldOfView);
        }
        TestContext.WriteLine($"Aim handover at {rate} fps: deflection rate {maxRate:F3} deg/s, acceleration {maxAcceleration:F3} deg/s2");
        Assert.That(maxRate, Is.LessThan(25f), "Look-target changes should ease through the car instead of whipping across it");
        Assert.That(maxAcceleration, Is.LessThan(140f), "Avoid a sudden start or stop in the aiming handover");
    }

    [TestCase(1f)] [TestCase(-1f)]
    public void LoadedPathPrepositionsOutsideBeforeLeftAndRightCorners(float side)
    {
        var lap = ScriptableObject.CreateInstance<RecordedLap>();
        try {
            lap.frequency = 10f; lap.lapTime = 20f; lap.samples = new List<Sample>();
            for (int i = 0; i <= 200; i++)
                lap.samples.Add(new Sample { position = CornerPosition(i / 10f, side), speed = 30f });
            var preview = new DroneCameraState(11); var reactive = new DroneCameraState(11);
            var calm = new DroneCameraSettings { driftStrength = 0f };
            preview.Update(Vector3.zero, Vector3.forward, 0f, calm);
            reactive.Update(Vector3.zero, Vector3.forward, 0f, calm);
            float anticipation = 0f, lateralSum = 0f, fallbackSum = 0f; int outside = 0, samples = 0;
            for (int i = 1; i <= 13 * 60; i++) {
                float time = i / 60f; var target = CornerPosition(time, side);
                float angle = Mathf.Max(0f, time - 8f) / 3f;
                var forward = new Vector3(side * Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                var reference = new DroneReferenceSample { Lap = lap, Time = time, Position = target, Speed = 30f };
                var a = preview.Update(target, forward, 1f / 60f, calm, reference);
                var c = reactive.Update(target, forward, 1f / 60f, calm);
                var origin = target + Vector3.up * 2f;
                a = preview.ApplyClearance(a, origin, Vector3.Distance(a.position, origin), 1f / 60f);
                c = reactive.ApplyClearance(c, origin, Vector3.Distance(c.position, origin), 1f / 60f);
                if (i == 8 * 60 - 1) anticipation = side * (a.position.x - c.position.x);
                float lateral = side * Vector3.Dot(a.position - target, Vector3.Cross(Vector3.up, forward));
                Assert.That(Mathf.Abs(lateral), Is.LessThan(6.5f));
                Assert.That(Vector3.Distance(a.position, target), Is.InRange(4f, 16f));
                AssertInFrame(a, target, calm.fieldOfView); AssertSkyVisible(a, calm.fieldOfView);
                if (time >= 9.5f && time <= 12f) {
                    samples++; lateralSum += lateral; if (lateral < 0f) outside++;
                    fallbackSum += side * Vector3.Dot(c.position - target, Vector3.Cross(Vector3.up, forward));
                }
            }
            TestContext.WriteLine($"Corner {side}: pre-entry preview shift {anticipation:F3} m, mean lateral {lateralSum/samples:F3} m, outside {(float)outside/samples:P1}, fallback lateral {fallbackSum/samples:F3} m");
            Assert.That(anticipation, Is.LessThan(-.1f), "Begin moving outside while the car is still on the approach straight");
            Assert.That(lateralSum / samples, Is.LessThan(-1.7f), "Favour a modest outside view through the bend");
            Assert.That((float)outside / samples, Is.GreaterThan(.7f));
            Assert.That(fallbackSum / samples, Is.LessThan(-.3f), "Prediction should also favour outside once an unrecorded turn develops");
        }
        finally { Object.DestroyImmediate(lap); }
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
        Pose pose = default; var origin = Vector3.up * 2f;
        for (int i = 1; i <= 18 * rate; i++) {
            float time = (float)i / rate;
            state.Update(Vector3.zero, Vector3.forward, 1f / rate, settings);
            var offset = Quaternion.Euler(0f, side * 12f * Mathf.Min(time, 8f), 0f) * settings.closeOffset;
            pose = state.ApplyClearance(new Pose(offset, Quaternion.identity), origin, Vector3.Distance(offset, origin), 1f / rate);
            float roll = ViewRoll(pose);
            Assert.That(Mathf.Abs(roll), Is.LessThanOrEqualTo(5.01f));
            Assert.That(Mathf.Abs(roll - previousRoll), Is.LessThan(6.1f / rate));
            if (time >= 4f && time <= 7f) { bankSum += -side * roll; samples++; }
            AssertInFrame(pose, Vector3.zero, settings.fieldOfView); AssertSkyVisible(pose, settings.fieldOfView);
            previousRoll = roll;
        }
        TestContext.WriteLine($"Bank at {rate} fps, turn {side}: mean {bankSum/samples:F3} degrees, settled {ViewRoll(pose):F3}");
        Assert.That(bankSum / samples, Is.GreaterThan(.9f));
        Assert.That(Mathf.Abs(ViewRoll(pose)), Is.LessThan(.15f));
        var paused = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
        Assert.That(Quaternion.Angle(paused.rotation, pose.rotation), Is.LessThan(.001f));
        state.Reset(); var reset = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        reset = state.ApplyClearance(reset, origin, Vector3.Distance(reset.position, origin), 0f);
        Assert.That(Mathf.Abs(ViewRoll(reset)), Is.LessThan(.001f));
    }

    static float ViewRoll(Pose pose) => Mathf.Atan2(Vector3.Dot(pose.rotation * Vector3.right, Vector3.up),
        Vector3.Dot(pose.rotation * Vector3.up, Vector3.up)) * Mathf.Rad2Deg;

    [TestCase(30)] [TestCase(120)]
    public void ParkedCarKeepsHoveringAndMakesRepeatedFrontBackVisits(int rate)
    {
        var state = new DroneCameraState(12345);
        var pose = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        var origin = Vector3.up * 2f;
        pose = state.ApplyClearance(pose, origin, Vector3.Distance(pose.position, origin), 0f);
        int frontVisits = 0, rearReturns = 0, end = -1, windows = 0, activeWindows = 0;
        float travel = 0f;
        for (int i = 1; i <= 480 * rate; i++) {
            var next = state.Update(Vector3.zero, Vector3.forward, 1f / rate, settings);
            next = state.ApplyClearance(next, origin, Vector3.Distance(next.position, origin), 1f / rate);
            float along = Vector3.ProjectOnPlane(next.position, Vector3.up).normalized.z;
            if (along > .8f && end == -1) { frontVisits++; end = 1; }
            if (along < -.8f && end == 1) { rearReturns++; end = -1; }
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
        TestContext.WriteLine($"Parked at {rate} fps: {frontVisits} front visits, {rearReturns} returns, active hover {(float)activeWindows/windows:P1}");
        Assert.That(frontVisits, Is.GreaterThanOrEqualTo(2));
        Assert.That(rearReturns, Is.GreaterThanOrEqualTo(2));
        Assert.That((float)activeWindows / windows, Is.GreaterThan(.75f), "Keep visible low-frequency flight through held views of a parked car");
        var paused = state.Update(Vector3.zero, Vector3.forward, 0f, settings);
        paused = state.ApplyClearance(paused, origin, Vector3.Distance(paused.position, origin), 0f);
        Assert.That(Vector3.Distance(paused.position, pose.position), Is.LessThan(.001f));
        Assert.That(Quaternion.Angle(paused.rotation, pose.rotation), Is.LessThan(.001f));
    }

}
