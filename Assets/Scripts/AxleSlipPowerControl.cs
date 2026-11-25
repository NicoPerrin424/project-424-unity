using UnityEngine;
using VehiclePhysics;

namespace Perrinn424
{
    // One controller per axle. The VPP solver can request torque several times in one physics step.
    internal sealed class AxleSlipPowerControl
    {
        internal const float SlipLimit = 0.10f;
        internal const float LaunchWheelSpeed = 50f / 3.6f;
        // Gains shared by the front and rear axles, in kW per slip ratio, kW per ratio-second and kW-seconds per ratio.
        private const float ProportionalGain = 900f;
        private const float IntegralGain = 400f;
        private const float DerivativeGain = 5f;
        private const float DerivativeTimeConstant = 0.05f;

        private readonly MguTorqueProvider.MguTorqueDelegate mapTorque;
        private float slip;
        private float driveStrength = 1f, driveTarget = SlipLimit;
        private float brakingStrength = 1f, brakingTarget = SlipLimit;
        public void Configure(float target,float strength,float brakingTarget = SlipLimit,float brakingStrength = 1f)
        {driveTarget=target;driveStrength=strength;this.brakingTarget=brakingTarget;this.brakingStrength=brakingStrength;}
        private float step;
        private float driveError;
        private bool needsUpdate;
        private int activeDirection;
        private float previousError;
        private float integral;
        private float derivative;
        private float reductionKw;

        private float stepCutFraction;
        private float stepRequestedKw;
        private float stepAppliedKw;
        private float stepCutKw;
        private int stepPowerSamples;
        public float CutFraction { get; private set; }
        public (float RequestedKw, float AppliedKw, float CutKw) Power { get; private set; }
        public bool DriveCutActive => activeDirection > 0 && CutFraction > 0f;

        public AxleSlipPowerControl(MguTorqueProvider.MguTorqueDelegate mapTorque)
        {
            this.mapTorque = mapTorque;
        }

        public void BeginStep(float estimatedSlip, float estimatedSpeed, float estimatedAxleSpeed, float deltaTime)
        {
            if (needsUpdate)
                Reset();

            slip = estimatedSlip;
            float slipTarget = driveTarget;
            step = deltaTime;
            // A continuous target envelope: constant axle speed until the configured slip target demands more.
            // Normalization retains the existing ratio gains above the handover speed.
            float referenceSpeed = Mathf.Max(estimatedSpeed, LaunchWheelSpeed / (1f + slipTarget));
            float targetSpeed = referenceSpeed * (1f + slipTarget);
            driveError = IsFinite(estimatedSpeed) && estimatedSpeed >= 0f
                ? (estimatedAxleSpeed - targetSpeed) / referenceSpeed : float.NaN;
            stepCutFraction = 0f;
            stepRequestedKw = stepAppliedKw = stepCutKw = 0f;
            stepPowerSamples = 0;
            reductionKw = 0f;
            needsUpdate = ((IsFinite(driveError) && driveError > 0f)
                || (IsFinite(slip) && slip < -brakingTarget)) && step > 0f;
            if (!needsUpdate)
                Reset();
        }

        public void CompleteStep()
        {
            CutFraction = stepCutFraction;
            Power = stepPowerSamples == 0 ? default
                : (stepRequestedKw / stepPowerSamples, stepAppliedKw / stepPowerSamples, stepCutKw / stepPowerSamples);
        }

        public (float torque, float electricalPower, float balanceFeedForward, float balance)
            RequestTorque(float rpm, float efficiency, float throttle, float brake, float limiter,
                float balanceOffset, float regenGain)
        {
            var (torque, power, balanceFeedForward, balance) =
                mapTorque(rpm, efficiency, throttle, brake, limiter, balanceOffset, regenGain);

            int direction = power > 0f ? 1 : power < 0f ? -1 : 0;
            float requestKw = Mathf.Abs(power) * 0.001f;
            float maximumCutKw = requestKw;
            float error = direction > 0 ? driveError : -slip - brakingTarget;
            bool canReduce = (direction > 0 ? driveStrength > 0f : brakingStrength > 0f) && direction != 0 && requestKw > 0f && IsFinite(requestKw)
                && IsFinite(error) && error > 0f;
            if (needsUpdate)
            {
                needsUpdate = false;
                if (canReduce)
                    UpdateReduction(direction, error, maximumCutKw);
                else
                    Reset();
            }

            float remaining = 1f;
            if (canReduce && direction == activeDirection && reductionKw > 0f)
            {
                float cut = Mathf.Min(reductionKw, maximumCutKw) / requestKw;
                stepCutFraction = Mathf.Max(stepCutFraction, cut);
                remaining -= cut;
            }

            float appliedPower = power * remaining;
            if (requestKw < float.PositiveInfinity)
            {
                stepPowerSamples++;
                stepRequestedKw += power * 0.001f;
                stepAppliedKw += appliedPower * 0.001f;
                stepCutKw += Mathf.Abs(power - appliedPower) * 0.001f;
            }
            return (torque * remaining, appliedPower, balanceFeedForward, balance);
        }

        private void UpdateReduction(int direction, float error, float maximumCutKw)
        {
            if (activeDirection != direction)
            {
                Reset();
                activeDirection = direction;
                previousError = error;
            }

            float rawDerivative = (error - previousError) / step;
            derivative = Mathf.Lerp(derivative, rawDerivative, step / (DerivativeTimeConstant + step));
            previousError = error;

            float gain = direction > 0 ? driveStrength : brakingStrength;
            float pd = gain * (ProportionalGain * error + DerivativeGain * derivative);
            // Bound the stored integral by the available command to prevent windup.
            integral = Mathf.Clamp(integral + gain * IntegralGain * error * step, 0f, Mathf.Max(0f, maximumCutKw - pd));
            reductionKw = Mathf.Clamp(pd + integral, 0f, maximumCutKw);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void Reset()
        {
            activeDirection = 0;
            integral = 0f;
            derivative = 0f;
            reductionKw = 0f;
        }
    }
}
