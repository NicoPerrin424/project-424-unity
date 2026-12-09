using System;
using UnityEngine;

namespace Perrinn424.CameraSystem
{
    [Serializable]
    public sealed class DroneCameraSettings
    {
        public Vector3 closeOffset = new Vector3(0f, 1.8f, -5.15f);
        public Vector3 wideOffset = new Vector3(3.5f, 3.5f, -14f);
        // Retained for existing scene serialization; shots no longer run on cycles.
        [HideInInspector] public float shotPeriod = 28f;
        [HideInInspector] public float orbitPeriod = 84f;
        [Range(25f, 65f)] public float fieldOfView = 42f;
        [Range(0f, 2f)] public float driftStrength = 1f;
    }

    // A virtual aircraft follows the rendered target, independently of body roll,
    // suspension and steering. Sampling poses also supports graphics-only cars.
    public sealed class DroneCameraState
    {
        const float MaxLateral = 6f;
        Vector3 previousTarget, velocity, heading, aircraft, aim;
        readonly System.Random random, driftRandom;
        Vector3 driftFrom, driftTo, drift;
        float driftElapsed, driftSeconds, driftStrength, hoverActivity, hoverVelocity;
        float nearHeight, farHeight, heightNearRadius, altitudeVelocity, anticipatedRadius;
        readonly DroneTrajectoryAim trajectory = new DroneTrajectoryAim();
        float aimCone, lookDistance = 10f;
        Vector3 aimOffset;
        DroneReferenceSample currentReference;
        Vector3 renderAnchor, anchorVelocity, renderOffset, offsetVelocity;
        float renderYaw, renderPitch, yawVelocity, pitchVelocity;
        float renderRoll, rollVelocity;
        bool renderInitialized;
        float contextSlope, shotRemaining;
        float fromAngle, toAngle, fromRadius, toRadius, fromLift, toLift;
        float transitionTime, transitionSeconds;

        public DroneCameraState(int? seed = null)
        {
            int chosenSeed = seed ?? Guid.NewGuid().GetHashCode();
            random = new System.Random(chosenSeed);
            driftRandom = new System.Random(chosenSeed ^ 0x51ed270b);
        }
        float clearanceDistance, clearanceVelocity, clearanceLimit, clearanceHold;
        bool initialized, clearanceInitialized;

        public void Reset() { initialized = false; }

