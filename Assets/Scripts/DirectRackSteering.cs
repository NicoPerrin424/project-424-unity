using System;
using Perrinn424;
using UnityEngine;
using VehiclePhysics;

// An implicit rack integrator with tie-rod closure calibrated to the front bump-steer curve.
internal sealed class DirectRackSteering
{
    const float StandardSpring = 4000000f;
    // Partial Onshape inertia of the front tyre, rim and upright about the kingpin.
    const float CadKingpinInertia = 1.035442f;
    const float RackDamping = 5500f;
    const float UprightDamping = 12f;
    const float RackMass = 4f;
    const float UprightMass = 36f;
    const float MaxActuator = 24000f;
    static readonly Vector3 RackEnd = new Vector3(.203924194f, .462764867f, .094973672f);
    static readonly Vector3 ArmEnd = new Vector3(.717120060f, .445359601f, .094973672f);
    static readonly Vector3 CadPivot = new Vector3(.714914366f, .204518499f, .008578045f);
    static readonly Vector3 Hub = new Vector3(.757729037f, .3021f, 0);
    static readonly Vector3 CvOuter = new Vector3(.709909755f, .300012165f, 0);
    static readonly Vector3 CvInner = new Vector3(.175f, .305f, 0);

    readonly Perrinn424CarController car;
    readonly Corner left, right;
    readonly float metresPerWheelRadian;
    float velocity;

    public float Command { get; private set; }
    public float Travel { get; private set; }
    public float Reaction { get; private set; }
    public float LeftRackContribution { get; private set; }
    public float RightRackContribution { get; private set; }
    public float SpringReaction { get; private set; }
    public float DampingReaction { get; private set; }
    public float Stiffness { get; private set; }


    DirectRackSteering(Perrinn424CarController car)
    {
        this.car = car;
        var inverse = Quaternion.Inverse(car.cachedRigidbody.rotation);
        var origin = car.cachedRigidbody.position;
        left = new Corner(car.wheelState[0], -1, origin, inverse);
        right = new Corner(car.wheelState[1], 1, origin, inverse);
        if (!left.TryEvaluate(0, out var l) || !right.TryEvaluate(0, out var r))
            throw new InvalidOperationException("Cannot assemble rack at its nominal position.");
        metresPerWheelRadian = .5f * (1 / l.MotionRatio + 1 / r.MotionRatio);
        if (!(metresPerWheelRadian > .07f && metresPerWheelRadian < .15f))
            throw new InvalidOperationException("Unexpected nominal rack motion ratio.");

        var wheels = car.wheelState;
        float wheelAngle = .5f * (wheels[0].wheelCol.api.steeringAngle + wheels[1].wheelCol.api.steeringAngle) * Mathf.Deg2Rad;
        // Estimate the matching rack travel from the two wheel angles before switching.
        Travel = (wheelAngle - .5f * (l.Angle + r.Angle)) * metresPerWheelRadian;
        if (!(Mathf.Abs(Travel) < .065f) || !left.TryEvaluate(Travel, out _) || !right.TryEvaluate(Travel, out _))
            Travel = 0;
    }

    public void Capture()
    {
        Quaternion inverse = Quaternion.Inverse(car.cachedRigidbody.rotation);
        Vector3 origin = car.cachedRigidbody.position;
        left.Capture(origin, inverse);
        right.Capture(origin, inverse);
    }

    public static DirectRackSteering Create(Perrinn424CarController car)
    {
        if (!(car.wheelState[0].wheelCol is VPKinematicWheelCollider)
            || !(car.wheelState[1].wheelCol is VPKinematicWheelCollider))
            return null;
        try { return new DirectRackSteering(car); }
        catch (InvalidOperationException) { return null; }
    }

    public bool TryApply(Drive424SteeringModel model)
    {
        var wheels = car.wheelState;
        Command = .5f * (wheels[0].steeringAngle + wheels[1].steeringAngle) * Mathf.Deg2Rad * metresPerWheelRadian;
        bool kinematic = model == Drive424SteeringModel.KinematicLoadTransfer;
        Stiffness = model switch
        {
            Drive424SteeringModel.DirectRack65 => 6500000f,
            Drive424SteeringModel.DirectRack8 => 8000000f,
            Drive424SteeringModel.DirectRack16 => 16000000f,
            Drive424SteeringModel.KinematicLoadTransfer => float.NaN,
            _ => StandardSpring
        };
        if (kinematic)
        {
            Travel = Command;
            velocity = 0;
            SpringReaction = DampingReaction = float.NaN;
        }
        else if (!AdvanceRack(Stiffness, model != Drive424SteeringModel.DirectRack))
            return false;

        if (!(Mathf.Abs(Travel) < .065f) || !left.TryEvaluate(Travel, out var finalL) || !right.TryEvaluate(Travel, out var finalR))
            return false;
        LeftRackContribution = finalL.RackLoad;
        RightRackContribution = finalR.RackLoad;
        if (kinematic) Reaction = LeftRackContribution + RightRackContribution;
        wheels[0].steeringAngle = finalL.Angle * Mathf.Rad2Deg;
        wheels[1].steeringAngle = finalR.Angle * Mathf.Rad2Deg;
        return true;
    }

