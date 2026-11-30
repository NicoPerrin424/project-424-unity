using System;
using UnityEngine;

namespace Perrinn424.CameraSystem
{
    [Serializable]
    public sealed class DroneCameraSettings
    {
        public Vector3 closeOffset = new Vector3(1.25f, 1.2f, -5f);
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
        Vector3 previousTarget, velocity, heading, aircraft, aim;
        readonly System.Random random, driftRandom;
        Vector3 driftFrom, driftTo, drift;
        float driftElapsed, driftSeconds, driftStrength, hoverActivity, hoverVelocity;
        float nearHeight, farHeight, heightNearRadius, altitudeVelocity, anticipatedRadius;
        readonly DroneTrajectoryAim trajectory = new DroneTrajectoryAim();
        float aimCone, horizontalAimCone, lookDistance = 8f;
        float signedAimDistance, aimDistanceVelocity, cornerBias, cornerBiasVelocity;
        Vector3 aimOffset, aimOffsetVelocity;
        DroneReferenceSample currentReference;
        Vector3 renderAnchor, anchorVelocity, renderOffset, offsetVelocity;
        float renderYaw, renderPitch, yawVelocity, pitchVelocity, framingYaw, framingYawVelocity;
        float renderRoll, rollVelocity;
        bool renderInitialized;
        float rearAngle, contextSlope, shotRemaining, frontDebt, rightDebt;
        float fromAngle, toAngle, fromRadius, toRadius, fromLift, toLift;
        float transitionTime, transitionSeconds;
        bool crossing;

        public DroneCameraState(int? seed = null)
        {
            int chosenSeed = seed ?? Guid.NewGuid().GetHashCode();
            random = new System.Random(chosenSeed);
            driftRandom = new System.Random(chosenSeed ^ 0x51ed270b);
        }
        float clearanceDistance, clearanceVelocity, clearanceLimit, clearanceHold;
        bool initialized, clearanceInitialized;

        public void Reset() { initialized = false; }