        public Pose Update(Vector3 target, Vector3 forward, float deltaTime, DroneCameraSettings settings, DroneReferenceSample reference = default)
        {
            float dt = Mathf.Max(0f, deltaTime);
            // Keep at least the upper 17.5% above the geometric horizon, even
            // with older authored high offsets or a narrower Inspector lens.
            contextSlope = Mathf.Min(Mathf.Tan(14f * Mathf.Deg2Rad),
                .65f * Mathf.Tan(Mathf.Clamp(settings.fieldOfView, 25f, 65f) * .5f * Mathf.Deg2Rad));
            aimCone = Mathf.Clamp(settings.fieldOfView, 25f, 65f) * .3f * Mathf.Deg2Rad;
            currentReference = reference;
            driftStrength = Mathf.Clamp(settings.driftStrength, 0f, 2f);
            nearHeight = Mathf.Clamp(settings.closeOffset.y, 1.8f, 2.2f);
            farHeight = Mathf.Clamp(settings.wideOffset.y, nearHeight, 4f);
            heightNearRadius = Mathf.Min(CloseRadius(settings), 13f);
            var displacement = target - previousTarget;
            // Only entry and discontinuous target changes restart the shot.
            // Frame stalls and small paused pose adjustments retain its phase.
            bool snap = !initialized || displacement.magnitude > Mathf.Max(25f, 150f * dt);
            if (snap)
            {
                heading = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
                if (heading.sqrMagnitude < .001f) heading = Vector3.forward;
                velocity = Vector3.zero;
                fromAngle = toAngle = 180f;
                fromRadius = toRadius = CloseRadius(settings);
                fromLift = toLift = 0f;
                drift = driftFrom = Vector3.zero;
                hoverActivity = 1f; hoverVelocity = 0f;
                ChooseDrift();
                transitionTime = transitionSeconds = 1f;
                var entryOffset = ShotOffset(0f);
                anticipatedRadius = Vector3.ProjectOnPlane(entryOffset, Vector3.up).magnitude;
                aircraft = target + Quaternion.LookRotation(heading) * entryOffset;
                ChooseShot(settings);
                trajectory.Reset(target, forward);
                float entrySpeed = DroneTrajectoryAim.TryReference(target, 0f, reference, out _) ? reference.Speed : 0f;
                lookDistance = Mathf.Lerp(10f, 50f, Mathf.InverseLerp(0f, 85f, entrySpeed));
                aimOffset = trajectory.Point(lookDistance, currentReference) - target;
                aim = target + aimOffset;
                initialized = true;
                clearanceInitialized = false;
                renderInitialized = false;
                clearanceHold = 0f;
            }
            else if (dt > 0f)
            {
                velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude(displacement / dt, 130f), Blend(dt, .4f));
                var travel = Vector3.ProjectOnPlane(velocity, Vector3.up);
                var oldHeading = heading;
                // Retain heading at rest and during spins; never follow body yaw.
                if (travel.sqrMagnitude > 25f)
                    heading = Vector3.RotateTowards(heading, travel.normalized, 45f * Mathf.Deg2Rad * dt, 0f);
                trajectory.Observe(target, velocity, dt);
                shotRemaining -= dt;
                // At most one next-shot decision per frame, without a catch-up loop.
                if (shotRemaining <= 0f) ChooseShot(settings);
                transitionTime = Mathf.Min(transitionTime + dt, transitionSeconds);
                // The pilot stays active while the car is parked. Smoothly
                // strengthen and quicken hover wander as the car slows.
                float wantedHover = 1f - Mathf.InverseLerp(1f, 12f, travel.magnitude);
                hoverActivity = Mathf.SmoothDamp(hoverActivity, wantedHover, ref hoverVelocity, .8f, 2f, dt);
                AdvanceDrift(dt * Mathf.Lerp(1f, 1.25f, hoverActivity));
                float speedRoom = Mathf.InverseLerp(15f, 85f, travel.magnitude);
                var localOffset = ShotOffset(speedRoom);
                anticipatedRadius = Vector3.ProjectOnPlane(localOffset, Vector3.up).magnitude;
                var offset = Quaternion.LookRotation(heading) * localOffset;
                // Follow translation in the planner without velocity-estimate lag
                // pulling a tight pass inside the car on corners/braking. The
                // final rendered anchor still filters the raw target noise.
                // Carry the shot with the turning frame; the 1.2 s shot ease
                // must not also trail the bend and cut toward its inside.
                var turn = Quaternion.LookRotation(heading) * Quaternion.Inverse(Quaternion.LookRotation(oldHeading));
                aircraft = target + Vector3.Lerp(turn * (aircraft - previousTarget), offset, Blend(dt, 1.2f));
                aircraft = target + Vector3.ClampMagnitude(aircraft - target, 15f);
                aircraft.y = Mathf.Max(aircraft.y, target.y + nearHeight);
                lookDistance = Mathf.Lerp(10f, 50f, Mathf.InverseLerp(0f, 85f, travel.magnitude));
                // One current aiming point drives both lateral placement and
                // gimbal direction. Flight speed is already filtered above.
                aimOffset = trajectory.Point(lookDistance, currentReference) - target;
                aim = (renderInitialized ? renderAnchor : target) + aimOffset;
            }
            else
            {
                aircraft += displacement;
                aim += displacement;
                if (renderInitialized) renderAnchor += displacement;
            }
            var planned = KeepFraming(AlignWithAim(aircraft, target), target);
            previousTarget = target;
            return ViewPose(planned, target);
        }