    bool AdvanceRack(float spring, bool useCadInertia)
    {
        float dt = Time.fixedDeltaTime * .5f;
        float leftInertia = useCadInertia ? CadKingpinInertia : left.Inertia;
        float rightInertia = useCadInertia ? CadKingpinInertia : right.Inertia;
        for (int i = 0; i < 2; ++i)
        {
            if (!left.TryEvaluate(Travel, out var l) || !right.TryEvaluate(Travel, out var r)) return false;
            float reflectedInertia = leftInertia * l.MotionRatio * l.MotionRatio
                + rightInertia * r.MotionRatio * r.MotionRatio;
            float mass = RackMass + reflectedInertia;
            float steeringDamping = UprightDamping * (l.MotionRatio * l.MotionRatio + r.MotionRatio * r.MotionRatio);
            float rackLoad = l.RackLoad + r.RackLoad;

            // Backward Euler for the spring and damper. Geometry and measured loads are held per substep.
            float nextVelocity = (mass * velocity + dt * (spring * (Command - Travel) + rackLoad))
                / (mass + dt * (RackDamping + steeringDamping + dt * spring));
            SpringReaction = -spring * (Command - Travel - dt * nextVelocity);
            DampingReaction = RackDamping * nextVelocity;
            float motor = -(SpringReaction + DampingReaction);
            if (Mathf.Abs(motor) > MaxActuator)
            {
                motor = Mathf.Clamp(motor, -MaxActuator, MaxActuator);
                nextVelocity = (mass * velocity + dt * (motor + rackLoad)) / (mass + dt * steeringDamping);
            }
            velocity = nextVelocity;
            Travel += dt * velocity;
            Reaction = -motor;
        }
        return true;
    }

    static bool TryDriveMoment(Vector3 wheelAxis, Vector3 shaftAxis, float torque,
        out Vector3 axial, out Vector3 secondary)
    {
        float cosine = Vector3.Dot(wheelAxis, shaftAxis);
        axial = secondary = Vector3.zero;
        if (!(cosine > 0)) return false;
        axial = torque * wheelAxis;
        secondary = (torque / (1 + cosine)) * (shaftAxis - cosine * wheelAxis);
        return true;
    }

    struct State
    {
        public float Angle, MotionRatio, RackLoad;
    }

    sealed class Corner
    {
        readonly VehicleBase.WheelState wheel;
        readonly int side;
        readonly Vector3 nativePivot, nativeAxis, armOffset, rackAnchor, cvOffset, inner;
        float effectiveRodLengthSquared;
        Vector3 pivot, axis, axialArm, radialArm, tangentArm, force, patchInHub;
        Quaternion neutral;
        float torque;

        public float Inertia { get; }

        public Corner(VehicleBase.WheelState wheel, int side, Vector3 origin, Quaternion inverse)
        {
            this.wheel = wheel;
            this.side = side;
            var refs = ((VPKinematicWheelCollider)wheel.wheelCol).designReferences;
            nativePivot = refs.wheelCenter.InverseTransformPoint(refs.kingpinLow.position);
            nativeAxis = (refs.wheelCenter.InverseTransformPoint(refs.kingpinHigh.position) - nativePivot).normalized;
            Quaternion fromCad = Quaternion.AngleAxis(-side * 2.5f, Vector3.forward);
            rackAnchor = Mirror(RackEnd, side);
            armOffset = fromCad * Mirror(ArmEnd - CadPivot, side);
            cvOffset = fromCad * Mirror(CvOuter - Hub, side);
            inner = Mirror(CvInner, side);
            Inertia = Vector3.Dot(nativeAxis, Vector3.Scale(nativeAxis, new Vector3(.55f, .45f, .45f)))
                + UprightMass * Vector3.Cross(nativeAxis, nativePivot).sqrMagnitude;
            Capture(origin, inverse);
        }