        public Pose Update(Vector3 target, Vector3 forward, float deltaTime, DroneCameraSettings settings, DroneReferenceSample reference = default, float aspect = 1.7777778f)
        {
            float dt = Mathf.Max(0f, deltaTime);
            // Keep at least the upper 17.5% above the geometric horizon, even
            // with older authored high offsets or a narrower Inspector lens.
            contextSlope = Mathf.Min(Mathf.Tan(14f * Mathf.Deg2Rad),
                .65f * Mathf.Tan(Mathf.Clamp(settings.fieldOfView, 25f, 65f) * .5f * Mathf.Deg2Rad));
            aimCone = Mathf.Clamp(settings.fieldOfView, 25f, 65f) * .3f * Mathf.Deg2Rad;
            horizontalAimCone = Mathf.Atan(Mathf.Tan(Mathf.Clamp(settings.fieldOfView, 25f, 65f) * .5f * Mathf.Deg2Rad)
                * Mathf.Max(.5f, aspect)) * .35f; // Margin for bank and fast tracking.
            currentReference = reference;
            driftStrength = Mathf.Clamp(settings.driftStrength, 0f, 2f);
            nearHeight = Mathf.Clamp(settings.closeOffset.y, 1.2f, 1.8f);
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
                frontDebt = rightDebt = cornerBias = cornerBiasVelocity = 0f;
                rearAngle = Mathf.Clamp(Mathf.Atan2(Mathf.Abs(settings.closeOffset.x), Mathf.Abs(settings.closeOffset.z)) * Mathf.Rad2Deg, 6f, 15f);
                fromAngle = toAngle = 180f - rearAngle * (settings.closeOffset.x < 0f ? -1f : 1f);
                fromRadius = toRadius = CloseRadius(settings);
                fromLift = toLift = 0f;
                drift = driftFrom = Vector3.zero;
                hoverActivity = 1f; hoverVelocity = 0f;
                ChooseDrift();
                transitionTime = transitionSeconds = 1f;
                crossing = false;
                var entryOffset = ShotOffset(0f);
                anticipatedRadius = Vector3.ProjectOnPlane(entryOffset, Vector3.up).magnitude;
                aircraft = target + Quaternion.LookRotation(heading) * entryOffset;
                ChooseShot(settings, true);
                aim = target;
                aimOffset = aimOffsetVelocity = Vector3.zero;
                signedAimDistance = aimDistanceVelocity = 0f;
                lookDistance = 8f;
                trajectory.Reset(target, forward);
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
                AnticipateCorner(target, travel.magnitude, dt);
                var previousOffset = (renderInitialized ? renderAnchor + renderOffset : aircraft) - previousTarget;
                frontDebt = Mathf.Clamp(frontDebt + dt * (.10f - (Vector3.Dot(previousOffset, heading) > 0f ? 1f : 0f)), -30f, 30f);
                rightDebt = Mathf.Clamp(rightDebt + dt * (.5f - (Vector3.Dot(previousOffset, Vector3.Cross(Vector3.up, heading)) > 0f ? 1f : 0f)), -30f, 30f);
                shotRemaining -= dt;
                // At most one next-shot decision per frame, without a catch-up loop.
                if (shotRemaining <= 0f) ChooseShot(settings, false);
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
                aircraft.y = Mathf.Max(aircraft.y, target.y + 1f);
                lookDistance = Mathf.Lerp(8f, 40f, Mathf.InverseLerp(0f, 85f, travel.magnitude));
            }
            else
            {
                aircraft += displacement;
                aim += displacement;
                if (renderInitialized) renderAnchor += displacement;
            }
            var planned = KeepFraming(OutsideCorner(aircraft, target), target);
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
            float side = SideWeight(planar);
            // Small planning reserve for the final smooth tracking response.
            float minimum = 5.02f;
            float radius = Mathf.Clamp(planar.magnitude, minimum, Mathf.Lerp(14.4f, 5.5f, side));
            var direction = planar.sqrMagnitude > .000001f ? planar.normalized : -heading;
            position.x = target.x + direction.x * radius;
            position.z = target.z + direction.z * radius;
            var right = Vector3.Cross(Vector3.up, heading);
            float lateral = Vector3.Dot(position - target, right);
            position += right * (Mathf.Clamp(lateral, -6f, 6f) - lateral);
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
            float yaw = Mathf.Clamp(Mathf.Atan2(local.x, local.z), -horizontalAimCone, horizontalAimCone);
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
            if (dt > 0f)
            {
                // Slide one signed distance along the trajectory rather than
                // cross-fading distant world points around a side-view switch.
                float longitudinal = Vector3.Dot(Vector3.ProjectOnPlane(renderOffset, Vector3.up).normalized, heading);
                float wantedDistance = -lookDistance * longitudinal * longitudinal * longitudinal;
                signedAimDistance = Mathf.SmoothDamp(signedAimDistance, wantedDistance,
                    ref aimDistanceVelocity, .9f, 10f, dt);
                var pathOffset = trajectory.Point(signedAimDistance, currentReference) - target;
                aimOffset = Vector3.SmoothDamp(aimOffset, pathOffset, ref aimOffsetVelocity, .45f, 30f, dt);
                aim = renderAnchor + aimOffset;
            }
            // Use the same filtered car reference for framing and tracking;
            // raw target noise must not be copied back into the gimbal here.
            var direction = ViewPose(position, renderAnchor).rotation * Vector3.forward;
            var carFrame = Quaternion.LookRotation(renderAnchor - position, Vector3.up);
            var localDirection = Quaternion.Inverse(carFrame) * direction;
            float wantedYaw = Mathf.Atan2(localDirection.x, localDirection.z) * Mathf.Rad2Deg;
            if (!renderInitialized) { framingYaw = wantedYaw; framingYawVelocity = 0f; }
            else if (dt > 0f)
                framingYaw = Mathf.SmoothDampAngle(framingYaw, wantedYaw, ref framingYawVelocity, .55f, 18f, dt);
            // Ease the framing pan separately so flight tracking stays responsive
            // while the look target passes through the car's trajectory point.
            direction = carFrame * (Quaternion.Euler(-Mathf.Asin(Mathf.Clamp(localDirection.y, -1f, 1f)) * Mathf.Rad2Deg,
                framingYaw, 0f) * Vector3.forward);
            float horizontalAim = Vector3.ProjectOnPlane(direction, Vector3.up).magnitude;
            direction.y = Mathf.Max(direction.y, -horizontalAim * contextSlope);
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

        void AnticipateCorner(Vector3 target, float speed, float dt)
        {
            // Two bounded samples of the same loaded reference/prediction used
            // for aim. No track-authored route or additional recording load.
            float distance = Mathf.Clamp(speed * 2.2f, 16f, 150f);
            if (!DroneTrajectoryAim.TryReference(target, distance * .25f, currentReference, out var near)
                || !DroneTrajectoryAim.TryReference(target, distance, currentReference, out var far))
            {
                near = trajectory.Point(distance * .25f, default);
                far = trajectory.Point(distance, default);
            }
            var tangent = Vector3.ProjectOnPlane(far - near, Vector3.up).normalized;
            float bend = Mathf.Atan2(Vector3.Dot(Vector3.Cross(heading, tangent), Vector3.up),
                Vector3.Dot(heading, tangent)) * Mathf.Rad2Deg;
            float strength = Transition(Mathf.InverseLerp(2f, 12f, Mathf.Abs(bend))) * Mathf.InverseLerp(3f, 15f, speed);
            float wanted = -Mathf.Sign(bend) * strength;
            cornerBias = Mathf.SmoothDamp(cornerBias, wanted, ref cornerBiasVelocity, .6f, 1.5f, dt);
        }