        // Smooth the final rendered distance too, rather than replacing the
        // aircraft pose with an instantaneous near/far obstruction correction.
        // Brief gaps retain the nearer framing so foliage cannot pump the shot.
        public Pose ApplyClearance(Pose desired, Vector3 origin, float availableDistance, float deltaTime)
        {
            float dt = Mathf.Max(0f, deltaTime);
            var ray = desired.position - origin;
            float requested = ray.magnitude;
            float minimum = 5f;
            float available = Mathf.Clamp(availableDistance, minimum, Mathf.Max(minimum, requested));
            if (available < requested - .01f)
            {
                clearanceLimit = clearanceHold > 0f ? Mathf.Min(clearanceLimit, available) : available;
                clearanceHold = .5f;
            }
            else clearanceHold = Mathf.Max(0f, clearanceHold - dt);
            float destination = clearanceHold > 0f ? Mathf.Min(requested, clearanceLimit) : requested;
            if (!clearanceInitialized)
            {
                clearanceDistance = destination;
                clearanceVelocity = 0f;
                clearanceInitialized = true;
            }
            else if (dt > 0f)
                clearanceDistance = Mathf.SmoothDamp(clearanceDistance, destination, ref clearanceVelocity,
                    destination < clearanceDistance ? .55f : 1.4f, 11.5f, dt);
            desired.position = KeepFraming(origin + ray.normalized * clearanceDistance, previousTarget);
            return RenderPose(desired.position, previousTarget, dt);
        }

        Vector3 KeepFraming(Vector3 position, Vector3 target)
        {
            // Bound the rendered shot as well as the intended offsets: flight
            // lag and obstruction handling must not crowd or lose the car.
            var planar = Vector3.ProjectOnPlane(position - target, Vector3.up);
            // Small planning reserve for the final smooth tracking response.
            float minimum = 5.02f;
            float radius = Mathf.Clamp(planar.magnitude, minimum, 14.4f);
            var direction = planar.sqrMagnitude > .000001f ? planar.normalized : -heading;
            position.x = target.x + direction.x * radius;
            position.z = target.z + direction.z * radius;
            var right = Vector3.Cross(Vector3.up, heading);
            float lateral = Vector3.Dot(position - target, right);
            position += right * (Mathf.Clamp(lateral, -MaxLateral, MaxLateral) - lateral);
            planar = Vector3.ProjectOnPlane(position - target, Vector3.up);
            float along = Vector3.Dot(planar, heading);
            lateral = Vector3.Dot(planar, right);
            if (planar.magnitude < minimum && Mathf.Abs(along) > .001f)
                position += heading * (Mathf.Sign(along) * Mathf.Sqrt(Mathf.Max(0f, minimum * minimum - lateral * lateral)) - along);
            float horizontal = Vector3.ProjectOnPlane(position - target, Vector3.up).magnitude;
            position.y = target.y + HeightAt(horizontal);
            return target + Vector3.ClampMagnitude(position - target, 15f);
        }

        Pose ViewPose(Vector3 position, Vector3 target)
        {
            var carFrame = Quaternion.LookRotation(target - position, Vector3.up);
            var local = Quaternion.Inverse(carFrame) * (aim - position);
            float yaw = Mathf.Atan2(local.x, local.z);
            float pitch = Mathf.Clamp(Mathf.Atan2(local.y, Mathf.Sqrt(local.x * local.x + local.z * local.z)), -aimCone, aimCone);
            var direction = carFrame * (Quaternion.Euler(-pitch * Mathf.Rad2Deg, yaw * Mathf.Rad2Deg, 0f) * Vector3.forward);
            float horizontal = Vector3.ProjectOnPlane(direction, Vector3.up).magnitude;
            direction.y = Mathf.Max(direction.y, -horizontal * contextSlope);
            return new Pose(position, Quaternion.LookRotation(direction, Vector3.up));
        }