        public void Capture(Vector3 origin, Quaternion inverse)
        {
            var contact = wheel.wheelContact;
            Quaternion hubRotation = inverse * (Quaternion)contact.wheelHubRotation;
            Vector3 hub = inverse * ((Vector3)contact.wheelHubPosition - origin);
            pivot = hub + hubRotation * nativePivot;
            axis = hubRotation * nativeAxis;
            neutral = Quaternion.AngleAxis(-wheel.wheelCol.api.steeringAngle, axis) * hubRotation;
            Vector3 arm = neutral * armOffset;
            axialArm = Vector3.Dot(arm, axis) * axis;
            radialArm = arm - axialArm;
            tangentArm = Vector3.Cross(axis, radialArm);
            effectiveRodLengthSquared = GetEffectiveRodLengthSquared();
            patchInHub = Quaternion.Inverse(hubRotation) * (inverse * ((Vector3)contact.point - origin) - hub);
            force = wheel.grounded
                ? inverse * ((Vector3)contact.forwardDir * wheel.tireForce.y + (Vector3)contact.sidewaysDir * wheel.tireForce.x
                    + (Vector3)contact.normal * wheel.suspensionState.verticalTireLoad)
                : Vector3.zero;
            torque = wheel.driveTorque;
        }

        float GetEffectiveRodLengthSquared()
        {
            // Measure bump at the unsteered hub so steering about the offset kingpin does not change the lookup.
            Vector3 neutralHub = pivot - neutral * nativePivot;
            float bump = Mathf.Clamp(neutralHub.y - Hub.y, -.04f, .06f);
            // Onshape front wishbones and trackrod, microversion 41c6fd5d4efad3099561c8f6.
            // Centred-rack toe per wheel in radians (positive toe-in), bump in metres.
            float toe = bump * (-.00261475975f + bump * (-1.32745171f + bump * (.377436779f - 4.66960662f * bump)));
            Vector3 forward = neutral * Vector3.forward;
            Vector3 headingNormal = new Vector3(1f, 0f, Mathf.Tan(side * toe));
            // One Newton step about zero steer finds the small kingpin rotation to the target heading.
            float angle = -Vector3.Dot(headingNormal, forward)
                / Vector3.Dot(headingNormal, Vector3.Cross(axis, forward));
            Vector3 outer = pivot + Quaternion.AngleAxis(angle * Mathf.Rad2Deg, axis) * (axialArm + radialArm);

            // Use the same constraint for the angle and the force leverage at every rack position.
            // This effective length corrects for the VPP swing-arm path and is held during the rack solve.
            return (outer - rackAnchor).sqrMagnitude;
        }

        public bool TryEvaluate(float travel, out State state)
        {
            // Intersect the steering-arm circle with the sphere about the inboard rod joint.
            Vector3 centre = pivot + axialArm - rackAnchor - travel * Vector3.right;
            float a = Vector3.Dot(centre, radialArm);
            float b = Vector3.Dot(centre, tangentArm);
            float c = .5f * (effectiveRodLengthSquared - centre.sqrMagnitude - radialArm.sqrMagnitude);
            float radiusSquared = a * a + b * b;
            float discriminant = radiusSquared - c * c;
            state = default;
            if (!(discriminant > 0)) return false;
            float root = Mathf.Sqrt(discriminant);
            // The physical branch is the one that passes through zero at nominal rack travel.
            float branch = b >= 0 ? 1 : -1;
            float cosine = (a * c + branch * b * root) / radiusSquared;
            float sine = (b * c - branch * a * root) / radiusSquared;
            float angle = Mathf.Atan2(sine, cosine);
            if (!(Mathf.Abs(angle) < .61f)) return false;
            Vector3 rod = centre + cosine * radialArm + sine * tangentArm;
            float lever = b * cosine - a * sine;
            if (!(Mathf.Abs(lever) > .01f)) return false;
            float ratio = rod.x / lever;
            Quaternion upright = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, axis) * neutral;
            Vector3 patchArm = upright * (patchInHub - nativePivot);
            float moment = Vector3.Dot(axis, Vector3.Cross(patchArm, force));
            if (torque != 0)
            {
                Vector3 shaft = side * (pivot + upright * (cvOffset - nativePivot) - inner).normalized;
                if (!TryDriveMoment(upright * Vector3.right, shaft, torque, out var axial, out var secondary))
                    return false;
                moment += Vector3.Dot(axis, axial + secondary);
            }
            state = new State { Angle = angle, MotionRatio = ratio, RackLoad = moment * ratio };
            return true;
        }

        static Vector3 Mirror(Vector3 value, int side) => new Vector3(side * value.x, value.y, value.z);
    }
}
