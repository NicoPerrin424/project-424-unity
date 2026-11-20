using System;

namespace Perrinn424.SpeedEstimatorSystem
{
    /// <summary>Estimates forward speed and accelerometer bias from acceleration and wheel RPM.</summary>
    public sealed class SpeedKalmanFilter
    {
        internal const double RpmToMetresPerSecond = 0.350 * 2.0 * Math.PI / 60.0;
        private const double SpeedProcessNoise = 0.12;
        private const double BiasProcessNoise = 0.0004;
        private const double WheelNoise = 0.45;
        private const double SlipThreshold = 1.15;
        private const double DriveSlipSeconds = 0.11;
        private const double BrakingSlipSeconds = 0.065;
        private const double BrakeNoiseMultiplier = 12.0;

        internal bool Initialized { get; private set; }
        private double bias;
        private double speedVariance = 1.0;
        private double biasVariance = 0.09;
        private double crossCovariance;

        public double Speed { get; private set; }

        public void Reset()
        {
            Initialized = false;
            Speed = 0.0;
            bias = 0.0;
            speedVariance = 1.0;
            biasVariance = 0.09;
            crossCovariance = 0.0;
        }

        public void Predict(double deltaTime, double acceleration)
        {
            if (!Initialized)
                return;

            Speed = Math.Max(0.0, Speed + (acceleration - bias) * deltaTime);
            double dtSquared = deltaTime * deltaTime;

            // Propagate the covariance for v' = v + (a - b) dt and b' = b.
            speedVariance += -2.0 * deltaTime * crossCovariance + dtSquared * biasVariance
                + SpeedProcessNoise * deltaTime + BiasProcessNoise * dtSquared * deltaTime / 3.0;
            crossCovariance -= deltaTime * biasVariance + BiasProcessNoise * dtSquared / 2.0;
            biasVariance += BiasProcessNoise * deltaTime;
        }

        public void CorrectFromWheels(double flRpm, double frRpm, double rlRpm, double rrRpm,
            double acceleration, double throttle, double brake)
        {
            if (!Initialized)
            {
                Speed = Math.Max(0.0, (flRpm + frRpm + rlRpm + rrRpm) * 0.25 * RpmToMetresPerSecond);
                Initialized = true;
                return;
            }

            // Sort four values without allocating on the physics thread.
            Order(ref flRpm, ref frRpm);
            Order(ref rlRpm, ref rrRpm);
            Order(ref flRpm, ref rlRpm);
            Order(ref frRpm, ref rrRpm);
            Order(ref frRpm, ref rlRpm);

            double slowest = flRpm * RpmToMetresPerSecond;
            double middleLow = frRpm * RpmToMetresPerSecond;
            double middleHigh = rlRpm * RpmToMetresPerSecond;
            double fastest = rrRpm * RpmToMetresPerSecond;
            double median = (middleLow + middleHigh) * 0.5;
            double driveWeight = Math.Min(1.0, Math.Max(0.0, throttle * 4.0));
            double brakeWeight = Math.Min(1.0, Math.Max(0.0, brake * 5.0));

            double observation;
            if (brakeWeight > 0.0)
            {
                // The faster pair is usually closer to road speed under braking.
                double rolling = (middleHigh + fastest) * 0.5;
                double slip = Math.Min(0.0, acceleration) * BrakingSlipSeconds;
                observation = median + brakeWeight * (rolling - median - slip);
            }
            else
            {
                // The slower pair is usually closer to road speed under power.
                double rolling = (slowest + middleLow) * 0.5;
                double slip = Math.Max(0.0, acceleration) * DriveSlipSeconds;
                observation = median + driveWeight * (rolling - median - slip);
            }

            double innovation = observation - Speed;
            double suspectedSlip = brakeWeight > 0.0 ? -innovation * brakeWeight : innovation * driveWeight;
            double scale = Math.Max(1.0, suspectedSlip / SlipThreshold);
            double spread = (fastest - slowest) * 0.2;
            double wheelVariance = (WheelNoise * WheelNoise + spread * spread)
                * (1.0 + BrakeNoiseMultiplier * brakeWeight) * Math.Pow(scale, 4.0);

            double residualVariance = speedVariance + wheelVariance;
            double speedGain = speedVariance / residualVariance;
            double biasGain = brakeWeight == 0.0 && driveWeight > 0.0 && innovation < -SlipThreshold ? 0.0 : crossCovariance / residualVariance;

            Speed = Math.Max(0.0, Speed + speedGain * innovation);
            bias += biasGain * innovation;
            biasVariance -= biasGain * crossCovariance;
            crossCovariance -= speedGain * crossCovariance;
            speedVariance -= speedGain * speedVariance;
        }

        private static void Order(ref double lower, ref double higher)
        {
            if (lower > higher)
                (lower, higher) = (higher, lower);
        }
    }
}