        Pose RenderPose(Vector3 desired, Vector3 target, float dt)
        {
            // Filter after every framing/obstruction correction. No raw car-
            // anchored projection runs after this filter to reintroduce jitter.
            if (!renderInitialized)
            {
                renderAnchor = target; renderOffset = desired - target;
                renderOffset.y = HeightAt(Vector3.ProjectOnPlane(renderOffset, Vector3.up).magnitude);
                anchorVelocity = offsetVelocity = Vector3.zero;
                altitudeVelocity = 0f;
            }
            else if (dt > 0f)
            {
                renderAnchor = Vector3.SmoothDamp(renderAnchor + velocity * dt, target,
                    ref anchorVelocity, .12f, Mathf.Infinity, dt);
                var horizontal = Vector3.SmoothDamp(Vector3.ProjectOnPlane(renderOffset, Vector3.up),
                    Vector3.ProjectOnPlane(desired - target, Vector3.up), ref offsetVelocity, .24f, 12f, dt);
                // Lower before an inward move; only climb as the rendered
                // aircraft actually gains distance. Keep this on the filtered
                // car reference so raw suspension movement cannot return.
                float distance = Mathf.Min(anticipatedRadius, Mathf.Min(horizontal.magnitude,
                    Vector3.ProjectOnPlane(desired - target, Vector3.up).magnitude));
                float height = Mathf.SmoothDamp(renderOffset.y, HeightAt(distance), ref altitudeVelocity, .5f, 1.8f, dt);
                renderOffset = new Vector3(horizontal.x, height, horizontal.z);
            }
            var position = renderAnchor + renderOffset;
            aim = renderAnchor + aimOffset;
            // Use the same filtered car reference for framing and tracking;
            // raw target noise must not be copied back into the gimbal here.
            var direction = ViewPose(position, renderAnchor).rotation * Vector3.forward;
            // The former front/back framing pan and target-offset filters
            // stacked delay ahead of this final gimbal response. Keep only the
            // final yaw/pitch filter, after framing and the filtered car anchor.
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (!renderInitialized)
            {
                renderYaw = yaw; renderPitch = pitch;
                yawVelocity = pitchVelocity = renderRoll = rollVelocity = 0f;
                renderInitialized = true;
            }
            else if (dt > 0f)
            {
                renderYaw = Mathf.SmoothDampAngle(renderYaw, yaw, ref yawVelocity, .06f, 300f, dt);
                renderPitch = Mathf.SmoothDampAngle(renderPitch, pitch, ref pitchVelocity, .15f, 25f, dt);
                float bank = -Mathf.Clamp(yawVelocity * .1f, -5f, 5f);
                renderRoll = Mathf.SmoothDamp(renderRoll, bank, ref rollVelocity, .65f, 6f, dt);
            }
            return new Pose(position, Quaternion.Euler(-renderPitch, renderYaw, renderRoll));
        }

        Vector3 AlignWithAim(Vector3 position, Vector3 target)
        {
            var frame = Quaternion.LookRotation(heading);
            var local = Quaternion.Inverse(frame) * (position - target);
            var look = Quaternion.Inverse(frame) * Vector3.ProjectOnPlane(aimOffset, Vector3.up);
            float radius = Vector3.ProjectOnPlane(local, Vector3.up).magnitude;
            // Extend the same aim-to-car line backwards. Keep a little lateral
            // life, but make alignment the flight goal rather than a separate
            // outside-corner heuristic. Rear-only and lateral bounds take priority
            // when a hairpin's aim point cannot be aligned from behind the car.
            float aligned = look.z > .1f && look.sqrMagnitude > .001f
                ? -radius * look.normalized.x : 0f;
            float lateralLimit = Mathf.Min(MaxLateral, radius * Mathf.Sin(60f * Mathf.Deg2Rad));
            local.x = Mathf.Clamp(aligned + local.x * .15f, -lateralLimit, lateralLimit);
            local.z = -Mathf.Sqrt(Mathf.Max(0f, radius * radius - local.x * local.x));
            return target + frame * local;
        }