        Vector3 OutsideCorner(Vector3 position, Vector3 target)
        {
            var frame = Quaternion.LookRotation(heading);
            var local = Quaternion.Inverse(frame) * (position - target);
            float radius = Vector3.ProjectOnPlane(local, Vector3.up).magnitude;
            float weight = .9f * Mathf.Abs(cornerBias) * (1f - SideWeight(position - target));
            float outside = Mathf.Sign(cornerBias) * Mathf.Min(4f, radius * .48f);
            local.x = Mathf.Lerp(local.x, outside, weight);
            return target + frame * local;
        }

        void ChooseShot(DroneCameraSettings settings, bool first)
        {
            fromAngle = Mathf.Repeat(Mathf.Lerp(fromAngle, toAngle, Transition(transitionTime / transitionSeconds)) + 180f, 360f) - 180f;
            fromRadius = toRadius;
            fromLift = toLift;
            bool front = !first && random.NextDouble() < Mathf.Clamp01(.10f + frontDebt / 18f);
            bool right = random.NextDouble() < Mathf.Clamp(.5f + rightDebt / 20f, .05f, .95f);
            float angle = front ? Range(3f, 12f) : Range(6f, rearAngle);
            float bearing = front ? (right ? angle : -angle) : 180f + (right ? -angle : angle);
            toAngle = fromAngle + Mathf.DeltaAngle(fromAngle, bearing);
            crossing = (Mathf.Cos(fromAngle * Mathf.Deg2Rad) > 0f) != front;
            float close = CloseRadius(settings);
            float wide = Mathf.Clamp(Vector3.ProjectOnPlane(settings.wideOffset, Vector3.up).magnitude, close, 14.4f);
            // Slightly favour closer holds, while retaining the whole range.
            toRadius = Mathf.Lerp(close, wide, Mathf.Pow(Range(0f, 1f), 1.5f));
            toLift = Range(-.05f, .05f);
            transitionTime = 0f;
            transitionSeconds = crossing ? Range(4.5f, 5.5f) : Range(4f, 8f);
            shotRemaining = transitionSeconds + Range(8f, 18f);
        }

        Vector3 ShotOffset(float speedRoom)
        {
            float phase = transitionTime / transitionSeconds;
            float blend = Transition(phase);
            float angle = Mathf.Lerp(fromAngle, toAngle, blend) * Mathf.Deg2Rad;
            float corridor = crossing ? SideCorridor(phase) : 0f;
            var direction = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
            float radius = Mathf.Lerp(fromRadius, toRadius, blend);
            // Speed opens the wider views without excluding close shots.
            radius = Mathf.Clamp(radius + speedRoom * 2f * Mathf.InverseLerp(5f, 14.4f, radius), 5f, 14.4f);
            var offset = direction * Mathf.Lerp(radius, 5.5f, corridor);
            float wander = driftStrength * Mathf.Lerp(1f, 1.7f, hoverActivity) * Mathf.Lerp(1f, .25f, corridor);
            offset.x = Mathf.Clamp(SoftenLateralLimit(offset.x) + drift.x * wander, -5.8f, 5.8f);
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
            float height = Mathf.Clamp(baseHeight + lift + wander, 1f, farHeight);
            return Mathf.Min(height, distance * contextSlope * .94f);
        }

        void ChooseDrift()
        {
            driftFrom = drift;
            driftTo = new Vector3(DriftRange(-.7f, .7f), DriftRange(-.16f, .16f), DriftRange(-1f, 1f));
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

        float SideWeight(Vector3 offset)
        {
            var planar = Vector3.ProjectOnPlane(offset, Vector3.up).normalized;
            float longitudinal = Mathf.Abs(Vector3.Dot(planar, heading));
            // Tuck early enough for the rendered offset filter to settle
            // before a quick pass reaches the side of the car.
            return Transition(Mathf.InverseLerp(.92f, .55f, longitudinal));
        }

        // Ease the tuck and departure over more of the manoeuvre. The
        // middle still uses the tight corridor, without a held broadside shot.
        static float SideCorridor(float phase) => Transition(phase / .32f) * Transition((1f - phase) / .32f);

        static float SoftenLateralLimit(float value)
        {
            // A rounded shoulder avoids the sudden sideways deceleration of
            // hitting a hard clamp as the aircraft swings past the car.
            float magnitude = Mathf.Abs(value);
            if (magnitude <= 4f) return value;
            float t = Mathf.Clamp01((magnitude - 4f) * .5f);
            return Mathf.Sign(value) * (4f + 2f * t - t * t);
        }

        static float Transition(float phase)
        {
            float t = Mathf.Clamp01(phase);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        static float Blend(float dt, float seconds) => 1f - Mathf.Exp(-dt / seconds);
    }
}