        void ChooseShot(DroneCameraSettings settings)
        {
            fromAngle = Mathf.Repeat(Mathf.Lerp(fromAngle, toAngle, Transition(transitionTime / transitionSeconds)) + 180f, 360f) - 180f;
            fromRadius = toRadius;
            fromLift = toLift;
            // A symmetric centre-weighted choice allows occasional small
            // left/right views without orbiting around the car.
            float side = Range(-1f, 1f);
            float bearing = 180f + 8f * side * side * side;
            toAngle = fromAngle + Mathf.DeltaAngle(fromAngle, bearing);
            float close = CloseRadius(settings);
            float wide = Mathf.Clamp(Vector3.ProjectOnPlane(settings.wideOffset, Vector3.up).magnitude, close, 14.4f);
            // Slightly favour closer holds, while retaining the whole range.
            toRadius = Mathf.Lerp(close, wide, Mathf.Pow(Range(0f, 1f), 1.5f));
            toLift = Range(-.05f, .05f);
            transitionTime = 0f;
            transitionSeconds = Range(4f, 8f);
            shotRemaining = transitionSeconds + Range(8f, 18f);
        }

        Vector3 ShotOffset(float speedRoom)
        {
            float phase = transitionTime / transitionSeconds;
            float blend = Transition(phase);
            float angle = Mathf.Lerp(fromAngle, toAngle, blend) * Mathf.Deg2Rad;
            var direction = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            float radius = Mathf.Lerp(fromRadius, toRadius, blend);
            // Speed opens the wider views without excluding close shots.
            radius = Mathf.Clamp(radius + speedRoom * 2f * Mathf.InverseLerp(5f, 14.4f, radius), 5f, 14.4f);
            var offset = direction * radius;
            float wander = driftStrength * Mathf.Lerp(1f, 1.7f, hoverActivity);
            offset.x = Mathf.Clamp(offset.x + drift.x * wander, -MaxLateral, MaxLateral);
            offset.z += drift.z * wander;
            offset.y = HeightAt(Vector3.ProjectOnPlane(offset, Vector3.up).magnitude);
            return offset;
        }

        float HeightAt(float distance)
        {
            float baseHeight = Mathf.Lerp(nearHeight, farHeight,
                Transition(Mathf.InverseLerp(heightNearRadius, 14.4f, distance)));
            float lift = Mathf.Lerp(fromLift, toLift, Transition(transitionTime / transitionSeconds));
            float wander = drift.y * driftStrength * Mathf.Lerp(1f, 1.3f, hoverActivity) * Mathf.Lerp(.25f, 1f, Mathf.InverseLerp(6f, 14f, distance));
            float height = Mathf.Clamp(baseHeight + lift + wander, nearHeight, farHeight);
            return Mathf.Min(height, Mathf.Max(nearHeight, distance * contextSlope * .94f));
        }

        void ChooseDrift()
        {
            driftFrom = drift;
            driftTo = new Vector3(DriftRange(-.35f, .35f), DriftRange(-.16f, .16f), DriftRange(-1f, 1f));
            driftElapsed = 0f;
            driftSeconds = DriftRange(4f, 8f);
        }

        void AdvanceDrift(float dt)
        {
            driftElapsed += dt;
            // One bounded choice per update, with no catch-up loop after stalls.
            if (driftElapsed >= driftSeconds) ChooseDrift();
            drift = Vector3.Lerp(driftFrom, driftTo, Transition(driftElapsed / driftSeconds));
        }

        float DriftRange(float minimum, float maximum) => Mathf.Lerp(minimum, maximum, (float)driftRandom.NextDouble());

        static float CloseRadius(DroneCameraSettings settings) => Mathf.Clamp(
            Vector3.ProjectOnPlane(settings.closeOffset, Vector3.up).magnitude, 5f, 14.4f);

        float Range(float minimum, float maximum) => Mathf.Lerp(minimum, maximum, (float)random.NextDouble());

        static float Transition(float phase)
        {
            float t = Mathf.Clamp01(phase);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        static float Blend(float dt, float seconds) => 1f - Mathf.Exp(-dt / seconds);
    }
}
